using AtasReplayTrader;
using System.IO.Compression;

var tests = new (string Name, Action Run)[]
{
    ("fixed RR long target", FixedRewardRiskLongTarget),
    ("manual target validates short side", ManualTargetShortSide),
    ("auto side from entry and stop", AutoSideFromEntryStop),
    ("market trade wins at target", MarketTradeWinsAtTarget),
    ("limit trade records no fill", LimitTradeRecordsNoFill),
    ("limit entry-bar target is ignored by default", LimitEntryBarTargetIgnoredByDefault),
    ("aggressive entry-bar target infers win", AggressiveEntryBarTargetInfersWin),
    ("aggressive entry-bar target allows open-filled short", AggressiveEntryBarTargetAllowsOpenFilledShort),
    ("aggressive entry-bar target ignores current direction", AggressiveEntryBarTargetIgnoresCurrentDirection),
    ("aggressive entry-bar target allows open-filled long", AggressiveEntryBarTargetAllowsOpenFilledLong),
    ("aggressive entry-bar target keeps stop conservative", AggressiveEntryBarTargetKeepsStopConservative),
    ("manual exit bar keeps stop priority", ManualExitBarKeepsStopPriority),
    ("manual exit bar rejects before entry", ManualExitBarRejectsBeforeEntry),
    ("same candle stop is conservative", SameCandleStopIsConservative),
    ("statistics count completed trades", StatisticsCountCompletedTrades),
    ("trade tags normalize and filter", TradeTagsNormalizeAndFilter),
    ("tag catalog migrates legacy tags", TagCatalogMigratesLegacyTags),
    ("tag catalog store saves and loads json", TagCatalogStoreSavesAndLoadsJson),
    ("signal csv parses order plan", SignalCsvParsesOrderPlan),
    ("signal csv parses atas signal v1", SignalCsvParsesAtasSignalV1),
    ("signal csv builds atas signal v1", SignalCsvBuildsAtasSignalV1),
    ("signal csv rejects duplicate ids", SignalCsvRejectsDuplicateIds),
    ("csv roundtrip preserves restore fields", CsvRoundtripPreservesRestoreFields),
    ("legacy csv defaults bias and tag ids", LegacyCsvDefaultsBiasAndTagIds),
    ("smart import plan uses buffered trade dates", SmartImportPlanUsesBufferedTradeDates),
    ("smart import plan rejects mixed timeframes", SmartImportPlanRejectsMixedTimeframes),
    ("smart import pending store saves loads and deletes", SmartImportPendingStoreSavesLoadsAndDeletes),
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

static void LimitEntryBarTargetIgnoredByDefault()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime);
    trade.EntryPrice = 99m;
    var candles = new[]
    {
        Candle(0, signalTime, 99m, 101m, 99m, 100m),
        Candle(1, signalTime.AddMinutes(1), 100.5m, 103m, 98.5m, 101m)
    };

    TradeEvaluator.Evaluate(trade, candles, scanStartBar: 1);

    AssertEqual(TradeResult.Open, trade.Result);
    AssertEqual<decimal?>(null, trade.ExitPrice);
}

static void AggressiveEntryBarTargetInfersWin()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime);
    trade.EntryPrice = 99m;
    var candles = new[]
    {
        Candle(0, signalTime, 99m, 101m, 99m, 100m),
        Candle(1, signalTime.AddMinutes(1), 100.5m, 103m, 98.5m, 101m)
    };

    TradeEvaluator.Evaluate(trade, candles, scanStartBar: 1, aggressiveEntryBarTakeProfit: true);

    AssertEqual(TradeResult.Win, trade.Result);
    AssertEqual(102m, trade.ExitPrice);
    AssertEqual(2m, trade.RMultiple);
}

