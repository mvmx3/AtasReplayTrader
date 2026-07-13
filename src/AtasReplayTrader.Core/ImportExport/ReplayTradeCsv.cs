using System.Globalization;
using System.IO;
using System.Text;

namespace AtasReplayTrader;

public static class ReplayTradeCsv
{
    public static string Build(IEnumerable<ReplayTrade> trades)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", Headers().Select(EscapeCsv)));

        foreach (var trade in trades)
            sb.AppendLine(string.Join(",", Fields(trade).Select(EscapeCsv)));

        return sb.ToString();
    }

    public static List<ReplayTrade> ReadFromFile(
        string path,
        Func<DateTime, int> resolveBar,
        Func<string> defaultTimeZone)
    {
        return Read(File.ReadAllText(path, Encoding.UTF8), resolveBar, defaultTimeZone);
    }

    public static List<ReplayTrade> Read(
        string text,
        Func<DateTime, int> resolveBar,
        Func<string> defaultTimeZone)
    {
        var records = ParseRecords(text);
        if (records.Count == 0)
            return new List<ReplayTrade>();

        var headers = records[0];
        var headerByName = headers
            .Select((name, index) => (Name: name.Trim().TrimStart('\uFEFF'), Index: index))
            .Where(x => !string.IsNullOrWhiteSpace(x.Name))
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().Index, StringComparer.OrdinalIgnoreCase);

        var requiredColumns = new[]
        {
            "replayTradeId",
            "replayInstrument",
            "replayTimeFrame",
            "replaySide",
            "replayMode",
            "replayResult",
            "replaySignalTime",
            "replayEntryPrice",
            "replayStopPrice",
            "replayTargetPrice",
            "replayRiskPoints",
            "replayRewardRiskRatio",
            "replayLots",
            "replayPointValue",
            "replayRMultiple"
        };

        var missing = requiredColumns.Where(x => !headerByName.ContainsKey(x)).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"restore columns not found: {string.Join(", ", missing)}");

        var trades = new List<ReplayTrade>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        for (var rowIndex = 1; rowIndex < records.Count; rowIndex++)
        {
            var row = records[rowIndex];
            if (row.All(string.IsNullOrWhiteSpace))
                continue;

            var id = Field(row, headerByName, "replayTradeId").Trim();
            if (string.IsNullOrWhiteSpace(id))
                continue;

            if (!seenIds.Add(id))
                throw new InvalidOperationException($"duplicate replayTradeId at row {rowIndex + 1}: {id}");

            var signalTime = ParseReplayDateTime(Field(row, headerByName, "replaySignalTime"), "replaySignalTime", rowIndex);
            var trade = new ReplayTrade
            {
                Id = id,
                Instrument = Field(row, headerByName, "replayInstrument").Trim(),
                TimeFrame = Field(row, headerByName, "replayTimeFrame").Trim(),
                Side = ParseEnum<TradeSide>(Field(row, headerByName, "replaySide"), "replaySide", rowIndex),
                Mode = ParseEnum<EntryMode>(Field(row, headerByName, "replayMode"), "replayMode", rowIndex),
                Result = ParseEnum<TradeResult>(Field(row, headerByName, "replayResult"), "replayResult", rowIndex),
                SignalTime = signalTime,
                SignalBar = resolveBar(signalTime),
                EntryTime = ParseOptionalReplayDateTime(Field(row, headerByName, "replayEntryTime"), "replayEntryTime", rowIndex),
                ExitTime = ParseOptionalReplayDateTime(Field(row, headerByName, "replayExitTime"), "replayExitTime", rowIndex),
                EntryPrice = ParseDecimal(Field(row, headerByName, "replayEntryPrice"), "replayEntryPrice", rowIndex),
                StopPrice = ParseDecimal(Field(row, headerByName, "replayStopPrice"), "replayStopPrice", rowIndex),
                TargetPrice = ParseDecimal(Field(row, headerByName, "replayTargetPrice"), "replayTargetPrice", rowIndex),
                ExitPrice = ParseOptionalDecimal(Field(row, headerByName, "replayExitPrice"), "replayExitPrice", rowIndex),
                RiskPoints = ParseDecimal(Field(row, headerByName, "replayRiskPoints"), "replayRiskPoints", rowIndex),
                RewardRiskRatio = ParseDecimal(Field(row, headerByName, "replayRewardRiskRatio"), "replayRewardRiskRatio", rowIndex),
                TargetMode = ParseOptionalEnum(Field(row, headerByName, "replayTargetMode"), TargetMode.FixedRewardRisk),
                Lots = ParseInt(Field(row, headerByName, "replayLots"), "replayLots", rowIndex),
                PointValue = ParseDecimal(Field(row, headerByName, "replayPointValue"), "replayPointValue", rowIndex),
                RMultiple = ParseDecimal(Field(row, headerByName, "replayRMultiple"), "replayRMultiple", rowIndex),
                MaxFavorablePoints = ParseOptionalDecimal(Field(row, headerByName, "replayMaxFavorablePoints"), "replayMaxFavorablePoints", rowIndex) ?? 0,
                MaxAdversePoints = ParseOptionalDecimal(Field(row, headerByName, "replayMaxAdversePoints"), "replayMaxAdversePoints", rowIndex) ?? 0,
                MaxFavorableMoney = ParseOptionalDecimal(Field(row, headerByName, "replayMaxFavorableMoney"), "replayMaxFavorableMoney", rowIndex) ?? 0,
                MaxAdverseMoney = ParseOptionalDecimal(Field(row, headerByName, "replayMaxAdverseMoney"), "replayMaxAdverseMoney", rowIndex) ?? 0,
                TimeZone = Field(row, headerByName, "replayTimeZone").Trim(),
                CreatedAt = ParseOptionalReplayDateTime(Field(row, headerByName, "replayCreatedAt"), "replayCreatedAt", rowIndex) ?? DateTime.Now,
                Bias = ParseOptionalEnum(Field(row, headerByName, "replayBias"), MarketBias.NeutralBias),
                TagIds = TradeTags.Parse(Field(row, headerByName, "replayTagIds")),
                Tags = TradeTags.Parse(FirstNonEmptyField(row, headerByName, "replayTags", "tags", "\u6807\u7b7e")),
                Note1 = FirstNonEmptyField(row, headerByName, "replayNote1", "\u5907\u6ce81"),
                Note2 = FirstNonEmptyField(row, headerByName, "replayNote2", "\u5907\u6ce82"),
                Note3 = FirstNonEmptyField(row, headerByName, "replayNote3", "\u5907\u6ce83")
            };

            trade.PnlMoney = trade.ExitPrice.HasValue
                ? RoundDisplay((trade.ExitPrice.Value - trade.EntryPrice) * Direction(trade.Side) * trade.PointValue * trade.Lots)
                : 0;

            if (string.IsNullOrWhiteSpace(trade.TimeZone))
                trade.TimeZone = defaultTimeZone();

            trades.Add(trade);
        }

        return trades;
    }

    private static IReadOnlyList<string> Headers()
    {
        return new[]
        {
            "date",
            "symbol",
            "strategy",
            "category",
            "result",
            "pnl",
            "lots",
            "pnlMoney",
            "entryPrice",
            "exitPrice",
            "\u76d8\u4e2d\u6700\u5927\u6d6e\u76c8\u4ef7\u683c",
            "\u76d8\u4e2d\u6700\u5927\u6d6e\u4e8f\u4ef7\u683c",
            "\u76d8\u4e2d\u6700\u5927\u6d6e\u76c8\u91d1\u989d",
            "\u76d8\u4e2d\u6700\u5927\u6d6e\u4e8f\u91d1\u989d",
            "timezone",
            "entryTime",
            "exitTime",
            "score",
            "tags",
            "\u5907\u6ce81",
            "\u5907\u6ce82",
            "\u5907\u6ce83",
            "replayTradeId",
            "replayInstrument",
            "replayTimeFrame",
            "replaySide",
            "replayMode",
            "replayResult",
            "replaySignalTime",
            "replayEntryTime",
            "replayExitTime",
            "replayEntryPrice",
            "replayStopPrice",
            "replayTargetPrice",
            "replayExitPrice",
            "replayRiskPoints",
            "replayRewardRiskRatio",
            "replayTargetMode",
            "replayLots",
            "replayPointValue",
            "replayRMultiple",
            "replayMaxFavorablePoints",
            "replayMaxAdversePoints",
            "replayMaxFavorableMoney",
            "replayMaxAdverseMoney",
            "replayTimeZone",
            "replayCreatedAt",
            "replayBias",
            "replayTagIds",
            "replayTags",
            "replayNote1",
            "replayNote2",
            "replayNote3"
        };
    }

    private static IReadOnlyList<string> Fields(ReplayTrade trade)
    {
        var entryTime = trade.EntryTime ?? trade.SignalTime;
        var date = entryTime.ToString("yyyy/M/d", CultureInfo.InvariantCulture);
        var exitTime = trade.ExitTime?.ToString("H:mm", CultureInfo.InvariantCulture) ?? string.Empty;
        var exitPrice = trade.ExitPrice?.ToString("0.########", CultureInfo.InvariantCulture) ?? string.Empty;

        return new[]
        {
            date,
            trade.Instrument,
            string.Empty,
            SideLabel(trade.Side),
            ResultExportLabel(trade.Result),
            trade.RMultiple.ToString("0.########", CultureInfo.InvariantCulture),
            trade.Lots.ToString(CultureInfo.InvariantCulture),
            trade.PnlMoney.ToString("0.########", CultureInfo.InvariantCulture),
            trade.EntryPrice.ToString("0.########", CultureInfo.InvariantCulture),
            exitPrice,
            trade.MaxFavorablePoints.ToString("0.########", CultureInfo.InvariantCulture),
            trade.MaxAdversePoints.ToString("0.########", CultureInfo.InvariantCulture),
            trade.MaxFavorableMoney.ToString("0.########", CultureInfo.InvariantCulture),
            trade.MaxAdverseMoney.ToString("0.########", CultureInfo.InvariantCulture),
            trade.TimeZone,
            entryTime.ToString("H:mm", CultureInfo.InvariantCulture),
            exitTime,
            string.Empty,
            TradeTags.Format(trade.Tags),
            trade.Note1 ?? string.Empty,
            trade.Note2 ?? string.Empty,
            trade.Note3 ?? string.Empty,
            trade.Id,
            trade.Instrument,
            trade.TimeFrame,
            trade.Side.ToString(),
            trade.Mode.ToString(),
            trade.Result.ToString(),
            FormatReplayDateTime(trade.SignalTime),
            FormatReplayDateTime(trade.EntryTime),
            FormatReplayDateTime(trade.ExitTime),
            trade.EntryPrice.ToString("0.########", CultureInfo.InvariantCulture),
            trade.StopPrice.ToString("0.########", CultureInfo.InvariantCulture),
            trade.TargetPrice.ToString("0.########", CultureInfo.InvariantCulture),
            trade.ExitPrice?.ToString("0.########", CultureInfo.InvariantCulture) ?? string.Empty,
            trade.RiskPoints.ToString("0.########", CultureInfo.InvariantCulture),
            trade.RewardRiskRatio.ToString("0.########", CultureInfo.InvariantCulture),
            trade.TargetMode.ToString(),
            trade.Lots.ToString(CultureInfo.InvariantCulture),
            trade.PointValue.ToString("0.########", CultureInfo.InvariantCulture),
            trade.RMultiple.ToString("0.########", CultureInfo.InvariantCulture),
            trade.MaxFavorablePoints.ToString("0.########", CultureInfo.InvariantCulture),
            trade.MaxAdversePoints.ToString("0.########", CultureInfo.InvariantCulture),
            trade.MaxFavorableMoney.ToString("0.########", CultureInfo.InvariantCulture),
            trade.MaxAdverseMoney.ToString("0.########", CultureInfo.InvariantCulture),
            trade.TimeZone,
            FormatReplayDateTime(trade.CreatedAt),
            trade.Bias.ToString(),
            TradeTags.Format(trade.TagIds),
            TradeTags.Format(trade.Tags),
            trade.Note1 ?? string.Empty,
            trade.Note2 ?? string.Empty,
            trade.Note3 ?? string.Empty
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

    private static string FirstNonEmptyField(IReadOnlyList<string> row, IReadOnlyDictionary<string, int> headerByName, params string[] names)
    {
        foreach (var name in names)
        {
            var value = Field(row, headerByName, name).Trim();
            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }

        return string.Empty;
    }

    private static T ParseEnum<T>(string value, string column, int rowIndex)
        where T : struct
    {
        if (Enum.TryParse<T>(value.Trim(), ignoreCase: true, out var parsed))
            return parsed;

        throw new InvalidOperationException($"invalid {column} at row {rowIndex + 1}: {value}");
    }

    private static T ParseOptionalEnum<T>(string value, T fallback)
        where T : struct
    {
        return Enum.TryParse<T>(value.Trim(), ignoreCase: true, out var parsed)
            ? parsed
            : fallback;
    }

    private static DateTime ParseReplayDateTime(string value, string column, int rowIndex)
    {
        return ParseOptionalReplayDateTime(value, column, rowIndex)
               ?? throw new InvalidOperationException($"missing {column} at row {rowIndex + 1}");
    }

    private static DateTime? ParseOptionalReplayDateTime(string value, string column, int rowIndex)
    {
        value = value.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            return parsed;

        throw new InvalidOperationException($"invalid {column} at row {rowIndex + 1}: {value}");
    }

    private static decimal ParseDecimal(string value, string column, int rowIndex)
    {
        return ParseOptionalDecimal(value, column, rowIndex)
               ?? throw new InvalidOperationException($"missing {column} at row {rowIndex + 1}");
    }

    private static decimal? ParseOptionalDecimal(string value, string column, int rowIndex)
    {
        value = value.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        throw new InvalidOperationException($"invalid {column} at row {rowIndex + 1}: {value}");
    }

    private static int ParseInt(string value, string column, int rowIndex)
    {
        if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        throw new InvalidOperationException($"invalid {column} at row {rowIndex + 1}: {value}");
    }

    private static string EscapeCsv(string value)
    {
        if (!value.Contains(',') && !value.Contains('"') && !value.Contains('\n') && !value.Contains('\r'))
            return value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string FormatReplayDateTime(DateTime? value)
    {
        return value?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string SideLabel(TradeSide side) => side == TradeSide.Long ? "\u591a" : "\u7a7a";

    private static string ResultExportLabel(TradeResult result) => result switch
    {
        TradeResult.Win => "win",
        TradeResult.Loss => "loss",
        TradeResult.NoFill => "no_fill",
        _ => "open"
    };

    private static int Direction(TradeSide side) => side == TradeSide.Long ? 1 : -1;

    private static decimal RoundDisplay(decimal value) => Math.Round(value, 8, MidpointRounding.AwayFromZero);
}
