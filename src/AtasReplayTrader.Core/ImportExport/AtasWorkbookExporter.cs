using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace AtasReplayTrader;

public static class AtasWorkbookExporter
{
    public static void Write(string path, IReadOnlyList<ReplayTrade> trades, string symbol, decimal tickSize)
    {
        if (File.Exists(path))
            File.Delete(path);

        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        AddZipEntry(archive, "[Content_Types].xml", BuildContentTypesXml());
        AddZipEntry(archive, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        AddZipEntry(archive, "docProps/app.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>AtasReplayTrader</Application></Properties>");
        AddZipEntry(archive, "xl/workbook.xml", BuildWorkbookXml());
        AddZipEntry(archive, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml());
        AddZipEntry(archive, "xl/styles.xml", BuildStylesXml());
        AddZipEntry(archive, "xl/worksheets/sheet1.xml", BuildWorksheetXml(BuildStatisticsRows(trades), StatisticsColumnWidths()));
        AddZipEntry(archive, "xl/worksheets/sheet2.xml", BuildWorksheetXml(BuildLogRows(trades, symbol, tickSize), LogColumnWidths()));
        AddZipEntry(archive, "xl/worksheets/sheet3.xml", BuildWorksheetXml(BuildExecutionRows(trades, symbol), ExecutionColumnWidths()));
    }

    private static string BuildContentTypesXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
               "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
               "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
               "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
               "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
               "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
               "<Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
               "<Override PartName=\"/xl/worksheets/sheet3.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
               "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>" +
               "</Types>";
    }