static void AggressiveEntryBarTargetAllowsOpenFilledShort()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Short, signalTime);
    trade.EntryPrice = 101m;
    trade.StopPrice = 103m;
    trade.TargetPrice = 99m;
    var candles = new[]
    {
        Candle(0, signalTime, 102m, 103m, 100m, 100m),
        Candle(1, signalTime.AddMinutes(1), 101.5m, 102m, 98.5m, 100.5m)
    };

    TradeEvaluator.Evaluate(trade, candles, scanStartBar: 1, aggressiveEntryBarTakeProfit: true);

    AssertEqual(TradeResult.Win, trade.Result);
    AssertEqual(99m, trade.ExitPrice);
}

static void AggressiveEntryBarTargetIgnoresCurrentDirection()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime);
    trade.EntryPrice = 99m;
    var candles = new[]
    {
        Candle(0, signalTime, 99m, 101m, 99m, 100m),
        Candle(1, signalTime.AddMinutes(1), 102.5m, 103m, 98.5m, 101m)
    };

    TradeEvaluator.Evaluate(trade, candles, scanStartBar: 1, aggressiveEntryBarTakeProfit: true);

    AssertEqual(TradeResult.Win, trade.Result);
    AssertEqual(102m, trade.ExitPrice);
}

static void AggressiveEntryBarTargetAllowsOpenFilledLong()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime);
    trade.EntryPrice = 99m;
    var candles = new[]
    {
        Candle(0, signalTime, 99m, 101m, 99m, 100m),
        Candle(1, signalTime.AddMinutes(1), 98.8m, 103m, 98.5m, 101m)
    };

    TradeEvaluator.Evaluate(trade, candles, scanStartBar: 1, aggressiveEntryBarTakeProfit: true);

    AssertEqual(TradeResult.Win, trade.Result);
    AssertEqual(102m, trade.ExitPrice);
}

static void AggressiveEntryBarTargetKeepsStopConservative()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime);
    trade.EntryPrice = 99m;
    var candles = new[]
    {
        Candle(0, signalTime, 99m, 101m, 99m, 100m),
        Candle(1, signalTime.AddMinutes(1), 100.5m, 103m, 97.5m, 101m)
    };

    TradeEvaluator.Evaluate(trade, candles, scanStartBar: 1, aggressiveEntryBarTakeProfit: true);

    AssertEqual(TradeResult.Loss, trade.Result);
    AssertEqual(98m, trade.ExitPrice);
}

static void ManualExitBarKeepsStopPriority()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime);
    trade.EntryPrice = 99m;
    trade.EntryTime = signalTime.AddMinutes(1);
    var candles = new[]
    {
        Candle(0, signalTime, 100m, 101m, 99.5m, 100m),
        Candle(1, signalTime.AddMinutes(1), 100m, 100.5m, 98.5m, 99.5m),
        Candle(2, signalTime.AddMinutes(2), 99.5m, 103m, 97.5m, 101m)
    };

    var applied = TradeEvaluator.TryApplyManualExitBar(trade, candles, exitBar: 2, out var message);

    AssertTrue(applied, message);
    AssertEqual(TradeResult.Loss, trade.Result);
    AssertEqual(98m, trade.ExitPrice);
    AssertEqual(-1m, trade.RMultiple);
    AssertEqual(signalTime.AddMinutes(2), trade.ExitTime);
}

