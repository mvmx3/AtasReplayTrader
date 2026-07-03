using System.Globalization;
using System.IO;
using System.Text;

namespace AtasReplayTrader;

public static class SignalOrderCsv
{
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
            "signal_time",
            "order_time",
            "entry_price",
            "stop_price",
            "target_price"
        };

        var missing = requiredColumns.Where(x => !headerByName.ContainsKey(x)).ToList();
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

            signals.Add(new SignalOrder
            {
                SignalId = signalId,
                Symbol = Field(row, headerByName, "symbol").Trim(),
                TimeFrame = Field(row, headerByName, "timeframe").Trim(),
                Side = ParseSide(Field(row, headerByName, "side"), rowIndex),
                SignalTime = ParseDateTime(Field(row, headerByName, "signal_time"), "signal_time", rowIndex),
                OrderTime = ParseDateTime(Field(row, headerByName, "order_time"), "order_time", rowIndex),
                EntryPrice = ParseDecimal(Field(row, headerByName, "entry_price"), "entry_price", rowIndex),
                StopPrice = ParseDecimal(Field(row, headerByName, "stop_price"), "stop_price", rowIndex),
                TargetPrice = ParseDecimal(Field(row, headerByName, "target_price"), "target_price", rowIndex),
                ExpireTime = ParseOptionalDateTime(Field(row, headerByName, "expire_time"), "expire_time", rowIndex),
                StrategyName = Field(row, headerByName, "strategy_name").Trim(),
                Params = Field(row, headerByName, "params").Trim(),
                Note = Field(row, headerByName, "note").Trim()
            });
        }

        return signals;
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
}
