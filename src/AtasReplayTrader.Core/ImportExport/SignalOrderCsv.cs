using System.Globalization;
using System.IO;
using System.Text;

namespace AtasReplayTrader;

public static class SignalOrderCsv
{
    public static string Build(IEnumerable<SignalOrder> signals)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", Headers().Select(EscapeCsv)));

        foreach (var signal in signals)
            sb.AppendLine(string.Join(",", Fields(signal).Select(EscapeCsv)));

        return sb.ToString();
    }

    public static List<SignalOrder> ReadFromFile(string path)
    {
        return Read(File.ReadAllText(path, Encoding.UTF8));
    }

    public static List<SignalOrder> Read(string text)
    {
        var records = ParseRecords(text);
        if (records.Count == 0)
            return new List<SignalOrder>();

        var headerByName = records[0]
            .Select((name, index) => (Name: name.Trim().TrimStart('\uFEFF'), Index: index))
            .Where(x => !string.IsNullOrWhiteSpace(x.Name))
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().Index, StringComparer.OrdinalIgnoreCase);

        var requiredColumns = new[]
        {
            "signal_id",
            "symbol",
            "timeframe",
            "side",
            "entry_price",
            "stop_price",
            "target_price"
        };

        var missing = requiredColumns.Where(x => !headerByName.ContainsKey(x)).ToList();
        if (!HasAnyColumn(headerByName, "signal_time", "signal_time_utc"))
            missing.Add("signal_time or signal_time_utc");
        if (!HasAnyColumn(headerByName, "order_time", "order_time_utc"))
            missing.Add("order_time or order_time_utc");

        if (missing.Count > 0)
            throw new InvalidOperationException($"signal columns not found: {string.Join(", ", missing)}");

        var signals = new List<SignalOrder>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        for (var rowIndex = 1; rowIndex < records.Count; rowIndex++)
        {
            var row = records[rowIndex];
            if (row.All(string.IsNullOrWhiteSpace))
                continue;

            var signalId = Field(row, headerByName, "signal_id").Trim();
            if (string.IsNullOrWhiteSpace(signalId))
                continue;

            if (!seenIds.Add(signalId))
                throw new InvalidOperationException($"duplicate signal_id at row {rowIndex + 1}: {signalId}");

            var noteTimeZone = Field(row, headerByName, "note_timezone").Trim();
            var signalTimeUtc = ParseOptionalDateTime(Field(row, headerByName, "signal_time_utc"), "signal_time_utc", rowIndex);
            var orderTimeUtc = ParseOptionalDateTime(Field(row, headerByName, "order_time_utc"), "order_time_utc", rowIndex);
            var expireTimeUtc = ParseOptionalDateTime(Field(row, headerByName, "expire_time_utc"), "expire_time_utc", rowIndex);
            var expectedEntryTimeUtc = ParseOptionalDateTime(Field(row, headerByName, "expected_entry_time_utc"), "expected_entry_time_utc", rowIndex);
            var expectedExitTimeUtc = ParseOptionalDateTime(Field(row, headerByName, "expected_exit_time_utc"), "expected_exit_time_utc", rowIndex);
            var zoneTimeUtc = ParseOptionalDateTime(Field(row, headerByName, "zone_time_utc"), "zone_time_utc", rowIndex);

            signals.Add(new SignalOrder
            {
                SignalId = signalId,
                SchemaVersion = Field(row, headerByName, "schema_version").Trim(),
                RecordType = Field(row, headerByName, "record_type").Trim(),
                Symbol = Field(row, headerByName, "symbol").Trim(),
                TimeFrame = Field(row, headerByName, "timeframe").Trim(),
                Candidate = Field(row, headerByName, "candidate").Trim(),
                TimePolicy = Field(row, headerByName, "time_policy").Trim(),
                Split = Field(row, headerByName, "split").Trim(),
                Side = ParseSide(Field(row, headerByName, "side"), rowIndex),
                Direction = Field(row, headerByName, "direction").Trim(),
                SignalTime = signalTimeUtc.HasValue
                    ? ConvertUtcToSignalTime(signalTimeUtc.Value, noteTimeZone)
                    : ParseDateTime(Field(row, headerByName, "signal_time"), "signal_time", rowIndex),
                SignalTimeUtc = signalTimeUtc,
                OrderTime = orderTimeUtc.HasValue
                    ? ConvertUtcToSignalTime(orderTimeUtc.Value, noteTimeZone)
                    : ParseDateTime(Field(row, headerByName, "order_time"), "order_time", rowIndex),
                OrderTimeUtc = orderTimeUtc,
                EntryPrice = ParseDecimal(Field(row, headerByName, "entry_price"), "entry_price", rowIndex),
                StopPrice = ParseDecimal(Field(row, headerByName, "stop_price"), "stop_price", rowIndex),
                TargetPrice = ParseDecimal(Field(row, headerByName, "target_price"), "target_price", rowIndex),
                ExpireTime = expireTimeUtc.HasValue
                    ? ConvertUtcToSignalTime(expireTimeUtc.Value, noteTimeZone)
                    : ParseOptionalDateTime(Field(row, headerByName, "expire_time"), "expire_time", rowIndex),
                ExpireTimeUtc = expireTimeUtc,
                SignalValidForExecution = ParseOptionalBool(Field(row, headerByName, "signal_valid_for_execution"), "signal_valid_for_execution", rowIndex),
                Status = Field(row, headerByName, "status").Trim(),
                ExpectedEntryTime = expectedEntryTimeUtc.HasValue
                    ? ConvertUtcToSignalTime(expectedEntryTimeUtc.Value, noteTimeZone)
                    : ParseOptionalDateTime(Field(row, headerByName, "expected_entry_time"), "expected_entry_time", rowIndex),
                ExpectedEntryTimeUtc = expectedEntryTimeUtc,
                ExpectedExitTime = expectedExitTimeUtc.HasValue
                    ? ConvertUtcToSignalTime(expectedExitTimeUtc.Value, noteTimeZone)
                    : ParseOptionalDateTime(Field(row, headerByName, "expected_exit_time"), "expected_exit_time", rowIndex),
                ExpectedExitTimeUtc = expectedExitTimeUtc,
                ExpectedExitReason = Field(row, headerByName, "expected_exit_reason").Trim(),
                ExpectedExitPrice = ParseOptionalDecimal(Field(row, headerByName, "expected_exit_price"), "expected_exit_price", rowIndex),
                ExpectedPnlTicks = ParseOptionalDecimal(Field(row, headerByName, "expected_pnl_ticks"), "expected_pnl_ticks", rowIndex),
                PnlMoney = ParseOptionalDecimal(Field(row, headerByName, "pnlMoney"), "pnlMoney", rowIndex),
                ExpectedRMultiple = ParseOptionalDecimal(Field(row, headerByName, "expected_r_multiple"), "expected_r_multiple", rowIndex),
                AtasStatus = Field(row, headerByName, "atas_status").Trim(),
                AtasEntryTime = ParseOptionalDateTime(Field(row, headerByName, "atas_entry_time"), "atas_entry_time", rowIndex),
                AtasExitTime = ParseOptionalDateTime(Field(row, headerByName, "atas_exit_time"), "atas_exit_time", rowIndex),
                AtasExitReason = Field(row, headerByName, "atas_exit_reason").Trim(),
                AtasExitPrice = ParseOptionalDecimal(Field(row, headerByName, "atas_exit_price"), "atas_exit_price", rowIndex),
                AtasPnlTicks = ParseOptionalDecimal(Field(row, headerByName, "atas_pnl_ticks"), "atas_pnl_ticks", rowIndex),
                AtasRMultiple = ParseOptionalDecimal(Field(row, headerByName, "atas_r_multiple"), "atas_r_multiple", rowIndex),
                AtasPnlMoney = ParseOptionalDecimal(Field(row, headerByName, "atas_pnlMoney"), "atas_pnlMoney", rowIndex),
                ResultMatch = Field(row, headerByName, "result_match").Trim(),
                MismatchReason = Field(row, headerByName, "mismatch_reason").Trim(),
                RiskTicks = ParseOptionalDecimal(Field(row, headerByName, "risk_ticks"), "risk_ticks", rowIndex),
                TargetR = ParseOptionalDecimal(Field(row, headerByName, "target_r"), "target_r", rowIndex),
                ZoneId = Field(row, headerByName, "zone_id").Trim(),
                ZoneTime = zoneTimeUtc.HasValue
                    ? ConvertUtcToSignalTime(zoneTimeUtc.Value, noteTimeZone)
                    : ParseOptionalDateTime(Field(row, headerByName, "zone_time"), "zone_time", rowIndex),
                ZoneTimeUtc = zoneTimeUtc,
                StopZoneId = Field(row, headerByName, "stop_zone_id").Trim(),
                DominantSide = Field(row, headerByName, "dominant_side").Trim(),
                DominantSize = ParseOptionalDecimal(Field(row, headerByName, "dominant_size"), "dominant_size", rowIndex),
                TotalSize = ParseOptionalDecimal(Field(row, headerByName, "total_size"), "total_size", rowIndex),
                OrderToEntryMinutes = ParseOptionalInt(Field(row, headerByName, "order_to_entry_min"), "order_to_entry_min", rowIndex),
                SameBarEntry = ParseOptionalBool(Field(row, headerByName, "same_bar_entry"), "same_bar_entry", rowIndex),
                StrategyName = Field(row, headerByName, "strategy_name").Trim(),
                Params = Field(row, headerByName, "params").Trim(),
                NoteTimeZone = noteTimeZone,
                Note = Field(row, headerByName, "note").Trim()
            });
        }

        return signals;
    }

    private static IReadOnlyList<string> Headers()
    {
        return new[]
        {
            "signal_id",
            "schema_version",
            "record_type",
            "symbol",
            "timeframe",
            "strategy_name",
            "candidate",
            "time_policy",
            "split",
            "side",
            "direction",
            "signal_time_utc",
            "order_time_utc",
            "entry_price",
            "stop_price",
            "target_price",
            "expire_time_utc",
            "signal_valid_for_execution",
            "status",
            "expected_entry_time_utc",
            "expected_exit_time_utc",
            "expected_exit_reason",
            "expected_exit_price",
            "expected_pnl_ticks",
            "pnlMoney",
            "expected_r_multiple",
            "atas_status",
            "atas_entry_time",
            "atas_exit_time",
            "atas_exit_reason",
            "atas_exit_price",
            "atas_pnl_ticks",
            "atas_r_multiple",
            "atas_pnlMoney",
            "result_match",
            "mismatch_reason",
            "risk_ticks",
            "target_r",
            "zone_id",
            "zone_time_utc",
            "stop_zone_id",
            "dominant_side",
            "dominant_size",
            "total_size",
            "order_to_entry_min",
            "same_bar_entry",
            "params",
            "note_timezone",
            "note"
        };
    }

    private static IReadOnlyList<string> Fields(SignalOrder signal)
    {
        return new[]
        {
            signal.SignalId,
            signal.SchemaVersion,
            signal.RecordType,
            signal.Symbol,
            signal.TimeFrame,
            signal.StrategyName,
            signal.Candidate,
            signal.TimePolicy,
            signal.Split,
            signal.Side.ToString(),
            signal.Direction,
            FormatUtc(signal.SignalTimeUtc),
            FormatUtc(signal.OrderTimeUtc),
            FormatDecimal(signal.EntryPrice),
            FormatDecimal(signal.StopPrice),
            FormatDecimal(signal.TargetPrice),
            FormatUtc(signal.ExpireTimeUtc),
            FormatBool(signal.SignalValidForExecution),
            signal.Status,
            FormatUtc(signal.ExpectedEntryTimeUtc),
            FormatUtc(signal.ExpectedExitTimeUtc),
            signal.ExpectedExitReason,
            FormatOptionalDecimal(signal.ExpectedExitPrice),
            FormatOptionalDecimal(signal.ExpectedPnlTicks),
            FormatOptionalDecimal(signal.PnlMoney),
            FormatOptionalDecimal(signal.ExpectedRMultiple),
            signal.AtasStatus,
            FormatDateTime(signal.AtasEntryTime),
            FormatDateTime(signal.AtasExitTime),
            signal.AtasExitReason,
            FormatOptionalDecimal(signal.AtasExitPrice),
            FormatOptionalDecimal(signal.AtasPnlTicks),
            FormatOptionalDecimal(signal.AtasRMultiple),
            FormatOptionalDecimal(signal.AtasPnlMoney),
            signal.ResultMatch,
            signal.MismatchReason,
            FormatOptionalDecimal(signal.RiskTicks),
            FormatOptionalDecimal(signal.TargetR),
            signal.ZoneId,
            FormatUtc(signal.ZoneTimeUtc),
            signal.StopZoneId,
            signal.DominantSide,
            FormatOptionalDecimal(signal.DominantSize),
            FormatOptionalDecimal(signal.TotalSize),
            signal.OrderToEntryMinutes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            FormatBool(signal.SameBarEntry),
            signal.Params,
            signal.NoteTimeZone,
            signal.Note
        };
    }

    private static List<string[]> ParseRecords(string text)
    {
        var records = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }

                continue;
            }

            if (ch == '"')
            {
                inQuotes = true;
                continue;
            }

            if (ch == ',')
            {
                row.Add(field.ToString());
                field.Clear();
                continue;
            }

            if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;

                row.Add(field.ToString());
                field.Clear();
                records.Add(row.ToArray());
                row.Clear();
                continue;
            }

            field.Append(ch);
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            records.Add(row.ToArray());
        }

        return records;
    }

    private static string Field(IReadOnlyList<string> row, IReadOnlyDictionary<string, int> headerByName, string name)
    {
        return headerByName.TryGetValue(name, out var index) && index < row.Count
            ? row[index]
            : string.Empty;
    }

    private static bool HasAnyColumn(IReadOnlyDictionary<string, int> headerByName, params string[] names)
    {
        return names.Any(headerByName.ContainsKey);
    }

    private static TradeSide ParseSide(string value, int rowIndex)
    {
        var normalized = value.Trim();
        if (normalized.Equals("buy", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("long", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("多", StringComparison.Ordinal))
            return TradeSide.Long;

        if (normalized.Equals("sell", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("short", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("空", StringComparison.Ordinal))
            return TradeSide.Short;

        throw new InvalidOperationException($"invalid side at row {rowIndex + 1}: {value}");
    }

    private static DateTime ParseDateTime(string value, string column, int rowIndex)
    {
        return ParseOptionalDateTime(value, column, rowIndex)
               ?? throw new InvalidOperationException($"missing {column} at row {rowIndex + 1}");
    }

    private static DateTime? ParseOptionalDateTime(string value, string column, int rowIndex)
    {
        value = value.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ||
            DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out parsed))
            return parsed;

        throw new InvalidOperationException($"invalid {column} at row {rowIndex + 1}: {value}");
    }

    private static decimal ParseDecimal(string value, string column, int rowIndex)
    {
        value = value.Trim();
        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ||
            decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out parsed))
            return parsed;

        throw new InvalidOperationException($"invalid {column} at row {rowIndex + 1}: {value}");
    }

    private static decimal? ParseOptionalDecimal(string value, string column, int rowIndex)
    {
        value = value.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ||
            decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out parsed))
            return parsed;

        throw new InvalidOperationException($"invalid {column} at row {rowIndex + 1}: {value}");
    }

    private static int? ParseOptionalInt(string value, string column, int rowIndex)
    {
        value = value.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        throw new InvalidOperationException($"invalid {column} at row {rowIndex + 1}: {value}");
    }

    private static bool? ParseOptionalBool(string value, string column, int rowIndex)
    {
        value = value.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (bool.TryParse(value, out var parsed))
            return parsed;

        if (value == "1")
            return true;

        if (value == "0")
            return false;

        throw new InvalidOperationException($"invalid {column} at row {rowIndex + 1}: {value}");
    }

    private static DateTime ConvertUtcToSignalTime(DateTime value, string noteTimeZone)
    {
        var utc = value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        var converted = TimeZoneInfo.ConvertTimeFromUtc(utc, ResolveTimeZone(noteTimeZone));
        return DateTime.SpecifyKind(converted, DateTimeKind.Unspecified);
    }

    private static TimeZoneInfo ResolveTimeZone(string noteTimeZone)
    {
        if (string.IsNullOrWhiteSpace(noteTimeZone))
            return TimeZoneInfo.Local;

        var id = noteTimeZone.Trim();
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch
        {
            if (id.Equals("Asia/Shanghai", StringComparison.OrdinalIgnoreCase) ||
                id.Equals("UTC+8", StringComparison.OrdinalIgnoreCase))
                return TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");

            return TimeZoneInfo.Local;
        }
    }

    private static string EscapeCsv(string value)
    {
        if (!value.Contains(',') && !value.Contains('"') && !value.Contains('\n') && !value.Contains('\r'))
            return value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string FormatUtc(DateTime? value)
    {
        if (!value.HasValue)
            return string.Empty;

        var utc = value.Value.Kind == DateTimeKind.Utc
            ? value.Value
            : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);
        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    private static string FormatDateTime(DateTime? value)
    {
        return value?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string FormatDecimal(decimal value)
    {
        return value.ToString("0.########", CultureInfo.InvariantCulture);
    }

    private static string FormatOptionalDecimal(decimal? value)
    {
        return value?.ToString("0.########", CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string FormatBool(bool? value)
    {
        return value?.ToString().ToLowerInvariant() ?? string.Empty;
    }
}
