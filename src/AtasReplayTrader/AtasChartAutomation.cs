using System.Collections;
using System.Reflection;

namespace AtasReplayTrader;

internal static class AtasChartAutomation
{
    private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string ChartCoreTypeName = "OFT.Platform.ViewModels.Charting.ChartCore";

    public static bool TryApplyTimeFrameAndDateRange(
        object? chartInfo,
        string targetTimeFrame,
        DateTime startDate,
        DateTime endDate,
        Action<Exception?> completion,
        out string message)
    {
        try
        {
            if (chartInfo is null)
            {
                message = "ATAS chart context is unavailable";
                return false;
            }

            var chartCore = FindFieldValueByTypeName(chartInfo, ChartCoreTypeName);
            if (chartCore is null)
            {
                message = "ATAS chart automation API was not found";
                return false;
            }

            var parameters = GetPropertyValue(chartCore, "Parameters");
            var currentTimeFrame = parameters is null ? null : GetPropertyValue(parameters, "TimeFrame");
            if (currentTimeFrame is null)
            {
                message = "ATAS timeframe parameters are unavailable";
                return false;
            }

            if (!TryFindTimeFrameValue(chartCore, currentTimeFrame, targetTimeFrame, out var chartPeriod, out var periodValue))
            {
                message = $"ATAS has no configured timeframe matching {targetTimeFrame}";
                return false;
            }

            var requested = InvokeRequired(currentTimeFrame, "Clone");
            SetPropertyValue(requested, "Period", chartPeriod);
            SetPropertyValue(requested, "PeriodParameters", InvokeOptional(periodValue!, "Clone") ?? periodValue);
            SetPropertyValue(requested, "LoadCustomDateSetting", true);
            SetEnumPropertyValue(requested, "CustomDateSetting", "DaysPeriod");
            SetPropertyValue(requested, "CustomStartDate", startDate.Date);
            SetPropertyValue(requested, "CustomEndDate", endDate.Date);
            SetPropertyValue(requested, "EndDateFromMenu", endDate.Date);
            SetNullablePropertyValue(requested, "LoadCustomDaysCount", false);
            SetNullablePropertyValue(requested, "LoadCustomEndDate", true);
            SetPropertyValue(requested, "IgnoreAutoSetDate", false);

            var applyMethod = chartCore.GetType().GetMethod(
                "TimeFrameApplyParameters",
                InstanceFlags,
                binder: null,
                types: new[] { requested.GetType() },
                modifiers: null);
            if (applyMethod is null)
            {
                message = "ATAS timeframe apply method was not found";
                return false;
            }

            var completionSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void ApplyOnChartThread()
            {
                try
                {
                    if (applyMethod.Invoke(chartCore, new[] { requested }) is Task task)
                        CompleteFromTask(task, completionSource);
                    else
                        completionSource.TrySetResult();
                }
                catch (TargetInvocationException ex)
                {
                    completionSource.TrySetException(ex.InnerException ?? ex);
                }
                catch (Exception ex)
                {
                    completionSource.TrySetException(ex);
                }
            }

            var guiMethod = chartCore.GetType().GetMethod(
                "ParentGuiAsync",
                InstanceFlags,
                binder: null,
                types: new[] { typeof(Action) },
                modifiers: null);
            if (guiMethod is not null)
                guiMethod.Invoke(chartCore, new object[] { (Action)ApplyOnChartThread });
            else
                ApplyOnChartThread();

            ObserveCompletion(completionSource.Task, completion);
            message = $"ATAS queued {targetTimeFrame} {startDate:yyyy-MM-dd}..{endDate:yyyy-MM-dd}";
            return true;
        }
        catch (TargetInvocationException ex)
        {
            message = $"ATAS automation failed: {ex.InnerException?.Message ?? ex.Message}";
            return false;
        }
        catch (Exception ex)
        {
            message = $"ATAS automation failed: {ex.Message}";
            return false;
        }
    }

    private static async void CompleteFromTask(Task task, TaskCompletionSource completionSource)
    {
        try
        {
            await task.ConfigureAwait(false);
            completionSource.TrySetResult();
        }
        catch (Exception ex)
        {
            completionSource.TrySetException(ex);
        }
    }

