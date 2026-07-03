using AtasReplayTrader;
using System.IO.Compression;

var tests = new (string Name, Action Run)[]
{
    ("fixed RR long target", FixedRewardRiskLongTarget),
    ("manual target validates short side", ManualTargetShortSide),
    ("auto side from entry and stop", AutoSideFromEntryStop),
    ("market trade wins at target", MarketTradeWinsAtTarget),
    ("limit trade records no fill", LimitTradeRecordsNoFill),
    ("same candle stop is conservative", SameCandleStopIsConservative),
    ("statistics count completed trades", StatisticsCountCompletedTrades),
    ("trade tags normalize and filter", TradeTagsNormalizeAndFilter),
    ("csv roundtrip preserves restore fields", CsvRoundtripPreservesRestoreFields),
    ("store saves and loads json", StoreSavesAndLoadsJson),
    ("atas workbook exports package", AtasWorkbookExportsPackage)
};

var failures = new List<string>();
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception ex)
    {
        failures.Add($"{test.Name}: {ex.Message}");
        Console.WriteLine($"FAIL {test.Name}: {ex.Message}");
    }
}

if (failures.Count > 0)
{
    Console.WriteLine();
    Console.WriteLine("Failures:");
    foreach (var failure in failures)
        Console.WriteLine($"- {failure}");

    Environment.Exit(1);
}

static void FixedRewardRiskLongTarget()
{
    var result = TradePricing.BuildFixedRewardRisk(TradeSide.Long, 100m, 98m, 1.5m, RoundToQuarter);

    AssertTrue(result.Success, result.Error);
    AssertEqual(2m, result.RiskPoints);
    AssertEqual(103m, result.TargetPrice);
    AssertEqual(1.5m, result.RewardRiskRatio);
}

static void ManualTargetShortSide()
{
    var result = TradePricing.BuildManualTarget(TradeSide.Short, 100m, 102m, 96m);

    AssertTrue(result.Success, result.Error);
    AssertEqual(2m, result.RiskPoints);
    AssertEqual(2m, result.RewardRiskRatio);
}

static void AutoSideFromEntryStop()
{
    var side = TradePricing.ResolveTradeSide(
        autoSideFromEntryStop: true,
        configuredSide: TradeSide.Short,
        mode: EntryMode.Limit,
        entryPrice: 100m,
        stopPrice: 98m);

    AssertEqual(TradeSide.Long, side);
}

static void MarketTradeWinsAtTarget()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Market, TradeSide.Long, signalTime);
    var candles = new[]
    {
        Candle(0, signalTime, 100m, 101m, 99m, 100m),
        Candle(1, signalTime.AddMinutes(1), 100m, 103m, 99.5m, 102m)
    };

    TradeEvaluator.Evaluate(trade, candles, scanStartBar: 1);

    AssertEqual(TradeResult.Win, trade.Result);
    AssertEqual(102m, trade.ExitPrice);
    AssertEqual(2m, trade.RMultiple);
    AssertEqual(200m, trade.PnlMoney);
}

static void LimitTradeRecordsNoFill()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime);
    trade.EntryPrice = 99m;
    var candles = new[]
    {
        Candle(0, signalTime, 100m, 101m, 99.5m, 100m),
        Candle(1, signalTime.AddMinutes(1), 100m, 101m, 99.25m, 100.5m)
    };

    TradeEvaluator.Evaluate(trade, candles, scanStartBar: 1);

    AssertEqual(TradeResult.NoFill, trade.Result);
    AssertEqual(0m, trade.RMultiple);
}

static void SameCandleStopIsConservative()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Market, TradeSide.Long, signalTime);
    var candles = new[]
    {
        Candle(0, signalTime, 100m, 101m, 99m, 100m),
        Candle(1, signalTime.AddMinutes(1), 100m, 103m, 97m, 101m)
    };

    TradeEvaluator.Evaluate(trade, candles, scanStartBar: 1);

    AssertEqual(TradeResult.Loss, trade.Result);
    AssertEqual(98m, trade.ExitPrice);
    AssertEqual(-1m, trade.RMultiple);
}