static void ManualExitBarRejectsBeforeEntry()
{
    var signalTime = new DateTime(2026, 1, 1, 9, 30, 0);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime);
    trade.EntryPrice = 99m;
    trade.EntryTime = signalTime.AddMinutes(2);
    var candles = new[]
    {
        Candle(0, signalTime, 100m, 101m, 99.5m, 100m),
        Candle(1, signalTime.AddMinutes(1), 100m, 103m, 98.5m, 101m),
        Candle(2, signalTime.AddMinutes(2), 100m, 101m, 98.5m, 100m)
    };

    var applied = TradeEvaluator.TryApplyManualExitBar(trade, candles, exitBar: 1, out _);

    AssertTrue(!applied, "manual exit should not apply before entry");
    AssertEqual(TradeResult.Open, trade.Result);
    AssertEqual<decimal?>(null, trade.ExitPrice);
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
    win.RMultiple = 2m;

    var loss = NewTrade(EntryMode.Market, TradeSide.Long, signalTime.AddMinutes(2));
    loss.Id = "loss";
    loss.Side = TradeSide.Short;
    loss.Result = TradeResult.Loss;
    loss.EntryTime = loss.SignalTime;
    loss.ExitTime = loss.SignalTime.AddMinutes(1);
    loss.ExitPrice = 98m;
    loss.PnlMoney = -200m;
    loss.RMultiple = -1m;

    var open = NewTrade(EntryMode.Market, TradeSide.Long, signalTime.AddMinutes(4));
    open.Id = "open";
    open.Result = TradeResult.Open;

    var noFill = NewTrade(EntryMode.Limit, TradeSide.Long, signalTime.AddMinutes(6));
    noFill.Id = "no-fill";
    noFill.Result = TradeResult.NoFill;

    var stats = TradeStatistics.Calculate(new[] { win, loss, open, noFill });

    AssertEqual(2, stats.TradeCount);
    AssertEqual(1, stats.LongTrades);
    AssertEqual(1, stats.ShortTrades);
    AssertEqual(1, stats.WinningTrades);
    AssertEqual(1, stats.LosingTrades);
    AssertEqual(50m, stats.WinRate);
    AssertEqual(1m, stats.NetR);
    AssertEqual(0.5m, stats.AverageR);
    AssertTrue(stats.TradeSharpeRatio > 0, "trade sharpe should be available for same-day trades");
    AssertEqual(0m, stats.SharpeRatio);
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
    trade.Bias = MarketBias.ShortBias;
    trade.TagIds = new List<string> { "tag-breakout", "tag-pullback", "tag-session" };
    trade.Tags = new List<string> { "突破", "回踩", "非活跃盘面" };

    var csv = ReplayTradeCsv.Build(new[] { trade });
    var restored = ReplayTradeCsv.Read(csv, _ => 12, () => "UTC+8");

    AssertEqual(1, restored.Count);
    AssertEqual(trade.Id, restored[0].Id);
    AssertEqual(12, restored[0].SignalBar);
    AssertEqual(trade.Note1, restored[0].Note1);
    AssertEqual(trade.Note2, restored[0].Note2);
    AssertEqual(trade.Note3, restored[0].Note3);
    AssertEqual(MarketBias.ShortBias, restored[0].Bias);
    AssertSequenceEqual(trade.TagIds, restored[0].TagIds);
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

static void LegacyCsvDefaultsBiasAndTagIds()
{
    var csv = string.Join(Environment.NewLine, new[]
    {
        "replayTradeId,replayInstrument,replayTimeFrame,replaySide,replayMode,replayResult,replaySignalTime,replayEntryPrice,replayStopPrice,replayTargetPrice,replayRiskPoints,replayRewardRiskRatio,replayLots,replayPointValue,replayRMultiple,tags",
        "legacy-1,TEST,M1,Long,Market,Win,2026-01-01T09:30:00,100,99,102,1,2,1,100,2,突破"
    });

    var restored = ReplayTradeCsv.Read(csv, _ => 4, () => "UTC+8");

    AssertEqual(1, restored.Count);
    AssertEqual(MarketBias.NeutralBias, restored[0].Bias);
    AssertEqual(0, restored[0].TagIds.Count);
    AssertSequenceEqual(new[] { "突破" }, restored[0].Tags);
}