    private static string BuildWorkbookXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
               "<sheets>" +
               "<sheet name=\"\u7edf\u8ba1\" sheetId=\"1\" r:id=\"rId1\"/>" +
               "<sheet name=\"\u65e5\u5fd7\" sheetId=\"2\" r:id=\"rId2\"/>" +
               "<sheet name=\"\u6267\u884c\" sheetId=\"3\" r:id=\"rId3\"/>" +
               "</sheets></workbook>";
    }

    private static string BuildWorkbookRelsXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
               "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
               "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/>" +
               "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet3.xml\"/>" +
               "<Relationship Id=\"rId4\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
               "</Relationships>";
    }

    private static string BuildStylesXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
               "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
               "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFD9EAF7\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
               "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
               "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
               "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs>" +
               "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
               "</styleSheet>";
    }

    private static string BuildWorksheetXml(IReadOnlyList<IReadOnlyList<object?>> rows, IReadOnlyDictionary<int, double> widths)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><cols>");
        foreach (var width in widths.OrderBy(x => x.Key))
            sb.Append($"<col min=\"{width.Key}\" max=\"{width.Key}\" width=\"{width.Value.ToString("0.######", CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");

        sb.Append("</cols><sheetData>");
        for (var r = 0; r < rows.Count; r++)
            AppendRow(sb, r + 1, rows[r], r == 0);

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private static void AppendRow(StringBuilder sb, int rowIndex, IReadOnlyList<object?> values, bool header)
    {
        sb.Append($"<row r=\"{rowIndex}\">");
        for (var i = 0; i < values.Count; i++)
            AppendCell(sb, rowIndex, i + 1, values[i], header);

        sb.Append("</row>");
    }

    private static void AppendCell(StringBuilder sb, int rowIndex, int columnIndex, object? value, bool header)
    {
        var reference = $"{ColumnName(columnIndex)}{rowIndex}";
        var style = header ? " s=\"1\"" : string.Empty;
        if (value is null)
        {
            sb.Append($"<c r=\"{reference}\"{style}/>");
            return;
        }

        if (value is int or long or double or float or decimal)
        {
            sb.Append($"<c r=\"{reference}\"{style}><v>{Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("0.########", CultureInfo.InvariantCulture)}</v></c>");
            return;
        }

        sb.Append($"<c r=\"{reference}\" t=\"inlineStr\"{style}><is><t>{EscapeXml(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty)}</t></is></c>");
    }

    private static IReadOnlyList<IReadOnlyList<object?>> BuildStatisticsRows(IReadOnlyList<ReplayTrade> trades)
    {
        var all = BuildStatistics(trades);
        var longs = BuildStatistics(trades.Where(x => x.Side == TradeSide.Long).ToList());
        var shorts = BuildStatistics(trades.Where(x => x.Side == TradeSide.Short).ToList());
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "\u540d\u79f0", "\u603b\u6570", "\u591a\u5934", "\u7a7a\u5934" }
        };

        foreach (var row in StatisticsRowNames())
            rows.Add(new object?[] { row.Label, row.Value(all), row.Value(longs), row.Value(shorts) });

        return rows;
    }

    private static IReadOnlyList<IReadOnlyList<object?>> BuildLogRows(IReadOnlyList<ReplayTrade> trades, string symbol, decimal tickSize)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "\u8d26\u6237", "\u54c1\u79cd", "\u5f00\u4ed3\u65f6\u95f4", "\u5f00\u4ed3\u4ef7", "\u5f00\u4ed3\u91cf", "\u5e73\u4ed3\u65f6\u95f4", "\u5e73\u4ed3\u4ef7", "\u5e73\u4ed3\u91cf", "\u4ef7\u683c\u76c8\u4e8f", "\u5229\u6da6(ticks)", "PnL", "\u5907\u6ce8" }
        };

        foreach (var trade in trades)
        {
            var direction = Direction(trade.Side);
            var pricePnl = RoundDisplay((trade.ExitPrice!.Value - trade.EntryPrice) * direction);
            var ticks = tickSize <= 0 ? 0 : RoundDisplay(pricePnl / tickSize);
            var openQty = trade.Side == TradeSide.Long ? trade.Lots : -trade.Lots;
            var closeQty = -openQty;
            rows.Add(new object?[]
            {
                "Replay",
                symbol,
                FormatDateTime(trade.EntryTime!.Value),
                trade.EntryPrice,
                openQty,
                FormatDateTime(trade.ExitTime!.Value),
                trade.ExitPrice.Value,
                closeQty,
                pricePnl,
                ticks,
                trade.PnlMoney,
                FormatFullNote(trade)
            });
        }

        return rows;
    }

    private static IReadOnlyList<IReadOnlyList<object?>> BuildExecutionRows(IReadOnlyList<ReplayTrade> trades, string symbol)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "\u8d26\u6237", "\u54c1\u79cd", "\u65f6\u95f4", "\u5e02\u573aID", "\u65b9\u5411", "\u4ef7\u683c", "\u4ea4\u6613\u91cf", "\u8def\u5f84", "\u624b\u7eed\u8d39" }
        };

        var index = 1;
        foreach (var trade in trades)
        {
            var entrySide = trade.Side == TradeSide.Long ? "Buy" : "Sell";
            var exitSide = trade.Side == TradeSide.Long ? "Sell" : "Buy";
            rows.Add(new object?[] { "Replay", symbol, FormatDateTime(trade.EntryTime!.Value), $"R{index:000000}-E", entrySide, trade.EntryPrice, trade.Lots, null, 0 });
            rows.Add(new object?[] { "Replay", symbol, FormatDateTime(trade.ExitTime!.Value), $"R{index:000000}-X", exitSide, trade.ExitPrice!.Value, trade.Lots, null, 0 });
            index++;
        }

        return rows;
    }

    private sealed class AtasStats
    {
        public int TradeCount { get; init; }
        public decimal GrossPnl { get; init; }
        public decimal NetPnl { get; init; }
        public decimal MaxDrawdown { get; init; }
        public string MaxDrawdownTime { get; init; } = string.Empty;
        public decimal MaxRelativeDrawdown { get; init; }
        public decimal ProfitFactor { get; init; }
        public decimal Profitability { get; init; }
        public int WinningTrades { get; init; }
        public decimal WinningTotal { get; init; }
        public decimal GrossProfit { get; init; }
        public decimal AverageProfit { get; init; }
        public int LosingTrades { get; init; }
        public decimal LosingTotal { get; init; }
        public decimal GrossLoss { get; init; }
        public decimal AverageLoss { get; init; }
        public decimal WinRate { get; init; }
        public decimal PayoffRatio { get; init; }
        public int TotalDays { get; init; }
        public int ProfitableDays { get; init; }
        public int LosingDays { get; init; }
        public decimal ProfitableDayPercent { get; init; }
        public decimal DailyPnl { get; init; }
        public decimal TradesPerDay { get; init; }
        public decimal BestTrade { get; init; }
        public decimal WorstTrade { get; init; }
        public decimal SharpeRatio { get; init; }
        public string AverageDuration { get; init; } = string.Empty;
        public int MaxConsecutiveWins { get; init; }
        public int MaxConsecutiveLosses { get; init; }
        public int AccountAgeDays { get; init; }
        public string LastTradeTime { get; init; } = string.Empty;
        public decimal Commission { get; init; }
    }

    private static AtasStats BuildStatistics(IReadOnlyList<ReplayTrade> trades)
    {
        if (trades.Count == 0)
            return new AtasStats();

        var ordered = trades.OrderBy(x => x.ExitTime ?? x.EntryTime ?? x.SignalTime).ToList();
        var pnls = ordered.Select(x => x.PnlMoney).ToList();
        var wins = pnls.Where(x => x > 0).ToList();
        var losses = pnls.Where(x => x < 0).ToList();
        var daily = ordered
            .GroupBy(x => (x.ExitTime ?? x.EntryTime ?? x.SignalTime).Date)
            .Select(x => x.Sum(t => t.PnlMoney))
            .ToList();

        var cumulative = 0m;
        var peak = 0m;
        var maxDrawdown = 0m;
        var maxDrawdownTime = string.Empty;
        foreach (var trade in ordered)
        {
            cumulative += trade.PnlMoney;
            peak = Math.Max(peak, cumulative);
            var drawdown = peak - cumulative;
            if (drawdown > maxDrawdown)
            {
                maxDrawdown = drawdown;
                maxDrawdownTime = FormatDateTime(trade.ExitTime ?? trade.EntryTime ?? trade.SignalTime);
            }
        }

        var first = ordered.Min(x => x.EntryTime ?? x.SignalTime).Date;
        var last = ordered.Max(x => x.ExitTime ?? x.EntryTime ?? x.SignalTime).Date;
        var accountAgeDays = Math.Max(1, (last - first).Days + 1);
        var totalDays = daily.Count;
        var grossProfit = wins.Sum();
        var grossLoss = losses.Sum();
        var averageProfit = wins.Count == 0 ? 0 : grossProfit / wins.Count;
        var averageLoss = losses.Count == 0 ? 0 : grossLoss / losses.Count;

        return new AtasStats
        {
            TradeCount = ordered.Count,
            GrossPnl = RoundDisplay(pnls.Sum()),
            NetPnl = RoundDisplay(pnls.Sum()),
            MaxDrawdown = RoundDisplay(maxDrawdown),
            MaxDrawdownTime = maxDrawdownTime,
            MaxRelativeDrawdown = peak <= 0 ? 0 : RoundDisplay(maxDrawdown / peak * 100m),
            ProfitFactor = grossLoss == 0 ? 0 : RoundDisplay(grossProfit / Math.Abs(grossLoss)),
            Profitability = ordered.Count == 0 ? 0 : RoundDisplay((decimal)wins.Count / ordered.Count),
            WinningTrades = wins.Count,
            WinningTotal = RoundDisplay(grossProfit),
            GrossProfit = RoundDisplay(grossProfit),
            AverageProfit = RoundDisplay(averageProfit),
            LosingTrades = losses.Count,
            LosingTotal = RoundDisplay(grossLoss),
            GrossLoss = RoundDisplay(grossLoss),
            AverageLoss = RoundDisplay(averageLoss),
            WinRate = ordered.Count == 0 ? 0 : RoundDisplay((decimal)wins.Count / ordered.Count * 100m),
            PayoffRatio = averageLoss == 0 ? 0 : RoundDisplay(averageProfit / Math.Abs(averageLoss)),
            TotalDays = totalDays,
            ProfitableDays = daily.Count(x => x > 0),
            LosingDays = daily.Count(x => x < 0),
            ProfitableDayPercent = totalDays == 0 ? 0 : RoundDisplay((decimal)daily.Count(x => x > 0) / totalDays * 100m),
            DailyPnl = totalDays == 0 ? 0 : RoundDisplay(pnls.Sum() / totalDays),
            TradesPerDay = totalDays == 0 ? 0 : RoundDisplay((decimal)ordered.Count / totalDays),
            BestTrade = RoundDisplay(pnls.Max()),
            WorstTrade = RoundDisplay(pnls.Min()),
            SharpeRatio = CalculateSharpe(daily),
            AverageDuration = FormatDuration(ordered),
            MaxConsecutiveWins = MaxConsecutive(ordered, x => x.PnlMoney > 0),
            MaxConsecutiveLosses = MaxConsecutive(ordered, x => x.PnlMoney < 0),
            AccountAgeDays = accountAgeDays,
            LastTradeTime = FormatDateTime(ordered.Max(x => x.ExitTime ?? x.EntryTime ?? x.SignalTime)),
            Commission = 0
        };
    }

    private static IReadOnlyList<(string Label, Func<AtasStats, object?> Value)> StatisticsRowNames()
    {
        return new (string, Func<AtasStats, object?>)[]
        {
            ("\u4ea4\u6613\u603b\u7b14\u6570", x => x.TradeCount),
            ("\u603b\u76c8\u4e8f", x => x.GrossPnl),
            ("\u51c0\u76c8\u4e8f", x => x.NetPnl),
            ("\u6700\u5927\u56de\u64a4", x => x.MaxDrawdown),
            ("\u6700\u5927\u56de\u64a4\u65e5\u671f", x => x.MaxDrawdownTime),
            ("\u6700\u5927\u76f8\u5bf9\u56de\u64a4", x => x.MaxRelativeDrawdown),
            ("\u5229\u6da6\u7cfb\u6570", x => x.ProfitFactor),
            ("\u5229\u6da6\u7387", x => x.Profitability),
            ("\u76c8\u5229\u7684\u4ea4\u6613", x => x.WinningTrades),
            ("\u76c8\u5229\u603b\u8ba1", x => x.WinningTotal),
            ("\u603b\u76c8\u5229", x => x.GrossProfit),
            ("\u5e73\u5747\u76c8\u5229", x => x.AverageProfit),
            ("\u4e8f\u635f\u7684\u4ea4\u6613", x => x.LosingTrades),
            ("\u4e8f\u635f\u603b\u989d", x => x.LosingTotal),
            ("\u603b\u4e8f\u635f", x => x.GrossLoss),
            ("\u5e73\u5747\u4e8f\u635f", x => x.AverageLoss),
            ("\u80dc\u7387", x => x.WinRate),
            ("\u76c8\u4e8f\u6bd4", x => x.PayoffRatio),
            ("\u603b\u5929\u6570", x => x.TotalDays),
            ("\u76c8\u5229\u5929\u6570", x => x.ProfitableDays),
            ("\u4e8f\u635f\u5929\u6570", x => x.LosingDays),
            ("\u76c8\u5229\u65e5%", x => x.ProfitableDayPercent),
            ("\u6bcf\u65e5\u76c8\u4e8f", x => x.DailyPnl),
            ("\u6700\u4f73\u4ea4\u6613", x => x.BestTrade),
            ("\u6700\u5dee\u4ea4\u6613", x => x.WorstTrade),
            ("\u590f\u666e\u6bd4\u7387", x => x.SharpeRatio),
            ("\u6bcf\u65e5\u4ea4\u6613\u6b21\u6570", x => x.TradesPerDay),
            ("\u5e73\u5747\u4ea4\u6613\u65f6\u957f", x => x.AverageDuration),
            ("\u6700\u5927\u8fde\u7eed\u76c8\u5229", x => x.MaxConsecutiveWins),
            ("\u6700\u5927\u8fde\u7eed\u4e8f\u635f", x => x.MaxConsecutiveLosses),
            ("\u8d26\u6237\u5e74\u9f84(\u5929)", x => x.AccountAgeDays),
            ("\u6700\u540e\u4ea4\u6613\u65e5\u671f", x => x.LastTradeTime),
            ("\u624b\u7eed\u8d39", x => x.Commission)
        };
    }

    private static IReadOnlyDictionary<int, double> StatisticsColumnWidths()
    {
        return new Dictionary<int, double>
        {
            [1] = 14,
            [2] = 18,
            [3] = 18,
            [4] = 18
        };
    }

    private static IReadOnlyDictionary<int, double> LogColumnWidths()
    {
        return new Dictionary<int, double>
        {
            [1] = 12,
            [2] = 20,
            [3] = 19,
            [4] = 10,
            [5] = 8,
            [6] = 19,
            [7] = 10,
            [8] = 8,
            [9] = 10,
            [10] = 12,
            [11] = 10,
            [12] = 24
        };
    }

    private static IReadOnlyDictionary<int, double> ExecutionColumnWidths()
    {
        return new Dictionary<int, double>
        {
            [1] = 12,
            [2] = 20,
            [3] = 19,
            [4] = 14,
            [5] = 8,
            [6] = 10,
            [7] = 8,
            [8] = 8,
            [9] = 8
        };
    }

    private static decimal CalculateSharpe(IReadOnlyList<decimal> values)
    {
        if (values.Count < 2)
            return 0;

        var average = values.Average();
        var variance = values.Sum(x => (x - average) * (x - average)) / values.Count;
        if (variance <= 0)
            return 0;

        var stdDev = (decimal)Math.Sqrt((double)variance);
        return stdDev == 0 ? 0 : RoundDisplay(average / stdDev * (decimal)Math.Sqrt(252));
    }

    private static string FormatDuration(IReadOnlyList<ReplayTrade> trades)
    {
        var durations = trades
            .Where(x => x.EntryTime.HasValue && x.ExitTime.HasValue)
            .Select(x => x.ExitTime!.Value - x.EntryTime!.Value)
            .Where(x => x.Ticks >= 0)
            .ToList();

        if (durations.Count == 0)
            return string.Empty;

        var averageTicks = (long)durations.Average(x => x.Ticks);
        var average = TimeSpan.FromTicks(averageTicks);
        if (average.TotalHours >= 1)
            return $"{(int)average.TotalHours}h {average.Minutes}m";

        if (average.TotalMinutes >= 1)
            return $"{(int)average.TotalMinutes}m";

        return $"{Math.Max(1, (int)Math.Round(average.TotalSeconds))}s";
    }

    private static int MaxConsecutive(IReadOnlyList<ReplayTrade> trades, Func<ReplayTrade, bool> predicate)
    {
        var best = 0;
        var current = 0;
        foreach (var trade in trades)
        {
            if (predicate(trade))
            {
                current++;
                best = Math.Max(best, current);
            }
            else
            {
                current = 0;
            }
        }

        return best;
    }

    private static string FormatFullNote(ReplayTrade trade)
    {
        return string.Join(" | ", new[] { trade.Note1, trade.Note2, trade.Note3 }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim()));
    }

    private static string FormatDateTime(DateTime value)
    {
        return value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static int Direction(TradeSide side) => side == TradeSide.Long ? 1 : -1;

    private static decimal RoundDisplay(decimal value) => Math.Round(value, 8, MidpointRounding.AwayFromZero);

    private static void AddZipEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static string ColumnName(int column)
    {
        var name = string.Empty;
        while (column > 0)
        {
            column--;
            name = (char)('A' + column % 26) + name;
            column /= 26;
        }

        return name;
    }

    private static string EscapeXml(string value)
    {
        return value
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&apos;");
    }
}