static void StatisticsCountCompletedTrades()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var win = NewTrade(EntryMode.Market, TradeSide.Long, signalTime);
    win.Result = TradeResult.Win;
    win.EntryTime = signalTime;
    win.ExitTime = signalTime.AddMinutes(1);
    win.ExitPrice = 102m;
    win.PnlMoney = 200m;

    var loss = NewTrade(EntryMode.Market, TradeSide.Long, signalTime.AddMinutes(2));
    loss.Id = "loss";
    loss.Result = TradeResult.Loss;
    loss.EntryTime = loss.SignalTime;
    loss.ExitTime = loss.SignalTime.AddMinutes(1);
    loss.ExitPrice = 98m;
    loss.PnlMoney = -200m;

    var open = NewTrade(EntryMode.Market, TradeSide.Long, signalTime.AddMinutes(4));
    open.Id = "open";
    open.Result = TradeResult.Open;

    var noFill = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime.AddMinutes(6));
    noFill.Id = "no-fill";
    noFill.Result = TradeResult.NoFill;

    var stats = TradeStatistics.Calculate(new[] { win, loss, open, noFill });

    AssertEqual(2, stats.TradeCount);
    AssertEqual(1, stats.WinningTrades);
    AssertEqual(1, stats.LosingTrades);
    AssertEqual(50m, stats.WinRate);
    AssertEqual(1, stats.OpenTrades);
    AssertEqual(1, stats.NoFillTrades);
}

static void CsvRoundtripPreservesRestoreFields()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0, DateTimeKind.Local);
    var trade = NewTrade(EntryMode.Market, TradeSide.Long, signalTime);
    trade.EntryTime = signalTime;
    trade.ExitTime = signalTime.AddMinutes(2);
    trade.ExitPrice = 102m;
    trade.Result = TradeResult.Win;
    trade.Note1 = "setup, pullback";
    trade.Note2 = "quoted \"note\"";
    trade.Note3 = "line one\nline two";
    trade.Tags = new List<string> { "突破", "回踩", "非活跃盘面" };

    var csv = ReplayTradeCsv.Build(new[] { trade });
    var restored = ReplayTradeCsv.Read(csv, _ => 12, () => "UTC+8");

    AssertEqual(1, restored.Count);
    AssertEqual(trade.Id, restored[0].Id);
    AssertEqual(12, restored[0].SignalBar);
    AssertEqual(trade.Note1, restored[0].Note1);
    AssertEqual(trade.Note2, restored[0].Note2);
    AssertEqual(trade.Note3, restored[0].Note3);
    AssertSequenceEqual(trade.Tags, restored[0].Tags);
    AssertEqual(200m, restored[0].PnlMoney);
}

static void TradeTagsNormalizeAndFilter()
{
    var tags = TradeTags.Parse("突破; 回踩,突破；不追单，，");

    AssertSequenceEqual(new[] { "突破", "回踩", "不追单" }, tags);
    AssertEqual("突破;回踩;不追单", TradeTags.Format(tags));
    AssertTrue(TradeTags.MatchesAny(tags, TradeTags.Parse("震荡,回踩")), "expected any-tag filter match");
    AssertTrue(!TradeTags.MatchesAny(tags, TradeTags.Parse("震荡")), "expected unmatched filter to fail");
    AssertTrue(TradeTags.MatchesAny(tags, Array.Empty<string>()), "empty filter should match all trades");
}