static void TagCatalogMigratesLegacyTags()
{
    var catalog = new TradeTagCatalog();
    var first = NewTrade(EntryMode.Market, TradeSide.Long, new DateTime(2026, 1, 1, 9, 30, 0));
    first.Tags = new List<string> { "Breakout", "Pullback" };
    var second = NewTrade(EntryMode.Limit, TradeSide.Short, new DateTime(2026, 1, 1, 10, 0, 0));
    second.Tags = new List<string> { "breakout" };

    AssertTrue(TradeTagCatalogService.MigrateLegacyTags(catalog, new[] { first, second }), "expected migration to change data");
    AssertEqual(MarketBias.NeutralBias, first.Bias);
    AssertEqual(2, catalog.Tags.Count);
    AssertEqual(2, first.TagIds.Count);
    AssertEqual(1, second.TagIds.Count);
    AssertEqual(first.TagIds[0], second.TagIds[0]);
    AssertTrue(!TradeTagCatalogService.MigrateLegacyTags(catalog, new[] { first, second }), "migration should be idempotent");

    AssertTrue(TradeTagCatalogService.TryRename(catalog, first.TagIds[0], "Structure Breakout", out var renameError), renameError);
    AssertEqual("Structure Breakout", TradeTagCatalogService.FindById(catalog, first.TagIds[0])?.Name);
    AssertTrue(!TradeTagCatalogService.TryAdd(catalog, " structure breakout ", out _, out _), "duplicate tag name should be rejected");
    AssertTrue(TradeTagCatalogService.SynchronizeLegacyTags(catalog, new[] { first, second }), "rename should update legacy tag names");
    AssertEqual("Structure Breakout", first.Tags[0]);
    AssertEqual(2, TradeTagCatalogService.CountUsage(new[] { first, second }, first.TagIds[0]));
    AssertTrue(TradeTagCatalogService.SetActive(catalog, first.TagIds[0], false, out var activeError), activeError);
    AssertTrue(!TradeTagCatalogService.FindById(catalog, first.TagIds[0])!.Active, "tag should be disabled");

    var removedId = first.TagIds[0];
    AssertTrue(TradeTagCatalogService.Remove(catalog, new[] { first, second }, removedId), "tag should be removed");
    AssertTrue(!first.TagIds.Contains(removedId), "removed tag id should leave first trade");
    AssertTrue(!second.TagIds.Contains(removedId), "removed tag id should leave second trade");
    AssertTrue(!first.Tags.Contains("Structure Breakout"), "removed tag name should leave legacy fields");

    var importCatalog = new TradeTagCatalog();
    AssertTrue(TradeTagCatalogService.TryAdd(importCatalog, "Pullback", out var localPullback, out var addError), addError);
    var imported = NewTrade(EntryMode.Market, TradeSide.Long, new DateTime(2026, 1, 1, 11, 0, 0));
    imported.TagIds = new List<string> { "external-pullback", "external-volume" };
    imported.Tags = new List<string> { "Pullback", "Volume Expansion" };

    AssertTrue(TradeTagCatalogService.MapImportedTags(importCatalog, imported), "imported tags should map to catalog");
    AssertEqual(localPullback!.Id, imported.TagIds[0]);
    AssertEqual("external-volume", imported.TagIds[1]);
    AssertEqual(2, importCatalog.Tags.Count);
}

