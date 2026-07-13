namespace AtasReplayTrader;

public sealed class ReplayTradeSmartImportPlan
{
    public string Instrument { get; init; } = string.Empty;
    public string TimeFrame { get; init; } = string.Empty;
    public DateTime RequiredStartTime { get; init; }
    public DateTime RequiredEndTime { get; init; }
    public DateTime LoadStartDate { get; init; }
    public DateTime LoadEndDate { get; init; }

    public static bool TryCreate(
        IReadOnlyList<ReplayTrade> trades,
        int daysBefore,
        int daysAfter,
        out ReplayTradeSmartImportPlan? plan,
        out string error)
    {
        plan = null;
        error = string.Empty;

        if (trades.Count == 0)
        {
            error = "No replay trades found";
            return false;
        }

        if (daysBefore < 0 || daysAfter < 0)
        {
            error = "Import date padding cannot be negative";
            return false;
        }

        var instrument = trades[0].Instrument.Trim();
        var timeFrame = trades[0].TimeFrame.Trim();
        if (instrument.Length == 0 || timeFrame.Length == 0)
        {
            error = "Replay instrument and timeframe are required";
            return false;
        }

        if (trades.Any(x => !string.Equals(x.Instrument.Trim(), instrument, StringComparison.Ordinal)))
        {
            error = "Smart Import requires one instrument per CSV";
            return false;
        }

        if (trades.Any(x => !string.Equals(x.TimeFrame.Trim(), timeFrame, StringComparison.Ordinal)))
        {
            error = "Smart Import requires one timeframe per CSV";
            return false;
        }

        var times = trades
            .SelectMany(x => new DateTime?[] { x.SignalTime, x.EntryTime, x.ExitTime })
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .ToList();

        var requiredStart = times.Min();
        var requiredEnd = times.Max();
        plan = new ReplayTradeSmartImportPlan
        {
            Instrument = instrument,
            TimeFrame = timeFrame,
            RequiredStartTime = requiredStart,
            RequiredEndTime = requiredEnd,
            LoadStartDate = requiredStart.Date.AddDays(-daysBefore),
            LoadEndDate = requiredEnd.Date.AddDays(daysAfter)
        };
        return true;
    }
}