    private static async void ObserveCompletion(Task task, Action<Exception?> completion)
    {
        try
        {
            await task.ConfigureAwait(false);
            completion(null);
        }
        catch (Exception ex)
        {
            completion(ex);
        }
    }

    private static bool TryFindTimeFrameValue(
        object chartCore,
        object currentTimeFrame,
        string target,
        out object? chartPeriod,
        out object? periodValue)
    {
        chartPeriod = null;
        periodValue = null;

        var parent = GetPropertyValue(chartCore, "ParentViewModel");
        var viewModel = parent is null ? null : GetPropertyValue(parent, "TimeFrameViewModel");
        var groups = viewModel is null ? null : GetPropertyValue(viewModel, "TimeFrames") as IEnumerable;
        if (groups is null)
            return false;

        var currentPeriod = GetPropertyValue(currentTimeFrame, "Period");
        var matches = new List<(object Period, object Value, bool CurrentPeriod)>();
        foreach (var group in groups)
        {
            if (group is null)
                continue;

            var groupPeriod = GetPropertyValue(group, "ChartType");
            var values = GetPropertyValue(group, "TimeFrameValues") as IEnumerable;
            if (groupPeriod is null || values is null)
                continue;

            foreach (var value in values)
            {
                if (value is not null && TimeFrameValueMatches(value, target))
                    matches.Add((groupPeriod, value, Equals(groupPeriod, currentPeriod)));
            }
        }

        var match = matches.FirstOrDefault(x => x.CurrentPeriod);
        if (match.Value is null)
            match = matches.FirstOrDefault();
        if (match.Value is null)
            return false;

        chartPeriod = match.Period;
        periodValue = match.Value;
        return true;
    }

    private static bool TimeFrameValueMatches(object value, string target)
    {
        var normalizedTarget = Normalize(target);
        if (normalizedTarget.Length == 0)
            return false;

        foreach (var candidate in new[]
                 {
                     value.ToString(),
                     GetPropertyValue(value, "Label")?.ToString(),
                     GetPropertyValue(value, "VisualName")?.ToString()
                 })
        {
            if (string.Equals(Normalize(candidate), normalizedTarget, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string Normalize(string? value)
    {
        return new string((value ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .ToArray());
    }

    private static object? FindFieldValueByTypeName(object source, string typeName)
    {
        for (var type = source.GetType(); type is not null; type = type.BaseType)
        {
            foreach (var field in type.GetFields(InstanceFlags))
            {
                if (string.Equals(field.FieldType.FullName, typeName, StringComparison.Ordinal))
                    return field.GetValue(source);
            }
        }

        return null;
    }

    private static object? GetPropertyValue(object source, string name)
    {
        return source.GetType().GetProperty(name, InstanceFlags)?.GetValue(source);
    }

    private static void SetPropertyValue(object source, string name, object? value)
    {
        var property = source.GetType().GetProperty(name, InstanceFlags)
            ?? throw new MissingMemberException(source.GetType().FullName, name);
        property.SetValue(source, value);
    }

    private static void SetNullablePropertyValue(object source, string name, object value)
    {
        var property = source.GetType().GetProperty(name, InstanceFlags);
        if (property?.CanWrite == true)
        {
            var nullableValue = Nullable.GetUnderlyingType(property.PropertyType) is null
                ? value
                : Activator.CreateInstance(property.PropertyType, value);
            property.SetValue(source, nullableValue);
        }
    }

    private static void SetEnumPropertyValue(object source, string name, string enumName)
    {
        var property = source.GetType().GetProperty(name, InstanceFlags)
            ?? throw new MissingMemberException(source.GetType().FullName, name);
        property.SetValue(source, Enum.Parse(property.PropertyType, enumName, ignoreCase: false));
    }

    private static object InvokeRequired(object source, string name)
    {
        return InvokeOptional(source, name)
            ?? throw new MissingMethodException(source.GetType().FullName, name);
    }

    private static object? InvokeOptional(object source, string name)
    {
        return source.GetType().GetMethod(name, InstanceFlags, Type.EmptyTypes)?.Invoke(source, null);
    }
}