static void TagCatalogStoreSavesAndLoadsJson()
{
    var root = Path.Combine(Path.GetTempPath(), "AtasReplayTraderTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(root, "tag-catalog.json");
    var store = new TradeTagCatalogStore(path);
    var catalog = new TradeTagCatalog();
    AssertTrue(TradeTagCatalogService.TryAdd(catalog, "下方大单", out var created, out var error), error);

    store.Save(catalog);
    var restored = store.Load();

    AssertEqual(1, restored.Tags.Count);
    AssertEqual(created!.Id, restored.Tags[0].Id);
    AssertEqual("下方大单", restored.Tags[0].Name);
    AssertTrue(restored.Tags[0].Active, "restored tag should be active");

    Directory.Delete(root, recursive: true);
}

static void SignalCsvParsesOrderPlan()
{
    var csv = string.Join(Environment.NewLine, new[]
    {
        "signal_id,symbol,timeframe,side,signal_time,order_time,entry_price,stop_price,target_price,expire_time,strategy_name,params,note",
        "sig-001,TEST,M1,Long,2026-01-01T09:30:00,2026-01-01T09:31:00,100.25,99.50,102.00,2026-01-01T10:00:00,pullback,\"rr=2,lookback=20\",\"watch quote\""
    });

    var signals = SignalOrderCsv.Read(csv);

    AssertEqual(1, signals.Count);
    AssertEqual("sig-001", signals[0].SignalId);
    AssertEqual("TEST", signals[0].Symbol);
    AssertEqual("M1", signals[0].TimeFrame);
    AssertEqual(TradeSide.Long, signals[0].Side);
    AssertEqual(new DateTime(2026, 1, 1, 9, 30, 0), signals[0].SignalTime);
    AssertEqual(new DateTime(2026, 1, 1, 9, 31, 0), signals[0].OrderTime);
    AssertEqual(100.25m, signals[0].EntryPrice);
    AssertEqual(99.50m, signals[0].StopPrice);
    AssertEqual(102.00m, signals[0].TargetPrice);
    AssertEqual(new DateTime(2026, 1, 1, 10, 0, 0), signals[0].ExpireTime);
    AssertEqual("pullback", signals[0].StrategyName);
    AssertEqual("rr=2,lookback=20", signals[0].Params);
    AssertEqual("watch quote", signals[0].Note);
}

static void SignalCsvParsesAtasSignalV1()
{
    var csv = string.Join(Environment.NewLine, new[]
    {
        "signal_id,schema_version,record_type,symbol,timeframe,strategy_name,candidate,time_policy,split,side,direction,signal_time_utc,order_time_utc,entry_price,stop_price,target_price,expire_time_utc,signal_valid_for_execution,status,expected_entry_time_utc,expected_exit_time_utc,expected_exit_reason,expected_exit_price,expected_pnl_ticks,expected_r_multiple,risk_ticks,target_r,zone_id,zone_time_utc,stop_zone_id,dominant_side,dominant_size,total_size,order_to_entry_min,same_bar_entry,params,note_timezone,note",
        "ec53012bad1f5325af825d5abe9eedd0,atas-signal-v1,historical_backtest,GC,M15,zone_flip_total_noadd_block,zone_flip_total,cutoff21_flat22,validation,Long,up,2025-06-01T22:45:00Z,2025-06-01T23:00:00Z,3332.1,3328.6,3340.85,,false,loss,2025-06-02T00:30:00Z,2025-06-02T01:30:00Z,natural,3328.6,-35.0,-1.0,35.0,2.5,336,2025-06-01T22:00:00Z,251,A,68.0,120.0,90,false,\"{\"\"lookback\"\":5,\"\"entry_model\"\":\"\"directional_touch\"\"}\",Asia/Shanghai,historical_draw_only; tz=Asia/Shanghai"
    });

    var signals = SignalOrderCsv.Read(csv);

    AssertEqual(1, signals.Count);
    var signal = signals[0];
    AssertEqual("atas-signal-v1", signal.SchemaVersion);
    AssertEqual("historical_backtest", signal.RecordType);
    AssertEqual("GC", signal.Symbol);
    AssertEqual("M15", signal.TimeFrame);
    AssertEqual("zone_flip_total_noadd_block", signal.StrategyName);
    AssertEqual("zone_flip_total", signal.Candidate);
    AssertEqual("cutoff21_flat22", signal.TimePolicy);
    AssertEqual("validation", signal.Split);
    AssertEqual(TradeSide.Long, signal.Side);
    AssertEqual("up", signal.Direction);
    AssertEqual(new DateTime(2025, 6, 1, 22, 45, 0, DateTimeKind.Utc), signal.SignalTimeUtc);
    AssertEqual(new DateTime(2025, 6, 2, 6, 45, 0), signal.SignalTime);
    AssertEqual(new DateTime(2025, 6, 2, 7, 0, 0), signal.OrderTime);
    AssertEqual(3332.1m, signal.EntryPrice);
    AssertEqual(3328.6m, signal.StopPrice);
    AssertEqual(3340.85m, signal.TargetPrice);
    AssertEqual(false, signal.SignalValidForExecution);
    AssertEqual("loss", signal.Status);
    AssertEqual(new DateTime(2025, 6, 2, 8, 30, 0), signal.ExpectedEntryTime);
    AssertEqual(new DateTime(2025, 6, 2, 9, 30, 0), signal.ExpectedExitTime);
    AssertEqual("natural", signal.ExpectedExitReason);
    AssertEqual(3328.6m, signal.ExpectedExitPrice);
    AssertEqual(-35.0m, signal.ExpectedPnlTicks);
    AssertEqual(-1.0m, signal.ExpectedRMultiple);
    AssertEqual(35.0m, signal.RiskTicks);
    AssertEqual(2.5m, signal.TargetR);
    AssertEqual("336", signal.ZoneId);
    AssertEqual("251", signal.StopZoneId);
    AssertEqual("A", signal.DominantSide);
    AssertEqual(68.0m, signal.DominantSize);
    AssertEqual(120.0m, signal.TotalSize);
    AssertEqual(90, signal.OrderToEntryMinutes);
    AssertEqual(false, signal.SameBarEntry);
    AssertEqual("{\"lookback\":5,\"entry_model\":\"directional_touch\"}", signal.Params);
    AssertEqual("Asia/Shanghai", signal.NoteTimeZone);
}

static void SignalCsvBuildsAtasSignalV1()
{
    var signal = new SignalOrder
    {
        SignalId = "roundtrip",
        SchemaVersion = "atas-signal-v1",
        RecordType = "historical_backtest",
        Symbol = "GC",
        TimeFrame = "M15",
        StrategyName = "zone_flip_total_noadd_block",
        Candidate = "zone_flip_total",
        TimePolicy = "cutoff21_flat22",
        Split = "validation",
        Side = TradeSide.Short,
        Direction = "down",
        SignalTimeUtc = new DateTime(2025, 6, 3, 1, 0, 0, DateTimeKind.Utc),
        OrderTimeUtc = new DateTime(2025, 6, 3, 1, 15, 0, DateTimeKind.Utc),
        EntryPrice = 3393.0m,
        StopPrice = 3396.5m,
        TargetPrice = 3384.25m,
        SignalValidForExecution = false,
        Status = "loss",
        ExpectedEntryTimeUtc = new DateTime(2025, 6, 3, 1, 15, 0, DateTimeKind.Utc),
        ExpectedExitTimeUtc = new DateTime(2025, 6, 3, 1, 30, 0, DateTimeKind.Utc),
        ExpectedExitReason = "natural",
        ExpectedExitPrice = 3396.5m,
        ExpectedPnlTicks = -35m,
        PnlMoney = -350m,
        ExpectedRMultiple = -1m,
        AtasStatus = "loss",
        AtasEntryTime = new DateTime(2025, 6, 3, 9, 15, 0),
        AtasExitTime = new DateTime(2025, 6, 3, 9, 30, 0),
        AtasExitReason = "stop",
        AtasExitPrice = 3396.5m,
        AtasPnlTicks = -35m,
        AtasRMultiple = -1m,
        AtasPnlMoney = -350m,
        ResultMatch = "match",
        MismatchReason = string.Empty,
        RiskTicks = 35m,
        TargetR = 2.5m,
        ZoneId = "351",
        StopZoneId = "49",
        DominantSide = "B",
        DominantSize = 202m,
        TotalSize = 259m,
        OrderToEntryMinutes = 0,
        SameBarEntry = true,
        Params = "{\"lookback\":5,\"entry_model\":\"directional_touch\"}",
        NoteTimeZone = "Asia/Shanghai",
        Note = "historical_draw_only; tz=Asia/Shanghai"
    };

    var csv = SignalOrderCsv.Build(new[] { signal });
    var restored = SignalOrderCsv.Read(csv);

    AssertEqual(1, restored.Count);
    AssertEqual(signal.SignalId, restored[0].SignalId);
    AssertEqual(signal.Side, restored[0].Side);
    AssertEqual(signal.SignalTimeUtc, restored[0].SignalTimeUtc);
    AssertEqual(new DateTime(2025, 6, 3, 9, 0, 0), restored[0].SignalTime);
    AssertEqual(signal.Params, restored[0].Params);
    AssertEqual(-350m, restored[0].PnlMoney);
    AssertEqual("loss", restored[0].AtasStatus);
    AssertEqual(new DateTime(2025, 6, 3, 9, 15, 0), restored[0].AtasEntryTime);
    AssertEqual(new DateTime(2025, 6, 3, 9, 30, 0), restored[0].AtasExitTime);
    AssertEqual("stop", restored[0].AtasExitReason);
    AssertEqual(3396.5m, restored[0].AtasExitPrice);
    AssertEqual(-35m, restored[0].AtasPnlTicks);
    AssertEqual(-1m, restored[0].AtasRMultiple);
    AssertEqual(-350m, restored[0].AtasPnlMoney);
    AssertEqual("match", restored[0].ResultMatch);
    AssertEqual(signal.SameBarEntry, restored[0].SameBarEntry);
}

static void SignalCsvRejectsDuplicateIds()
{
    var csv = string.Join(Environment.NewLine, new[]
    {
        "signal_id,symbol,timeframe,side,signal_time,order_time,entry_price,stop_price,target_price",
        "dup,TEST,M1,Long,2026-01-01T09:30:00,2026-01-01T09:31:00,100,99,102",
        "dup,TEST,M1,Short,2026-01-01T09:32:00,2026-01-01T09:33:00,100,101,98"
    });

    AssertThrows(() => SignalOrderCsv.Read(csv), "duplicate signal_id");
}

static void SmartImportPlanUsesBufferedTradeDates()
{
    var first = NewTrade(EntryMode.Market, TradeSide.Long, new DateTime(2026, 7, 10, 9, 30, 0));
    first.EntryTime = new DateTime(2026, 7, 10, 9, 31, 0);
    first.ExitTime = new DateTime(2026, 7, 10, 10, 15, 0);

    var second = NewTrade(EntryMode.Market, TradeSide.Short, new DateTime(2026, 7, 12, 13, 0, 0));
    second.EntryTime = new DateTime(2026, 7, 12, 13, 1, 0);
    second.ExitTime = new DateTime(2026, 7, 12, 14, 45, 0);

    var success = ReplayTradeSmartImportPlan.TryCreate(
        new[] { first, second },
        daysBefore: 7,
        daysAfter: 2,
        out var plan,
        out var error);

    AssertTrue(success, error);
    AssertTrue(plan is not null, "missing smart import plan");
    AssertEqual("TEST", plan!.Instrument);
    AssertEqual("M1", plan.TimeFrame);
    AssertEqual(new DateTime(2026, 7, 10, 9, 30, 0), plan.RequiredStartTime);
    AssertEqual(new DateTime(2026, 7, 12, 14, 45, 0), plan.RequiredEndTime);
    AssertEqual(new DateTime(2026, 7, 3), plan.LoadStartDate);
    AssertEqual(new DateTime(2026, 7, 14), plan.LoadEndDate);
}

static void SmartImportPlanRejectsMixedTimeframes()
{
    var first = NewTrade(EntryMode.Market, TradeSide.Long, new DateTime(2026, 7, 10, 9, 30, 0));
    var second = NewTrade(EntryMode.Market, TradeSide.Short, new DateTime(2026, 7, 10, 10, 0, 0));
    second.TimeFrame = "M5";

    var success = ReplayTradeSmartImportPlan.TryCreate(
        new[] { first, second },
        daysBefore: 7,
        daysAfter: 2,
        out var plan,
        out var error);

    AssertTrue(!success, "mixed timeframe CSV should be rejected");
    AssertEqual<ReplayTradeSmartImportPlan?>(null, plan);
    AssertTrue(error.Contains("one timeframe", StringComparison.Ordinal), error);
}

static void SmartImportPendingStoreSavesLoadsAndDeletes()
{
    var root = Path.Combine(Path.GetTempPath(), "AtasReplayTraderTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(root, "smart-import-pending.json");
    var store = new ReplayTradeSmartImportStore(path);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Long, new DateTime(2026, 7, 10, 9, 30, 0));
    trade.Id = "smart-store-trade";
    var request = new ReplayTradeSmartImportRequest
    {
        Id = "smart-store-request",
        Path = @"C:\imports\trades.csv",
        Trades = new List<ReplayTrade> { trade },
        Plan = new ReplayTradeSmartImportPlan
        {
            Instrument = "TEST",
            TimeFrame = "M1",
            RequiredStartTime = new DateTime(2026, 7, 10, 9, 30, 0),
            RequiredEndTime = new DateTime(2026, 7, 10, 10, 0, 0),
            LoadStartDate = new DateTime(2026, 7, 3),
            LoadEndDate = new DateTime(2026, 7, 12)
        },
        CreatedAtUtc = new DateTime(2026, 7, 10, 1, 0, 0, DateTimeKind.Utc)
    };

    store.Save(request);
    var restored = store.Load();

    AssertTrue(restored is not null, "missing pending smart import request");
    AssertEqual(request.Id, restored!.Id);
    AssertEqual(request.Path, restored.Path);
    AssertEqual(request.CreatedAtUtc, restored.CreatedAtUtc);
    AssertEqual(1, restored.Trades.Count);
    AssertEqual(trade.Id, restored.Trades[0].Id);
    AssertEqual(request.Plan.Instrument, restored.Plan.Instrument);
    AssertEqual(request.Plan.TimeFrame, restored.Plan.TimeFrame);
    AssertEqual(request.Plan.LoadStartDate, restored.Plan.LoadStartDate);
    AssertEqual(request.Plan.LoadEndDate, restored.Plan.LoadEndDate);

    store.Delete();
    AssertEqual<ReplayTradeSmartImportRequest?>(null, store.Load());
    Directory.Delete(root, recursive: true);
}

static void StoreSavesAndLoadsJson()
{
    var root = Path.Combine(Path.GetTempPath(), "AtasReplayTraderTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(root, "trades.json");
    var store = new ReplayTradeStore(path);
    var trade = NewTrade(EntryMode.Limit, TradeSide.Short, new DateTime(2026, 1, 2, 10, 0, 0));
    trade.Id = "store-test";
    trade.Bias = MarketBias.LongBias;
    trade.TagIds = new List<string> { "tag-1", "tag-2" };
    trade.Tags = new List<string> { "突破", "回踩" };
    var signal = new SignalOrder
    {
        SignalId = "signal-store",
        Symbol = "TEST",
        TimeFrame = "M1",
        Side = TradeSide.Long,
        SignalTime = new DateTime(2026, 1, 2, 9, 30, 0),
        OrderTime = new DateTime(2026, 1, 2, 9, 31, 0),
        EntryPrice = 100m,
        StopPrice = 98m,
        TargetPrice = 104m
    };

    store.Save(new StoreState { Trades = { trade }, Signals = { signal } });
    var restored = store.Load();

    AssertEqual(1, restored.Trades.Count);
    AssertEqual("store-test", restored.Trades[0].Id);
    AssertEqual(TradeSide.Short, restored.Trades[0].Side);
    AssertEqual(MarketBias.LongBias, restored.Trades[0].Bias);
    AssertSequenceEqual(trade.TagIds, restored.Trades[0].TagIds);
    AssertSequenceEqual(trade.Tags, restored.Trades[0].Tags);
    AssertEqual(1, restored.Signals.Count);
    AssertEqual("signal-store", restored.Signals[0].SignalId);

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

static void AssertThrows(Action action, string expectedMessagePart)
{
    try
    {
        action();
    }
    catch (Exception ex)
    {
        if (ex.Message.Contains(expectedMessagePart, StringComparison.OrdinalIgnoreCase))
            return;

        throw new InvalidOperationException($"expected exception containing {expectedMessagePart}, actual {ex.Message}");
    }

    throw new InvalidOperationException($"expected exception containing {expectedMessagePart}");
}