static void StoreSavesAndLoadsJson()
{
    var root = Path.Combine(Path.GetTempPath(), "AtasReplayTraderTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(root, "trades.json");
    var store = new ReplayTradeStore(path);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Short, new DateTime(2026, 1, 2, 10, 0, 0));
    trade.Id = "store-test";
    trade.Tags = new List<string> { "突破", "回踩" };

    store.Save(new StoreState { Trades = { trade } });
    var restored = store.Load();

    AssertEqual(1, restored.Trades.Count);
    AssertEqual("store-test", restored.Trades[0].Id);
    AssertEqual(TradeSide.Short, restored.Trades[0].Side);
    AssertSequenceEqual(trade.Tags, restored.Trades[0].Tags);

    Directory.Delete(root, recursive: true);
}

static void AtasWorkbookExportsPackage()
{
    var root = Path.Combine(Path.GetTempPath(), "AtasReplayTraderTests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    var path = Path.Combine(root, "atas.xlsx");
    var signalTime = new DateTime(2026, 1, 3, 9, 30, 0);
    var trade = NewTrade(EntryMode.Market, TradeSide.Long, signalTime);
    trade.EntryTime = signalTime;
    trade.ExitTime = signalTime.AddMinutes(3);
    trade.ExitPrice = 102m;
    trade.Result = TradeResult.Win;
    trade.PnlMoney = 200m;

    AtasWorkbookExporter.Write(path, new[] { trade }, "TEST", 0.25m);

    using (var archive = ZipFile.OpenRead(path))
    {
        AssertTrue(archive.GetEntry("xl/workbook.xml") is not null, "missing workbook");
        AssertTrue(archive.GetEntry("xl/styles.xml") is not null, "missing styles");
        AssertTrue(archive.GetEntry("xl/worksheets/sheet1.xml") is not null, "missing statistics sheet");
        AssertTrue(archive.GetEntry("xl/worksheets/sheet2.xml") is not null, "missing log sheet");
        AssertTrue(archive.GetEntry("xl/worksheets/sheet3.xml") is not null, "missing execution sheet");

        using var workbookStream = archive.GetEntry("xl/workbook.xml")!.Open();
        using var reader = new StreamReader(workbookStream);
        var workbookXml = reader.ReadToEnd();
        AssertTrue(workbookXml.Contains("sheetId=\"1\""), "missing sheet 1");
        AssertTrue(workbookXml.Contains("sheetId=\"2\""), "missing sheet 2");
        AssertTrue(workbookXml.Contains("sheetId=\"3\""), "missing sheet 3");
    }

    Directory.Delete(root, recursive: true);
}

static ReplayTrade NewTrade(EntryMode mode, TradeSide side, DateTime signalTime)
{
    return new ReplayTrade
    {
        Id = "test",
        Instrument = "TEST",
        TimeFrame = "M1",
        Side = side,
        Mode = mode,
        Result = TradeResult.Open,
        SignalTime = signalTime,
        SignalBar = 0,
        EntryPrice = 100m,
        StopPrice = side == TradeSide.Long ? 98m : 102m,
        TargetPrice = side == TradeSide.Long ? 102m : 98m,
        RiskPoints = 2m,
        RewardRiskRatio = 2m,
        Lots = 1,
        PointValue = 100m,
        TargetMode = TargetMode.FixedRewardRisk,
        CreatedAt = signalTime
    };
}

static ReplayCandle Candle(int bar, DateTime time, decimal open, decimal high, decimal low, decimal close)
{
    return new ReplayCandle
    {
        Bar = bar,
        Time = time,
        Open = open,
        High = high,
        Low = low,
        Close = close
    };
}

static decimal RoundToQuarter(decimal value)
{
    return Math.Round(value / 0.25m, MidpointRounding.AwayFromZero) * 0.25m;
}

static void AssertTrue(bool value, string message)
{
    if (!value)
        throw new InvalidOperationException(message);
}

static void AssertEqual<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"expected {expected}, actual {actual}");
}

static void AssertSequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual)
{
    var expectedList = expected.ToList();
    var actualList = actual.ToList();
    if (!expectedList.SequenceEqual(actualList))
        throw new InvalidOperationException($"expected [{string.Join(", ", expectedList)}], actual [{string.Join(", ", actualList)}]");
}
