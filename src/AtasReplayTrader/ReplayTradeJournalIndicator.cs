using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Collections;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Input;
using ATAS.Indicators;
using OFT.Rendering.Context;
using OFT.Rendering.Control;
using OFT.Rendering.Tools;
using WinForms = System.Windows.Forms;

namespace AtasReplayTrader;

[DisplayName("AtasReplayTrader")]
public class ReplayTradeJournalIndicator : Indicator
{
    public enum MouseShortcutAction
    {
        None,
        PriceAction,
        ToggleSide
    }

    private sealed class PendingLimit
    {
        public int SignalBar { get; init; }
        public DateTime SignalTime { get; init; }
        public decimal EntryPrice { get; init; }
    }

    private sealed class PendingManualTarget
    {
        public int SignalBar { get; init; }
        public DateTime SignalTime { get; init; }
        public EntryMode Mode { get; init; }
        public TradeSide Side { get; init; }
        public decimal EntryPrice { get; init; }
        public decimal StopPrice { get; init; }
        public decimal RiskPoints { get; init; }
    }

    private sealed class PendingSmartImport
    {
        public ReplayTradeSmartImportRequest Request { get; init; } = new();
        public int MinimumCalculationGeneration { get; set; }
        public DateTime AllowCurrentContextAfterUtc { get; set; }
        public bool AutomationCompleted { get; set; }

        public string Id => Request.Id;
        public string Path => Request.Path;
        public List<ReplayTrade> Trades => Request.Trades;
        public ReplayTradeSmartImportPlan Plan => Request.Plan;
    }

    private sealed class TagSelectionItem
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public bool Active { get; init; }

        public override string ToString() => Active ? Name : $"{Name} (disabled)";
    }

    private readonly record struct SignalResultComparison(string ResultMatch, string MismatchReason);

    private static readonly object StoreSync = new();
    private const string UiFontFamily = "Microsoft YaHei UI";

    private readonly List<(string Id, Rectangle HitBox)> _tradeHitBoxes = new();
    private readonly List<(string Key, Rectangle HitBox)> _toolbarHitBoxes = new();
    private readonly List<ReplayTrade> _referenceTrades = new();
    private readonly Dictionary<string, int> _barByTime = new(StringComparer.Ordinal);
    private readonly List<(DateTime Time, int Bar)> _barsByTime = new();
    private string? _selectedTradeId;
    private PendingLimit? _pendingLimit;
    private PendingManualTarget? _pendingManualTarget;
    private PendingSmartImport? _pendingSmartImport;
    private string? _pendingExitBarTradeId;
    private int _lastCalculatedBar = -1;
    private int _calculationGeneration;
    private bool _pendingSmartImportRestoreAttempted;
    private bool _showStatisticsPanel;
    private bool _showReferenceStatisticsPanel;
    private bool _showCurrentTrades = true;
    private bool _showReferenceTrades = true;
    private string _referenceCsvPath = string.Empty;
    private DateTime? _lastSignalCsvWriteTimeUtc;
    private string _lastSignalCsvPathLoaded = string.Empty;
    private string _lastMessage = "XButton1 price, XButton2 side, Alt+Q/W/E/R";

    [DisplayName("Side")]
    public TradeSide Side { get; set; } = TradeSide.Long;

    [DisplayName("Entry mode")]
    public EntryMode Mode { get; set; } = EntryMode.Market;

    [DisplayName("Target mode")]
    public TargetMode TargetPriceMode { get; set; } = TargetMode.FixedRewardRisk;

    [DisplayName("Market bias")]
    public MarketBias CurrentBias { get; set; } = MarketBias.NeutralBias;

    [DisplayName("Auto side from entry stop")]
    public bool AutoSideFromEntryStop { get; set; } = true;

    [DisplayName("Aggressive entry-bar TP")]
    public bool AggressiveEntryBarTakeProfit { get; set; }

    [DisplayName("XButton1 action")]
    public MouseShortcutAction XButton1Action { get; set; } = MouseShortcutAction.PriceAction;

    [DisplayName("XButton2 action")]
    public MouseShortcutAction XButton2Action { get; set; } = MouseShortcutAction.ToggleSide;

    [DisplayName("Reward risk ratio")]
    [Range(0.1, 20)]
    public decimal RewardRiskRatio { get; set; } = 1.2m;

    [DisplayName("Batch RR")]
    [Range(0.1, 20)]
    public decimal BatchRewardRiskRatio { get; set; } = 1.5m;

    [DisplayName("Lots")]
    [Range(1, 1000)]
    public int Lots { get; set; } = 1;

    [DisplayName("Point value")]
    [Range(0.01, 1_000_000)]
    public decimal PointValue { get; set; } = 100m;

    [DisplayName("Market offset ticks")]
    [Range(0, 100)]
    public int MarketOffsetTicks { get; set; } = 1;

    [DisplayName("Time zone label")]
    public string TimeZoneLabel { get; set; } = "UTC+8";

    [DisplayName("Export directory (or toolbar Browse)")]
    public string ExportDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    [DisplayName("Export tag filter")]
    public string ExportTagFilter { get; set; } = string.Empty;

    [DisplayName("ATAS export symbol")]
    public string AtasExportSymbol { get; set; } = string.Empty;

    [DisplayName("Signal CSV path")]
    public string SignalCsvPath { get; set; } = string.Empty;

    [DisplayName("Auto load signal CSV")]
    public bool AutoLoadSignalCsv { get; set; }

    [DisplayName("Panel opacity")]
    [Range(0, 255)]
    public int PanelOpacity { get; set; } = 215;

    [DisplayName("Show labels")]
    public bool ShowLabels { get; set; } = true;

    [DisplayName("Long color")]
    public Color LongColor { get; set; } = Color.FromArgb(255, 32, 145, 88);

    [DisplayName("Short color")]
    public Color ShortColor { get; set; } = Color.FromArgb(255, 206, 65, 75);

    [DisplayName("Selected color")]
    public Color SelectedColor { get; set; } = Color.FromArgb(255, 255, 255, 255);

    [DisplayName("Reference profit color")]
    public Color ReferenceProfitColor { get; set; } = Color.FromArgb(255, 0, 166, 214);

    [DisplayName("Reference risk color")]
    public Color ReferenceRiskColor { get; set; } = Color.FromArgb(255, 245, 158, 11);

    [DisplayName("Reference entry color")]
    public Color ReferenceEntryColor { get; set; } = Color.FromArgb(255, 55, 65, 81);

    public ReplayTradeJournalIndicator()
        : base(true)
    {
        EnableCustomDrawing = true;
        DrawAbovePrice = true;
        SubscribeToDrawingEvents(DrawingLayouts.Final | DrawingLayouts.LatestBar);
    }

    protected override void OnCalculate(int bar, decimal value)
    {
        TryRestorePendingSmartImport();
        _lastCalculatedBar = Math.Max(_lastCalculatedBar, bar);

        var candle = GetCandle(bar);
        if (candle is null)
            return;

        _barByTime[BuildBarLookupKey(candle.Time)] = bar;
        var existingIndex = _barsByTime.FindIndex(x => x.Bar == bar);
        if (existingIndex >= 0)
            _barsByTime[existingIndex] = (candle.Time, bar);
        else
            _barsByTime.Add((candle.Time, bar));

        if (bar == CurrentBar - 1)
        {
            UpdateUnfinishedTrades();
            TryCompletePendingSmartImport();
            TryAutoLoadSignalCsv();
        }
    }

    protected override void OnRecalculate()
    {
        _calculationGeneration++;
        _lastCalculatedBar = -1;
        _barByTime.Clear();
        _barsByTime.Clear();
        _selectedTradeId = null;
        _pendingLimit = null;
        _pendingManualTarget = null;
        _pendingExitBarTradeId = null;
    }

    public override bool ProcessKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (Keyboard.Modifiers == ModifierKeys.Alt)
        {
            if (key == Key.A)
            {
                Side = TradeSide.Long;
                _lastMessage = "Side: Long";
                e.Handled = true;
                return true;
            }

            if (key == Key.S)
            {
                Side = TradeSide.Short;
                _lastMessage = "Side: Short";
                e.Handled = true;
                return true;
            }

            if (key == Key.Q)
            {
                SetEntryMode(EntryMode.Market);
                e.Handled = true;
                return true;
            }

            if (key == Key.W)
            {
                SetEntryMode(EntryMode.Limit);
                e.Handled = true;
                return true;
            }

            if (key == Key.E)
            {
                SetEntryMode(EntryMode.Midpoint);
                e.Handled = true;
                return true;
            }

            if (key == Key.T)
            {
                ToggleTargetMode();
                e.Handled = true;
                return true;
            }

            if (key == Key.R)
            {
                BeginExitBarSelection();
                e.Handled = true;
                return true;
            }

        }

        if (key == Key.Delete)
        {
            if (DeleteSelectedTrade())
            {
                e.Handled = true;
                return true;
            }

            return base.ProcessKeyDown(e);
        }

        if (key == Key.Escape)
        {
            _pendingLimit = null;
            _pendingManualTarget = null;
            _pendingExitBarTradeId = null;
            CancelPendingSmartImport();
            _selectedTradeId = null;
            _lastMessage = "Cancelled";
            e.Handled = true;
            return true;
        }

        return base.ProcessKeyDown(e);
    }

    public override bool ProcessMouseClick(RenderControlMouseEventArgs e)
    {
        var button = _toolbarHitBoxes.FirstOrDefault(x => x.HitBox.Contains(e.X, e.Y)).Key;
        if (!string.IsNullOrEmpty(button))
        {
            HandleToolbarButton(button);
            e.Handled = true;
            return true;
        }

        if (_pendingExitBarTradeId is not null)
        {
            if (IsMouseButton(e, RenderControlMouseButtons.Left))
                HandleExitBarClick(e.X);
            else
                _lastMessage = "Click exit bar with left mouse or Esc";

            e.Handled = true;
            return true;
        }

        if (TryGetMouseShortcutAction(e, out var mouseAction))
        {
            HandleMouseShortcut(mouseAction, e.Y);
            e.Handled = true;
            return true;
        }

        var hitId = ResolveTradeHit(e.X, e.Y);
        if (!string.IsNullOrEmpty(hitId))
        {
            _selectedTradeId = _selectedTradeId == hitId ? null : hitId;
            e.Handled = true;
            return true;
        }

        _selectedTradeId = null;
        return base.ProcessMouseClick(e);
    }

    private string? ResolveTradeHit(int x, int y)
    {
        var hits = _tradeHitBoxes
            .Where(candidate => candidate.HitBox.Contains(x, y))
            .Select(candidate => (candidate.Id, candidate.HitBox, Area: HitBoxArea(candidate.HitBox)))
            .OrderBy(candidate => candidate.Area)
            .ToList();

        if (hits.Count == 0)
            return null;

        if (hits.Count == 1)
            return hits[0].Id;

        var minArea = hits[0].Area;
        var smallestHits = hits
            .Where(candidate => candidate.Area == minArea)
            .ToList();

        if (smallestHits.Count == 1)
            return smallestHits[0].Id;

        var selectedIndex = smallestHits.FindIndex(candidate => candidate.Id == _selectedTradeId);
        if (selectedIndex < 0)
            return smallestHits[0].Id;

        return smallestHits[(selectedIndex + 1) % smallestHits.Count].Id;
    }

    protected override void OnRender(RenderContext context, DrawingLayouts layout)
    {
        var container = ChartInfo?.PriceChartContainer;
        if (container is null)
            return;

        var area = container.Region;
        _tradeHitBoxes.Clear();
        _toolbarHitBoxes.Clear();
        TryCompletePendingSmartImport();

        var chartHigh = Math.Max(container.High, container.Low);
        var chartLow = Math.Min(container.High, container.Low);
        var trades = LoadTradesForInstrument();
        var signals = LoadSignalsForInstrument();

        if (_showReferenceTrades)
        {
            foreach (var trade in _referenceTrades)
                DrawReferenceTrade(context, area, chartHigh, chartLow, trade);
        }

        if (_showCurrentTrades)
        {
            foreach (var trade in trades)
                DrawTrade(context, area, chartHigh, chartLow, trade);
        }

        foreach (var signal in signals)
            DrawTrade(context, area, chartHigh, chartLow, BuildSignalPreviewTrade(signal));

        DrawPendingLimit(context, area, chartHigh, chartLow);
        DrawPendingManualTarget(context, area, chartHigh, chartLow);
        DrawToolbar(context, area, trades, signals.Count);
        DrawStatisticsPanel(context, area, trades);
        DrawReferenceStatisticsPanel(context, area);
    }

    private void HandleToolbarButton(string key)
    {
        switch (key)
        {
            case "side-long":
                Side = TradeSide.Long;
                _lastMessage = "Side: Long";
                break;
            case "side-short":
                Side = TradeSide.Short;
                _lastMessage = "Side: Short";
                break;
            case "mode-market":
                SetEntryMode(EntryMode.Market);
                break;
            case "mode-limit":
                SetEntryMode(EntryMode.Limit);
                break;
            case "mode-midpoint":
                SetEntryMode(EntryMode.Midpoint);
                break;
            case "target-fixed-rr":
                SetTargetMode(TargetMode.FixedRewardRisk);
                break;
            case "target-manual":
                SetTargetMode(TargetMode.ManualTarget);
                break;
            case "bias-neutral":
                SetMarketBias(MarketBias.NeutralBias);
                break;
            case "bias-long":
                SetMarketBias(MarketBias.LongBias);
                break;
            case "bias-short":
                SetMarketBias(MarketBias.ShortBias);
                break;
            case "rr-down":
                RewardRiskRatio = Math.Max(0.1m, RewardRiskRatio - 0.1m);
                _lastMessage = $"RR: {RewardRiskRatio:0.##}";
                break;
            case "rr-up":
                RewardRiskRatio = Math.Min(20m, RewardRiskRatio + 0.1m);
                _lastMessage = $"RR: {RewardRiskRatio:0.##}";
                break;
            case "batch-rr-down":
                BatchRewardRiskRatio = Math.Max(0.1m, BatchRewardRiskRatio - 0.1m);
                _lastMessage = $"Batch RR: {BatchRewardRiskRatio:0.##}";
                break;
            case "batch-rr-up":
                BatchRewardRiskRatio = Math.Min(20m, BatchRewardRiskRatio + 0.1m);
                _lastMessage = $"Batch RR: {BatchRewardRiskRatio:0.##}";
                break;
            case "apply-rr":
                ApplyBatchRewardRiskRatio();
                break;
            case "stats":
                _showStatisticsPanel = !_showStatisticsPanel;
                _lastMessage = _showStatisticsPanel ? "Stats panel shown" : "Stats panel hidden";
                break;
            case "ref-stats":
                _showReferenceStatisticsPanel = !_showReferenceStatisticsPanel;
                _lastMessage = _showReferenceStatisticsPanel ? "Ref stats panel shown" : "Ref stats panel hidden";
                break;
            case "lots-down":
                Lots = Math.Max(1, Lots - 1);
                _lastMessage = $"Lots: {Lots}";
                break;
            case "lots-up":
                Lots = Math.Min(1000, Lots + 1);
                _lastMessage = $"Lots: {Lots}";
                break;
            case "export":
                ExportCsv();
                break;
            case "export-atas":
                ExportAtasExcel();
                break;
            case "import":
                ImportCsv();
                break;
            case "smart-import":
                SmartImportCsv();
                break;
            case "ref-import":
                ImportReferenceCsv();
                break;
            case "ref-toggle":
                ToggleReferenceTrades();
                break;
            case "trades-toggle":
                ToggleCurrentTrades();
                break;
            case "ref-clear":
                ClearReferenceTrades();
                break;
            case "import-signal":
                ImportSignalCsv();
                break;
            case "export-signal-csv":
                ExportSignalCsv();
                break;
            case "export-signal-atas":
                ExportSignalAtasExcel();
                break;
            case "note":
                EditSelectedTradeNotes();
                break;
            case "manage-tags":
                ManageTradeTags();
                break;
            case "tag-stats":
                ShowTagStatistics();
                break;
            case "exit-bar":
                BeginExitBarSelection();
                break;
            case "probe-api":
                ProbeF12Api();
                break;
            case "browse-export":
                BrowseExportDirectory();
                break;
            case "clear":
                ClearInstrumentTrades();
                break;
        }
    }

    private void ToggleSide()
    {
        Side = Side == TradeSide.Long
            ? TradeSide.Short
            : TradeSide.Long;

        _lastMessage = $"Side: {Side}";
    }

    private void SetEntryMode(EntryMode mode)
    {
        Mode = mode;
        _pendingLimit = null;
        _pendingManualTarget = null;
        _pendingExitBarTradeId = null;
        _lastMessage = $"Mode: {Mode}";
    }

    private void ToggleTargetMode()
    {
        SetTargetMode(TargetPriceMode == TargetMode.FixedRewardRisk
            ? TargetMode.ManualTarget
            : TargetMode.FixedRewardRisk);
    }

    private void SetTargetMode(TargetMode mode)
    {
        TargetPriceMode = mode;
        _pendingLimit = null;
        _pendingManualTarget = null;
        _pendingExitBarTradeId = null;
        _lastMessage = $"Target: {TargetModeLabel(TargetPriceMode)}";
    }

    private void SetMarketBias(MarketBias bias)
    {
        CurrentBias = bias;
        _lastMessage = $"Bias: {MarketBiasLabel(CurrentBias)}";
    }

    private void HandleMouseShortcut(MouseShortcutAction action, int y)
    {
        switch (action)
        {
            case MouseShortcutAction.PriceAction:
                HandleReplayPointClick(y);
                break;
            case MouseShortcutAction.ToggleSide:
                ToggleSide();
                break;
        }
    }

    private void HandleReplayPointClick(int y)
    {
        var container = ChartInfo?.PriceChartContainer;
        if (container is null)
            return;

        var bar = GetSignalBar();
        if (bar < 0)
        {
            _lastMessage = "No visible bar";
            return;
        }

        var candle = GetCandle(bar);
        if (candle is null)
        {
            _lastMessage = "No candle data";
            return;
        }

        var price = RoundToTick(YToPrice(y, container.High, container.Low, container.Region));

        if (_pendingManualTarget is not null)
        {
            if (CreateManualTargetTrade(_pendingManualTarget, price))
                _pendingManualTarget = null;

            return;
        }

        if (Mode == EntryMode.Market)
        {
            CreateMarketTrade(candle, bar, price);
            return;
        }

        if (Mode == EntryMode.Midpoint)
        {
            CreateMidpointTrade(candle, bar, price);
            return;
        }

        if (_pendingLimit is null)
        {
            _pendingLimit = new PendingLimit
            {
                SignalBar = bar,
                SignalTime = candle.Time,
                EntryPrice = price
            };
            _lastMessage = $"Limit entry {FormatPrice(price)}. Click stop.";
            return;
        }

        CreateLimitTrade(_pendingLimit, price);
        _pendingLimit = null;
    }

    private void CreateMarketTrade(IndicatorCandle candle, int signalBar, decimal stopPrice)
    {
        var tick = InstrumentTickSize();
        var offset = MarketOffsetTicks * tick;
        var entryPrice = Side == TradeSide.Long
            ? candle.Close + offset
            : candle.Close - offset;

        CreateTrade(signalBar, candle.Time, EntryMode.Market, RoundToTick(entryPrice), stopPrice, signalBar + 1);
    }

    private void CreateLimitTrade(PendingLimit pending, decimal stopPrice)
    {
        CreateTrade(pending.SignalBar, pending.SignalTime, EntryMode.Limit, pending.EntryPrice, stopPrice, pending.SignalBar + 1);
    }

    private void CreateMidpointTrade(IndicatorCandle candle, int signalBar, decimal stopPrice)
    {
        var midpoint = RoundToTick((candle.High + candle.Low) / 2m);
        CreateTrade(signalBar, candle.Time, EntryMode.Midpoint, midpoint, stopPrice, signalBar + 1);
    }

    private void CreateTrade(
        int signalBar,
        DateTime signalTime,
        EntryMode mode,
        decimal entryPrice,
        decimal stopPrice,
        int scanStartBar)
    {
        var side = ResolveTradeSide(mode, entryPrice, stopPrice);
        if (!TryBuildPrices(side, entryPrice, stopPrice, out var targetPrice, out var riskPoints))
            return;

        if (TargetPriceMode == TargetMode.ManualTarget)
        {
            _pendingManualTarget = new PendingManualTarget
            {
                SignalBar = signalBar,
                SignalTime = signalTime,
                Mode = mode,
                Side = side,
                EntryPrice = entryPrice,
                StopPrice = stopPrice,
                RiskPoints = riskPoints
            };
            _lastMessage = $"{side} {mode} entry {FormatPrice(entryPrice)} stop {FormatPrice(stopPrice)}. Click target.";
            return;
        }

        CreateTradeWithTarget(signalBar, signalTime, mode, side, entryPrice, stopPrice, targetPrice, riskPoints, RewardRiskRatio, TargetMode.FixedRewardRisk, scanStartBar);
    }

    private bool CreateManualTargetTrade(PendingManualTarget pending, decimal targetPrice)
    {
        targetPrice = RoundToTick(targetPrice);
        if (!TryBuildManualTarget(pending.Side, pending.EntryPrice, pending.StopPrice, targetPrice, out var rewardRiskRatio))
            return false;

        CreateTradeWithTarget(
            pending.SignalBar,
            pending.SignalTime,
            pending.Mode,
            pending.Side,
            pending.EntryPrice,
            pending.StopPrice,
            targetPrice,
            pending.RiskPoints,
            rewardRiskRatio,
            TargetMode.ManualTarget,
            pending.SignalBar + 1);

        return true;
    }

    private void CreateTradeWithTarget(
        int signalBar,
        DateTime signalTime,
        EntryMode mode,
        TradeSide side,
        decimal entryPrice,
        decimal stopPrice,
        decimal targetPrice,
        decimal riskPoints,
        decimal rewardRiskRatio,
        TargetMode targetMode,
        int scanStartBar)
    {
        Side = side;
        var trade = new ReplayTrade
        {
            Id = Guid.NewGuid().ToString("N"),
            Instrument = InstrumentKey(),
            TimeFrame = CurrentTimeFrame(),
            Side = side,
            Mode = mode,
            Result = TradeResult.Open,
            SignalTime = signalTime,
            SignalBar = signalBar,
            EntryPrice = entryPrice,
            StopPrice = stopPrice,
            TargetPrice = targetPrice,
            Lots = Lots,
            PointValue = PointValue,
            RiskPoints = riskPoints,
            RewardRiskRatio = rewardRiskRatio,
            TargetMode = targetMode,
            TimeZone = string.IsNullOrWhiteSpace(TimeZoneLabel) ? "UTC+8" : TimeZoneLabel.Trim(),
            CreatedAt = DateTime.Now,
            Bias = CurrentBias
        };

        EvaluateTrade(trade, scanStartBar);
        SaveTrade(trade);
        _selectedTradeId = trade.Id;
        _lastMessage = $"{trade.Side} {trade.Mode} {trade.Result} {trade.RMultiple:0.##}R";
    }

    private TradeSide ResolveTradeSide(EntryMode mode, decimal entryPrice, decimal stopPrice)
    {
        return TradePricing.ResolveTradeSide(AutoSideFromEntryStop, Side, mode, entryPrice, stopPrice);
    }

    private bool TryBuildPrices(TradeSide side, decimal entryPrice, decimal stopPrice, out decimal targetPrice, out decimal riskPoints)
    {
        var result = TradePricing.BuildFixedRewardRisk(side, entryPrice, stopPrice, RewardRiskRatio, RoundToTick);
        targetPrice = result.TargetPrice;
        riskPoints = result.RiskPoints;
        if (result.Success)
            return true;

        _lastMessage = result.Error;
        return false;
    }

    private bool TryBuildManualTarget(TradeSide side, decimal entryPrice, decimal stopPrice, decimal targetPrice, out decimal rewardRiskRatio)
    {
        var result = TradePricing.BuildManualTarget(side, entryPrice, stopPrice, targetPrice);
        rewardRiskRatio = result.RewardRiskRatio;
        if (result.Success)
            return true;

        _lastMessage = result.Error;
        return false;
    }

    private void EvaluateTrade(ReplayTrade trade, int scanStartBar, DateTime? orderExpireTime = null)
    {
        var signalBar = ResolveBar(trade.SignalTime);
        trade.SignalBar = signalBar;
        var signalCandle = GetCandle(signalBar);
        var direction = Direction(trade.Side);
        var entryBar = trade.Mode == EntryMode.Market ? signalBar : -1;
        var maxFavorable = 0m;
        var maxAdverse = 0m;

        trade.Result = TradeResult.Open;
        trade.ExitTime = null;
        trade.ExitPrice = null;
        trade.RMultiple = 0;
        trade.PnlMoney = 0;
        trade.MaxFavorablePoints = 0;
        trade.MaxAdversePoints = 0;
        trade.MaxFavorableMoney = 0;
        trade.MaxAdverseMoney = 0;

        if (trade.Mode == EntryMode.Market)
        {
            trade.EntryTime = trade.SignalTime;
        }
        else
        {
            for (var bar = Math.Max(0, scanStartBar); bar <= _lastCalculatedBar; bar++)
            {
                var candle = GetCandle(bar);
                if (candle is null)
                    continue;

                if (orderExpireTime.HasValue && candle.Time > orderExpireTime.Value)
                    break;

                if (!IsEntryHit(trade, candle, signalCandle))
                    continue;

                entryBar = bar;
                trade.EntryTime = candle.Time;
                break;
            }

            if (entryBar < 0)
            {
                trade.Result = TradeResult.NoFill;
                trade.ExitTime = orderExpireTime;
                trade.RMultiple = 0;
                trade.PnlMoney = 0;
                return;
            }
        }

        var exitScanStartBar = trade.Mode == EntryMode.Market
            ? scanStartBar
            : entryBar + 1;

        if (trade.Mode is EntryMode.Limit or EntryMode.Midpoint)
        {
            var entryCandle = GetCandle(entryBar);
            if (entryCandle is not null && IsStopHit(trade, entryCandle))
            {
                RecordLoss(trade, entryCandle);
                maxAdverse = -trade.RiskPoints;
            }
            else if (AggressiveEntryBarTakeProfit &&
                     entryCandle is not null &&
                     TryInferEntryBarTakeProfit(trade, entryCandle))
            {
                trade.Result = TradeResult.Win;
                trade.ExitPrice = trade.TargetPrice;
                trade.RMultiple = trade.RewardRiskRatio;
                trade.ExitTime = entryCandle.Time;
                maxFavorable = trade.RewardRiskRatio * trade.RiskPoints;
            }
        }

        for (var bar = Math.Max(0, exitScanStartBar); bar <= _lastCalculatedBar; bar++)
        {
            if (trade.ExitPrice.HasValue)
                break;

            var candle = GetCandle(bar);
            if (candle is null)
                continue;

            var favorable = trade.Side == TradeSide.Long
                ? candle.High - trade.EntryPrice
                : trade.EntryPrice - candle.Low;
            var adverse = trade.Side == TradeSide.Long
                ? candle.Low - trade.EntryPrice
                : trade.EntryPrice - candle.High;

            maxFavorable = Math.Max(maxFavorable, favorable);
            maxAdverse = Math.Min(maxAdverse, adverse);

            var stopHit = IsStopHit(trade, candle);
            var targetHit = trade.Side == TradeSide.Long
                ? candle.High >= trade.TargetPrice
                : candle.Low <= trade.TargetPrice;

            if (!stopHit && !targetHit)
                continue;

            if (stopHit)
            {
                RecordLoss(trade, candle);
            }
            else
            {
                trade.Result = TradeResult.Win;
                trade.ExitPrice = trade.TargetPrice;
                trade.RMultiple = trade.RewardRiskRatio;
                trade.ExitTime = candle.Time;
            }

            break;
        }

        if (trade.ExitPrice is null)
        {
            trade.Result = TradeResult.Open;
            trade.RMultiple = 0;
        }

        trade.MaxFavorablePoints = RoundDisplay(maxFavorable);
        trade.MaxAdversePoints = RoundDisplay(maxAdverse);
        trade.MaxFavorableMoney = RoundDisplay(maxFavorable * trade.PointValue * trade.Lots);
        trade.MaxAdverseMoney = RoundDisplay(maxAdverse * trade.PointValue * trade.Lots);
        trade.PnlMoney = trade.ExitPrice.HasValue
            ? RoundDisplay((trade.ExitPrice.Value - trade.EntryPrice) * direction * trade.PointValue * trade.Lots)
            : 0;
    }

    private static bool IsStopHit(ReplayTrade trade, IndicatorCandle candle)
    {
        return trade.Side == TradeSide.Long
            ? candle.Low <= trade.StopPrice
            : candle.High >= trade.StopPrice;
    }

    private static bool IsEntryHit(ReplayTrade trade, IndicatorCandle candle, IndicatorCandle? signalCandle)
    {
        var referencePrice = signalCandle?.Close ?? trade.EntryPrice;

        if (trade.Side == TradeSide.Long)
        {
            var isBreakoutEntry = trade.EntryPrice > referencePrice;
            return isBreakoutEntry
                ? candle.High >= trade.EntryPrice
                : candle.Low <= trade.EntryPrice;
        }

        var isShortBreakoutEntry = trade.EntryPrice < referencePrice;
        return isShortBreakoutEntry
            ? candle.Low <= trade.EntryPrice
            : candle.High >= trade.EntryPrice;
    }

    private static bool TryInferEntryBarTakeProfit(ReplayTrade trade, IndicatorCandle entryCandle)
    {
        return trade.Side == TradeSide.Long
            ? entryCandle.High >= trade.TargetPrice
            : entryCandle.Low <= trade.TargetPrice;
    }

    private static void RecordLoss(ReplayTrade trade, IndicatorCandle candle)
    {
        trade.Result = TradeResult.Loss;
        trade.ExitPrice = trade.StopPrice;
        trade.RMultiple = -1m;
        trade.ExitTime = candle.Time;
    }

    private void DrawTrade(RenderContext context, Rectangle area, decimal chartHigh, decimal chartLow, ReplayTrade trade)
    {
        var visibleHigh = Math.Max(chartHigh, chartLow);
        var visibleLow = Math.Min(chartHigh, chartLow);
        var topPrice = Math.Max(trade.TargetPrice, Math.Max(trade.EntryPrice, trade.StopPrice));
        var bottomPrice = Math.Min(trade.TargetPrice, Math.Min(trade.EntryPrice, trade.StopPrice));

        if (topPrice < visibleLow || bottomPrice > visibleHigh)
            return;

        var startBar = ResolveBar(trade.SignalTime);
        var endBar = trade.ExitTime.HasValue ? ResolveBar(trade.ExitTime.Value) : LastVisibleBarNumber;
        var tradeEndBar = Math.Max(startBar, endBar);
        var rawX1 = GetXByBarSafe(startBar);
        var rawX2 = GetXByBarSafe(tradeEndBar);

        if (rawX2 <= rawX1)
            rawX2 = rawX1 + 28;

        if (rawX2 < area.Left || rawX1 > area.Right)
            return;

        var x1 = Math.Max(area.Left, rawX1);
        var x2 = Math.Min(area.Right, rawX2);

        if (x2 <= x1)
            return;

        var entryY = PriceToY(trade.EntryPrice, visibleHigh, visibleLow, area);
        var stopY = PriceToY(trade.StopPrice, visibleHigh, visibleLow, area);
        var targetY = PriceToY(trade.TargetPrice, visibleHigh, visibleLow, area);
        var selected = trade.Id == _selectedTradeId;
        var sideColor = trade.Side == TradeSide.Long ? LongColor : ShortColor;
        var lineColor = selected ? SelectedColor : sideColor;
        var profitRect = Rectangle.FromLTRB(x1, Math.Min(entryY, targetY), x2, Math.Max(entryY, targetY));
        var lossRect = Rectangle.FromLTRB(x1, Math.Min(entryY, stopY), x2, Math.Max(entryY, stopY));

        context.FillRectangle(Color.FromArgb(42, 35, 150, 85), profitRect);
        context.FillRectangle(Color.FromArgb(44, 200, 60, 70), lossRect);
        context.DrawRectangle(new RenderPen(Color.FromArgb(selected ? 230 : 135, lineColor), selected ? 2 : 1), Union(profitRect, lossRect));
        context.DrawLine(new RenderPen(lineColor, selected ? 2 : 1), x1, entryY, x2, entryY);
        context.DrawLine(new RenderPen(Color.FromArgb(230, 45, 170, 90), 1), x1, targetY, x2, targetY);
        context.DrawLine(new RenderPen(Color.FromArgb(230, 220, 65, 75), 1), x1, stopY, x2, stopY);

        var hitBox = Union(profitRect, lossRect);
        hitBox.Inflate(4, 4);
        _tradeHitBoxes.Add((trade.Id, hitBox));

        if (!ShowLabels)
            return;

        var font = new RenderFont(UiFontFamily, 10);
        var label = $"{SideLabel(trade.Side)} {ModeLabel(trade.Mode)} {TargetModeLabel(trade.TargetMode)} {ResultLabel(trade.Result)} {trade.RMultiple:0.##}R";
        var labelY = Math.Min(entryY, targetY) - 18;
        context.DrawString(label, font, selected ? SelectedColor : Color.WhiteSmoke, x1 + 4, labelY);
        var displayLines = FormatDisplayLines(trade);
        var displayColor = selected ? SelectedColor : Color.FromArgb(245, 255, 220, 120);
        const int displayLineStartOffset = 22;
        const int displayLineHeight = 19;
        for (var i = 0; i < displayLines.Count; i++)
            context.DrawString(displayLines[i], font, displayColor, x1 + 4, labelY + displayLineStartOffset + i * displayLineHeight);
        context.DrawString($"E {FormatPrice(trade.EntryPrice)}", font, Color.WhiteSmoke, x2 + 4, entryY - 8);
        context.DrawString($"TP {FormatPrice(trade.TargetPrice)}", font, Color.FromArgb(235, 45, 170, 90), x2 + 4, targetY - 8);
        context.DrawString($"SL {FormatPrice(trade.StopPrice)}", font, Color.FromArgb(235, 220, 65, 75), x2 + 4, stopY - 8);
    }

    private void DrawReferenceTrade(RenderContext context, Rectangle area, decimal chartHigh, decimal chartLow, ReplayTrade trade)
    {
        var visibleHigh = Math.Max(chartHigh, chartLow);
        var visibleLow = Math.Min(chartHigh, chartLow);
        var topPrice = Math.Max(trade.TargetPrice, Math.Max(trade.EntryPrice, trade.StopPrice));
        var bottomPrice = Math.Min(trade.TargetPrice, Math.Min(trade.EntryPrice, trade.StopPrice));

        if (topPrice < visibleLow || bottomPrice > visibleHigh)
            return;

        var startBar = ResolveBar(trade.SignalTime);
        var endBar = trade.ExitTime.HasValue ? ResolveBar(trade.ExitTime.Value) : LastVisibleBarNumber;
        var tradeEndBar = Math.Max(startBar, endBar);
        var rawX1 = GetXByBarSafe(startBar);
        var rawX2 = GetXByBarSafe(tradeEndBar);

        if (rawX2 <= rawX1)
            rawX2 = rawX1 + 28;

        if (rawX2 < area.Left || rawX1 > area.Right)
            return;

        var x1 = Math.Max(area.Left, rawX1);
        var x2 = Math.Min(area.Right, rawX2);
        if (x2 <= x1)
            return;

        var entryY = PriceToY(trade.EntryPrice, visibleHigh, visibleLow, area);
        var stopY = PriceToY(trade.StopPrice, visibleHigh, visibleLow, area);
        var targetY = PriceToY(trade.TargetPrice, visibleHigh, visibleLow, area);
        var profitRect = Rectangle.FromLTRB(x1, Math.Min(entryY, targetY), x2, Math.Max(entryY, targetY));
        var riskRect = Rectangle.FromLTRB(x1, Math.Min(entryY, stopY), x2, Math.Max(entryY, stopY));
        var profitColor = Color.FromArgb(220, ReferenceProfitColor);
        var riskColor = Color.FromArgb(220, ReferenceRiskColor);
        var entryColor = Color.FromArgb(245, ReferenceEntryColor);
        var topY = Math.Min(targetY, stopY);

        context.FillRectangle(Color.FromArgb(24, ReferenceProfitColor), profitRect);
        context.FillRectangle(Color.FromArgb(24, ReferenceRiskColor), riskRect);
        context.DrawRectangle(new RenderPen(profitColor, 2), profitRect);
        context.DrawRectangle(new RenderPen(riskColor, 2), riskRect);
        context.DrawLine(new RenderPen(entryColor, 3), x1, entryY, x2, entryY);

        if (!ShowLabels)
            return;

        var font = new RenderFont(UiFontFamily, 10);
        var directionLabel = trade.Side == TradeSide.Long ? "REF L" : "REF S";
        var directionY = Math.Max(area.Top, topY - 24);
        DrawReferenceBadge(context, font, directionLabel, x1 + 2, directionY, 54, entryColor);
        DrawReferenceLevelBadge(context, font, "TP", x2, targetY, area, profitColor, horizontalSlot: 0);
        DrawReferenceLevelBadge(context, font, "E", x2, entryY, area, entryColor, horizontalSlot: 1);
        DrawReferenceLevelBadge(context, font, "SL", x2, stopY, area, riskColor, horizontalSlot: 0);
    }

    private static void DrawReferenceLevelBadge(
        RenderContext context,
        RenderFont font,
        string text,
        int lineEndX,
        int lineY,
        Rectangle area,
        Color borderColor,
        int horizontalSlot)
    {
        const int width = 30;
        const int height = 18;
        var x = Math.Clamp(lineEndX - width - 2 - horizontalSlot * (width + 4), area.Left, Math.Max(area.Left, area.Right - width));
        var y = Math.Clamp(lineY - height / 2, area.Top, Math.Max(area.Top, area.Bottom - height));
        DrawReferenceBadge(context, font, text, x, y, width, borderColor);
    }

    private static void DrawReferenceBadge(
        RenderContext context,
        RenderFont font,
        string text,
        int x,
        int y,
        int width,
        Color borderColor)
    {
        var rect = new Rectangle(x, y, width, 18);
        context.FillRectangle(Color.FromArgb(190, 24, 28, 33), rect);
        context.DrawRectangle(new RenderPen(borderColor, 1), rect);
        context.DrawString(text, font, Color.WhiteSmoke, rect.Left + 4, rect.Top + 3);
    }

    private void DrawPendingLimit(RenderContext context, Rectangle area, decimal chartHigh, decimal chartLow)
    {
        if (_pendingLimit is null)
            return;

        var visibleHigh = Math.Max(chartHigh, chartLow);
        var visibleLow = Math.Min(chartHigh, chartLow);
        if (_pendingLimit.EntryPrice < visibleLow || _pendingLimit.EntryPrice > visibleHigh)
            return;

        var x1 = Math.Max(area.Left, GetXByBarSafe(_pendingLimit.SignalBar));
        var y = PriceToY(_pendingLimit.EntryPrice, visibleHigh, visibleLow, area);
        var font = new RenderFont(UiFontFamily, 10);
        var color = Color.FromArgb(240, 255, 205, 80);
        context.DrawLine(new RenderPen(color, 2), x1, y, area.Right, y);
        context.DrawString("Limit entry - click stop", font, color, x1 + 6, y - 18);
    }

    private void DrawPendingManualTarget(RenderContext context, Rectangle area, decimal chartHigh, decimal chartLow)
    {
        if (_pendingManualTarget is null)
            return;

        var visibleHigh = Math.Max(chartHigh, chartLow);
        var visibleLow = Math.Min(chartHigh, chartLow);
        var topPrice = Math.Max(_pendingManualTarget.EntryPrice, _pendingManualTarget.StopPrice);
        var bottomPrice = Math.Min(_pendingManualTarget.EntryPrice, _pendingManualTarget.StopPrice);
        if (topPrice < visibleLow || bottomPrice > visibleHigh)
            return;

        var x1 = Math.Max(area.Left, GetXByBarSafe(_pendingManualTarget.SignalBar));
        var entryY = PriceToY(_pendingManualTarget.EntryPrice, visibleHigh, visibleLow, area);
        var stopY = PriceToY(_pendingManualTarget.StopPrice, visibleHigh, visibleLow, area);
        var font = new RenderFont(UiFontFamily, 10);
        var entryColor = Color.FromArgb(240, 240, 240, 240);
        var stopColor = Color.FromArgb(235, 220, 65, 75);
        var targetColor = Color.FromArgb(235, 45, 170, 90);
        context.DrawLine(new RenderPen(entryColor, 1), x1, entryY, area.Right, entryY);
        context.DrawLine(new RenderPen(stopColor, 1), x1, stopY, area.Right, stopY);
        context.DrawString("Click target", font, targetColor, x1 + 6, Math.Min(entryY, stopY) - 18);
    }

    private void DrawToolbar(RenderContext context, Rectangle area, IReadOnlyList<ReplayTrade> trades, int signalCount)
    {
        var font = new RenderFont(UiFontFamily, 10);
        const int toolbarWidth = 1410;
        var rowStartX = Math.Max(area.Left + 8, area.Left + (area.Width - toolbarWidth) / 2);
        var x = rowStartX;
        var y = area.Top + 8 + 2 * (28 + 4);
        const int height = 28;
        const int gap = 4;

        x = DrawButton(context, font, "side-long", "Long A", x, y, 76, height, Side == TradeSide.Long);
        x += gap;
        x = DrawButton(context, font, "side-short", "Short S", x, y, 78, height, Side == TradeSide.Short);
        x += gap + 6;
        x = DrawButton(context, font, "mode-market", "Mkt Q", x, y, 72, height, Mode == EntryMode.Market);
        x += gap;
        x = DrawButton(context, font, "mode-limit", "Limit W", x, y, 82, height, Mode == EntryMode.Limit);
        x += gap;
        x = DrawButton(context, font, "mode-midpoint", "Mid E", x, y, 72, height, Mode == EntryMode.Midpoint);
        x += gap + 6;
        x = DrawButton(context, font, "target-fixed-rr", "Fixed RR", x, y, 82, height, TargetPriceMode == TargetMode.FixedRewardRisk);
        x += gap;
        x = DrawButton(context, font, "target-manual", "Manual TP", x, y, 92, height, TargetPriceMode == TargetMode.ManualTarget);
        x += gap + 6;
        x = DrawPanel(context, font, $"RR {RewardRiskRatio:0.##}", x, y, 72, height);
        x += gap;
        x = DrawButton(context, font, "rr-down", "-", x, y, 34, height, false);
        x += gap;
        x = DrawButton(context, font, "rr-up", "+", x, y, 34, height, false);
        x += gap + 8;
        x = DrawPanel(context, font, $"Batch {BatchRewardRiskRatio:0.##}", x, y, 92, height);
        x += gap;
        x = DrawButton(context, font, "batch-rr-down", "-", x, y, 34, height, false);
        x += gap;
        x = DrawButton(context, font, "batch-rr-up", "+", x, y, 34, height, false);
        x += gap;
        x = DrawButton(context, font, "apply-rr", "Apply RR", x, y, 82, height, false);

        x = rowStartX;
        y += height + gap;
        x = DrawPanel(context, font, $"Lots {Lots}", x, y, 82, height);
        x += gap;
        x = DrawButton(context, font, "lots-down", "-", x, y, 34, height, false);
        x += gap;
        x = DrawButton(context, font, "lots-up", "+", x, y, 34, height, false);
        x += gap + 8;
        x = DrawPanel(context, font, $"Offset {MarketOffsetTicks}t", x, y, 96, height);
        x += gap + 8;
        x = DrawButton(context, font, "browse-export", "Browse", x, y, 76, height, false);
        x += gap;
        x = DrawButton(context, font, "export", "Export", x, y, 76, height, false);
        x += gap;
        x = DrawButton(context, font, "export-atas", "ATAS", x, y, 62, height, false);
        x += gap;
        x = DrawButton(context, font, "import", "Import", x, y, 76, height, false);
        x += gap;
        var smartImportText = _pendingSmartImport is null ? "Smart Import" : "Smart Pending";
        x = DrawButton(context, font, "smart-import", smartImportText, x, y, 108, height, _pendingSmartImport is not null);
        x += gap;
        x = DrawButton(context, font, "note", "Tags/Note", x, y, 90, height, false);
        x += gap;
        x = DrawButton(context, font, "exit-bar", "Exit R", x, y, 72, height, _pendingExitBarTradeId is not null);
        x += gap;
        x = DrawButton(context, font, "clear", "Clear", x, y, 62, height, false, Color.FromArgb(170, 95, 45, 45));
        x += gap + 8;
        var stats = TradeStatistics.Calculate(trades);
        var statsText = $"Stats  {stats.TradeCount}\u7b14  \u591a{stats.LongTrades} \u7a7a{stats.ShortTrades}  \u80dc\u7387 {stats.WinRate:0.0}%";
        DrawButton(context, font, "stats", statsText, x, y, Math.Max(310, EstimateToolbarTextWidth(statsText)), height, _showStatisticsPanel);

        x = rowStartX;
        y += height + gap;
        var statusWidth = Math.Max(120, area.Right - x - 8);
        DrawPanel(context, font, $"X1 {MouseActionLabel(XButton1Action)} | X2 {MouseActionLabel(XButton2Action)} | {_lastMessage}", x, y, statusWidth, height);

        x = rowStartX;
        y += height + gap;
        x = DrawPanel(context, font, $"Signals {signalCount}", x, y, 92, height);
        x += gap;
        x = DrawButton(context, font, "import-signal", "Signal", x, y, 72, height, false);
        x += gap;
        x = DrawButton(context, font, "export-signal-csv", "Signal CSV", x, y, 96, height, false);
        x += gap;
        x = DrawButton(context, font, "export-signal-atas", "Signal ATAS", x, y, 104, height, false);
        x += gap;
        if (area.Right - x - 8 < 260)
        {
            x = rowStartX;
            y += height + gap;
        }

        statusWidth = Math.Max(120, area.Right - x - 8);
        DrawPanel(context, font, $"Draw only | {_lastMessage}", x, y, statusWidth, height);

        x = rowStartX;
        y += height + gap;
        x = DrawPanel(context, font, "Layers", x, y, 82, height);
        x += gap;
        x = DrawButton(context, font, "ref-import", "Ref Load", x, y, 92, height, false);
        x += gap;
        var refToggleText = _showReferenceTrades
            ? $"Ref Hide ({_referenceTrades.Count})"
            : $"Ref Show ({_referenceTrades.Count})";
        var refToggleWidth = Math.Max(132, EstimateToolbarTextWidth(refToggleText) + 12);
        x = DrawButton(context, font, "ref-toggle", refToggleText, x, y, refToggleWidth, height, _showReferenceTrades && _referenceTrades.Count > 0);
        x += gap;
        var tradeToggleText = _showCurrentTrades
            ? $"Trade Hide ({trades.Count})"
            : $"Trade Show ({trades.Count})";
        var tradeToggleWidth = Math.Max(148, EstimateToolbarTextWidth(tradeToggleText) + 12);
        x = DrawButton(context, font, "trades-toggle", tradeToggleText, x, y, tradeToggleWidth, height, _showCurrentTrades && trades.Count > 0);
        x += gap + 12;
        x = DrawButton(context, font, "ref-clear", "Ref Clear", x, y, 94, height, false);
        x += gap + 12;
        var refStats = TradeStatistics.Calculate(_referenceTrades);
        var refStatsText = $"Ref Stats  {refStats.TradeCount}笔  多{refStats.LongTrades} 空{refStats.ShortTrades}  胜率 {refStats.WinRate:0.0}%";
        DrawButton(
            context,
            font,
            "ref-stats",
            refStatsText,
            x,
            y,
            Math.Max(330, EstimateToolbarTextWidth(refStatsText) + 12),
            height,
            _showReferenceStatisticsPanel);

        x = rowStartX;
        y += height + gap;
        x = DrawPanel(context, font, "Context", x, y, 82, height);
        x += gap;
        x = DrawButton(context, font, "bias-neutral", "中性偏见", x, y, 96, height, CurrentBias == MarketBias.NeutralBias);
        x += gap;
        x = DrawButton(context, font, "bias-long", "多头偏见", x, y, 96, height, CurrentBias == MarketBias.LongBias);
        x += gap;
        x = DrawButton(context, font, "bias-short", "空头偏见", x, y, 96, height, CurrentBias == MarketBias.ShortBias);
        x += gap + 12;
        x = DrawButton(context, font, "manage-tags", "Manage Tags", x, y, 116, height, false);
        x += gap;
        DrawButton(context, font, "tag-stats", "Tag Stats", x, y, 96, height, false);
    }

    private int DrawButton(RenderContext context, RenderFont font, string key, string text, int x, int y, int width, int height, bool active, Color? fill = null)
    {
        var rect = new Rectangle(x, y, width, height);
        var color = fill ?? (active ? Color.FromArgb(220, 25, 118, 210) : Color.FromArgb(Math.Clamp(PanelOpacity, 0, 255), 52, 58, 66));
        context.FillRectangle(color, rect);
        context.DrawRectangle(new RenderPen(Color.FromArgb(active ? 220 : 120, 225, 230, 235), 1), rect);
        context.DrawString(text, font, Color.WhiteSmoke, x + 6, y + 6);
        _toolbarHitBoxes.Add((key, rect));
        return rect.Right;
    }

    private bool TryGetMouseShortcutAction(RenderControlMouseEventArgs e, out MouseShortcutAction action)
    {
        action = MouseShortcutAction.None;
        if (IsMouseButton(e, RenderControlMouseButtons.XButton1))
            action = XButton1Action;
        else if (IsMouseButton(e, RenderControlMouseButtons.XButton2))
            action = XButton2Action;

        return action != MouseShortcutAction.None;
    }

    private static bool IsMouseButton(RenderControlMouseEventArgs e, RenderControlMouseButtons button)
    {
        return e.ChangedButton == button || e.Button == button;
    }

    private static int DrawPanel(RenderContext context, RenderFont font, string text, int x, int y, int width, int height)
    {
        var rect = new Rectangle(x, y, width, height);
        context.FillRectangle(Color.FromArgb(190, 28, 31, 36), rect);
        context.DrawRectangle(new RenderPen(Color.FromArgb(90, 210, 215, 220), 1), rect);
        context.DrawString(text, font, Color.WhiteSmoke, x + 6, y + 6);
        return rect.Right;
    }

    private static int EstimateToolbarTextWidth(string text)
    {
        var units = text.Sum(ch => ch < 128 ? 8 : 16);
        return Math.Clamp(units + 16, 56, 260);
    }

    private void DrawStatisticsPanel(RenderContext context, Rectangle area, IReadOnlyList<ReplayTrade> trades)
    {
        if (!_showStatisticsPanel)
            return;

        DrawStatisticsComparisonPanel(context, area, trades, "Stats", placeBesideExistingPanel: false);
    }

    private void DrawReferenceStatisticsPanel(RenderContext context, Rectangle area)
    {
        if (!_showReferenceStatisticsPanel)
            return;

        DrawStatisticsComparisonPanel(context, area, _referenceTrades, "Ref Stats", placeBesideExistingPanel: _showStatisticsPanel);
    }

    private void DrawStatisticsComparisonPanel(
        RenderContext context,
        Rectangle area,
        IReadOnlyList<ReplayTrade> trades,
        string title,
        bool placeBesideExistingPanel)
    {
        var actual = TradeStatistics.Calculate(trades);
        var previewTrades = BuildBatchPreviewTrades(trades, Math.Clamp(BatchRewardRiskRatio, 0.1m, 20m));
        var preview = TradeStatistics.Calculate(previewTrades);

        var font = new RenderFont(UiFontFamily, 10);
        var titleFont = new RenderFont(UiFontFamily, 11);
        const int width = 430;
        const int rowHeight = 21;
        const int padding = 10;
        var rows = new (string Label, string Actual, string Preview)[]
        {
            ("\u4ea4\u6613\u7b14\u6570", actual.TradeCount.ToString(CultureInfo.InvariantCulture), preview.TradeCount.ToString(CultureInfo.InvariantCulture)),
            ("\u591a\u5355\u6570\u91cf", actual.LongTrades.ToString(CultureInfo.InvariantCulture), preview.LongTrades.ToString(CultureInfo.InvariantCulture)),
            ("\u7a7a\u5355\u6570\u91cf", actual.ShortTrades.ToString(CultureInfo.InvariantCulture), preview.ShortTrades.ToString(CultureInfo.InvariantCulture)),
            ("\u80dc\u7b14\u6570", actual.WinningTrades.ToString(CultureInfo.InvariantCulture), preview.WinningTrades.ToString(CultureInfo.InvariantCulture)),
            ("\u4e8f\u7b14\u6570", actual.LosingTrades.ToString(CultureInfo.InvariantCulture), preview.LosingTrades.ToString(CultureInfo.InvariantCulture)),
            ("\u80dc\u7387", FormatPercent(actual.WinRate), FormatPercent(preview.WinRate)),
            ("\u603b\u76c8\u4e8f", FormatMoney(actual.NetPnl), FormatMoney(preview.NetPnl)),
            ("\u4ea4\u6613\u590f\u666e", FormatRatio(actual.TradeSharpeRatio), FormatRatio(preview.TradeSharpeRatio)),
            ("\u65e5\u590f\u666e", FormatRatio(actual.SharpeRatio), FormatRatio(preview.SharpeRatio)),
            ("\u6700\u5927\u56de\u64a4", FormatMoney(actual.MaxDrawdown), FormatMoney(preview.MaxDrawdown)),
            ("\u76c8\u4e8f\u6bd4", FormatRatio(actual.PayoffRatio), FormatRatio(preview.PayoffRatio)),
            ("\u6700\u5927\u8fde\u8d62", actual.MaxConsecutiveWins.ToString(CultureInfo.InvariantCulture), preview.MaxConsecutiveWins.ToString(CultureInfo.InvariantCulture)),
            ("\u6700\u5927\u8fde\u4e8f", actual.MaxConsecutiveLosses.ToString(CultureInfo.InvariantCulture), preview.MaxConsecutiveLosses.ToString(CultureInfo.InvariantCulture))
        };

        var height = padding * 2 + 28 + rowHeight * (rows.Length + 2);
        var rightX = Math.Max(area.Left + 8, area.Right - width - 12);
        var x = rightX;
        var y = area.Top + 8 + 6 * (28 + 4);
        if (placeBesideExistingPanel)
        {
            var besideX = rightX - width - 8;
            if (besideX >= area.Left + 8)
                x = besideX;
            else
                y += height + 8;
        }

        var rect = new Rectangle(x, y, width, height);
        context.FillRectangle(Color.FromArgb(Math.Clamp(PanelOpacity, 0, 255), 22, 25, 30), rect);
        context.DrawRectangle(new RenderPen(Color.FromArgb(150, 225, 230, 235), 1), rect);

        context.DrawString($"{title}   Batch {BatchRewardRiskRatio:0.##} preview", titleFont, Color.WhiteSmoke, x + padding, y + padding);

        var labelX = x + padding;
        var actualX = x + 160;
        var previewX = x + 280;
        var rowY = y + padding + 30;
        context.DrawString("\u5f53\u524d", font, Color.FromArgb(235, 220, 225, 230), actualX, rowY);
        context.DrawString("Batch", font, Color.FromArgb(235, 220, 225, 230), previewX, rowY);
        rowY += rowHeight;

        foreach (var row in rows)
        {
            context.DrawString(row.Label, font, Color.FromArgb(225, 205, 210, 216), labelX, rowY);
            context.DrawString(row.Actual, font, Color.WhiteSmoke, actualX, rowY);
            context.DrawString(row.Preview, font, Color.WhiteSmoke, previewX, rowY);
            rowY += rowHeight;
        }

        var openLine = $"Open {actual.OpenTrades} / NoFill {actual.NoFillTrades}";
        context.DrawString(openLine, font, Color.FromArgb(220, 185, 190, 196), labelX, rowY + 2);
    }

    private void SaveTrade(ReplayTrade trade)
    {
        lock (StoreSync)
        {
            var state = LoadStateNoLock();
            state.Trades.Add(trade);
            SaveStateNoLock(state);
        }
    }

    private void UpdateUnfinishedTrades()
    {
        var instrument = InstrumentKey();
        var timeFrame = CurrentTimeFrame();
        var changed = false;

        lock (StoreSync)
        {
            var state = LoadStateNoLock();

            foreach (var trade in state.Trades)
            {
                if (trade.Instrument != instrument ||
                    trade.TimeFrame != timeFrame ||
                    trade.ExitTime.HasValue ||
                    trade.Result is TradeResult.Win or TradeResult.Loss)
                {
                    continue;
                }

                var previousResult = trade.Result;
                var previousExitTime = trade.ExitTime;
                var previousExitPrice = trade.ExitPrice;
                var previousMaxFavorablePoints = trade.MaxFavorablePoints;
                var previousMaxAdversePoints = trade.MaxAdversePoints;
                var scanStartBar = ResolveBar(trade.SignalTime) + 1;

                EvaluateTrade(trade, scanStartBar);

                changed = changed ||
                          previousResult != trade.Result ||
                          previousExitTime != trade.ExitTime ||
                          previousExitPrice != trade.ExitPrice ||
                          previousMaxFavorablePoints != trade.MaxFavorablePoints ||
                          previousMaxAdversePoints != trade.MaxAdversePoints;
            }

            if (changed)
                SaveStateNoLock(state);
        }
    }

    private void ApplyBatchRewardRiskRatio()
    {
        var batchRr = Math.Clamp(BatchRewardRiskRatio, 0.1m, 20m);
        var instrument = InstrumentKey();
        var timeFrame = CurrentTimeFrame();
        var updated = 0;

        lock (StoreSync)
        {
            var state = LoadStateNoLock();

            foreach (var trade in state.Trades)
            {
                if (trade.Instrument != instrument || trade.TimeFrame != timeFrame)
                    continue;

                if (trade.TargetMode == TargetMode.ManualTarget)
                    continue;

                ApplyRewardRiskRatio(trade, batchRr);
                EvaluateTrade(trade, ResolveBar(trade.SignalTime) + 1);
                updated++;
            }

            SaveStateNoLock(state);
        }

        _lastMessage = $"Applied RR {batchRr:0.##} to {updated} trades";
    }

    private void ApplyRewardRiskRatio(ReplayTrade trade, decimal rewardRiskRatio)
    {
        var riskPoints = Math.Abs(trade.EntryPrice - trade.StopPrice);
        trade.RiskPoints = riskPoints;
        trade.RewardRiskRatio = rewardRiskRatio;
        trade.TargetMode = TargetMode.FixedRewardRisk;
        trade.TargetPrice = trade.Side == TradeSide.Long
            ? trade.EntryPrice + riskPoints * rewardRiskRatio
            : trade.EntryPrice - riskPoints * rewardRiskRatio;
        trade.TargetPrice = RoundToTick(trade.TargetPrice);
    }

    private List<ReplayTrade> BuildBatchPreviewTrades(IReadOnlyList<ReplayTrade> trades, decimal rewardRiskRatio)
    {
        var preview = new List<ReplayTrade>(trades.Count);
        foreach (var trade in trades)
        {
            var clone = CloneTrade(trade);
            if (clone.TargetMode != TargetMode.ManualTarget)
            {
                ApplyRewardRiskRatio(clone, rewardRiskRatio);
                EvaluateTrade(clone, ResolveBar(clone.SignalTime) + 1);
            }

            preview.Add(clone);
        }

        return preview;
    }

    private static ReplayTrade CloneTrade(ReplayTrade trade)
    {
        return new ReplayTrade
        {
            Id = trade.Id,
            Instrument = trade.Instrument,
            TimeFrame = trade.TimeFrame,
            Side = trade.Side,
            Mode = trade.Mode,
            Result = trade.Result,
            SignalTime = trade.SignalTime,
            SignalBar = trade.SignalBar,
            EntryTime = trade.EntryTime,
            ExitTime = trade.ExitTime,
            EntryPrice = trade.EntryPrice,
            StopPrice = trade.StopPrice,
            TargetPrice = trade.TargetPrice,
            ExitPrice = trade.ExitPrice,
            RMultiple = trade.RMultiple,
            Lots = trade.Lots,
            PointValue = trade.PointValue,
            PnlMoney = trade.PnlMoney,
            MaxFavorablePoints = trade.MaxFavorablePoints,
            MaxAdversePoints = trade.MaxAdversePoints,
            MaxFavorableMoney = trade.MaxFavorableMoney,
            MaxAdverseMoney = trade.MaxAdverseMoney,
            RiskPoints = trade.RiskPoints,
            RewardRiskRatio = trade.RewardRiskRatio,
            TargetMode = trade.TargetMode,
            TimeZone = trade.TimeZone,
            CreatedAt = trade.CreatedAt,
            Bias = trade.Bias,
            TagIds = trade.TagIds?.ToList() ?? new List<string>(),
            Tags = TradeTags.Normalize(trade.Tags),
            Note1 = trade.Note1,
            Note2 = trade.Note2,
            Note3 = trade.Note3
        };
    }

    private void BeginExitBarSelection()
    {
        if (string.IsNullOrWhiteSpace(_selectedTradeId))
        {
            _lastMessage = "Select a trade before choosing exit bar";
            return;
        }

        if (_selectedTradeId.StartsWith("signal:", StringComparison.Ordinal))
        {
            _lastMessage = "Select a replay trade, not a signal";
            return;
        }

        lock (StoreSync)
        {
            if (LoadStateNoLock().Trades.All(x => x.Id != _selectedTradeId))
            {
                _lastMessage = "Selected trade was not found";
                _selectedTradeId = null;
                _pendingExitBarTradeId = null;
                return;
            }
        }

        _pendingLimit = null;
        _pendingManualTarget = null;
        _pendingExitBarTradeId = _selectedTradeId;
        _lastMessage = "Click exit bar for selected trade";
    }

    private void HandleExitBarClick(int x)
    {
        if (string.IsNullOrWhiteSpace(_pendingExitBarTradeId))
            return;

        if (!TryGetBarByX(x, out var bar))
        {
            _lastMessage = "No candle bar at click; click another bar or Esc";
            return;
        }

        var candles = BuildReplayCandles();
        if (candles.Count == 0)
        {
            _lastMessage = "No candle data";
            return;
        }

        var tradeId = _pendingExitBarTradeId;
        var clearPending = false;
        var applied = false;
        var message = string.Empty;

        lock (StoreSync)
        {
            var state = LoadStateNoLock();
            var trade = state.Trades.FirstOrDefault(x => x.Id == tradeId);
            if (trade is null)
            {
                message = "Selected trade was not found";
                _selectedTradeId = null;
                clearPending = true;
            }
            else
            {
                applied = TradeEvaluator.TryApplyManualExitBar(trade, candles, bar, out message);
                if (applied)
                {
                    SaveStateNoLock(state);
                    _selectedTradeId = trade.Id;
                    clearPending = true;
                }
            }
        }

        if (clearPending)
            _pendingExitBarTradeId = null;

        _lastMessage = applied
            ? $"{message} at bar {bar}"
            : $"{message}; click another bar or Esc";
    }

    private void EditSelectedTradeNotes()
    {
        if (string.IsNullOrWhiteSpace(_selectedTradeId))
        {
            _lastMessage = "Select a trade before editing notes";
            return;
        }

        ReplayTrade? selectedTrade;
        TradeTagCatalog catalog;
        lock (StoreSync)
        {
            selectedTrade = LoadStateNoLock().Trades.FirstOrDefault(x => x.Id == _selectedTradeId);
            catalog = LoadTagCatalogNoLock();
        }

        if (selectedTrade is null)
        {
            _lastMessage = "Selected trade was not found";
            _selectedTradeId = null;
            return;
        }

        if (!TryEditTradeContextDialog(selectedTrade, catalog, out var bias, out var tagIds, out var note1, out var note2, out var note3))
            return;

        lock (StoreSync)
        {
            var state = LoadStateNoLock();
            var trade = state.Trades.FirstOrDefault(x => x.Id == selectedTrade.Id);
            if (trade is null)
            {
                _lastMessage = "Selected trade was not found";
                _selectedTradeId = null;
                return;
            }

            trade.Bias = bias;
            trade.TagIds = tagIds;
            trade.Tags = TradeTagCatalogService.ResolveNames(catalog, tagIds).ToList();
            trade.Note1 = note1;
            trade.Note2 = note2;
            trade.Note3 = note3;
            SaveStateNoLock(state);
        }

        _lastMessage = $"Trade context updated: {MarketBiasLabel(bias)}, {tagIds.Count} tags";
    }

    private void ManageTradeTags()
    {
        StoreState state;
        TradeTagCatalog catalog;
        lock (StoreSync)
        {
            state = LoadStateNoLock();
            catalog = LoadTagCatalogNoLock();
        }

        if (!ShowTagManagerDialog(catalog, state.Trades))
            return;

        lock (StoreSync)
        {
            var latestState = LoadStateNoLock();
            TradeTagCatalogService.SynchronizeLegacyTags(catalog, latestState.Trades);
            SaveTagCatalogNoLock(catalog);
            SaveStateNoLock(latestState);
        }

        _lastMessage = $"Tag catalog updated: {catalog.Tags.Count(x => x.Active)} active";
    }

    private void ShowTagStatistics()
    {
        try
        {
            List<ReplayTrade> trades;
            TradeTagCatalog catalog;
            lock (StoreSync)
            {
                trades = LoadTradesForInstrument();
                catalog = LoadTagCatalogNoLock();
            }

            var usedTagIds = trades
                .SelectMany(x => x.TagIds ?? new List<string>())
                .ToHashSet(StringComparer.Ordinal);
            if (usedTagIds.Count == 0)
            {
                _lastMessage = "Tag Stats: no tagged trades";
                return;
            }

            var previewTrades = BuildBatchPreviewTrades(trades, Math.Clamp(BatchRewardRiskRatio, 0.1m, 20m));
            ShowTagStatisticsDialog(catalog, trades, previewTrades, BatchRewardRiskRatio);
        }
        catch (Exception ex)
        {
            _lastMessage = $"Tag Stats failed: {ex.Message}";
        }
    }

    private static void ShowTagStatisticsDialog(
        TradeTagCatalog catalog,
        IReadOnlyList<ReplayTrade> actualTrades,
        IReadOnlyList<ReplayTrade> batchTrades,
        decimal batchRewardRiskRatio)
    {
        using var form = new WinForms.Form
        {
            Text = "Tag Statistics",
            TopMost = true,
            StartPosition = WinForms.FormStartPosition.CenterScreen,
            Width = 1120,
            Height = 700,
            MinimumSize = new Size(860, 560)
        };

        using var root = new WinForms.TableLayoutPanel
        {
            Dock = WinForms.DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new WinForms.Padding(8)
        };
        root.ColumnStyles.Add(new WinForms.ColumnStyle(WinForms.SizeType.Percent, 100));
        root.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Absolute, 42));
        root.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Percent, 100));

        using var controls = new WinForms.FlowLayoutPanel
        {
            Dock = WinForms.DockStyle.Fill,
            FlowDirection = WinForms.FlowDirection.LeftToRight,
            WrapContents = false
        };
        using var searchLabel = new WinForms.Label { Text = "Search", AutoSize = true, Margin = new WinForms.Padding(3, 9, 3, 0) };
        using var searchBox = new WinForms.TextBox { Width = 220, Margin = new WinForms.Padding(3, 5, 12, 0) };
        using var modeLabel = new WinForms.Label { Text = "View", AutoSize = true, Margin = new WinForms.Padding(3, 9, 3, 0) };
        using var modeBox = new WinForms.ComboBox
        {
            DropDownStyle = WinForms.ComboBoxStyle.DropDownList,
            Width = 120,
            Margin = new WinForms.Padding(3, 5, 12, 0)
        };
        modeBox.Items.Add("Actual");
        modeBox.Items.Add($"Batch {batchRewardRiskRatio:0.##}");
        modeBox.SelectedIndex = 0;
        using var minimumLabel = new WinForms.Label { Text = "Min trades", AutoSize = true, Margin = new WinForms.Padding(3, 9, 3, 0) };
        using var minimumBox = new WinForms.NumericUpDown
        {
            Minimum = 1,
            Maximum = 10000,
            Value = 1,
            Width = 72,
            Margin = new WinForms.Padding(3, 5, 12, 0)
        };
        using var closeButton = new WinForms.Button { Text = "Close", Width = 84, Height = 28, Margin = new WinForms.Padding(12, 3, 0, 0) };
        controls.Controls.Add(searchLabel);
        controls.Controls.Add(searchBox);
        controls.Controls.Add(modeLabel);
        controls.Controls.Add(modeBox);
        controls.Controls.Add(minimumLabel);
        controls.Controls.Add(minimumBox);
        controls.Controls.Add(closeButton);

        using var split = new WinForms.SplitContainer
        {
            Dock = WinForms.DockStyle.Fill,
            Orientation = WinForms.Orientation.Horizontal
        };
        using var overview = new WinForms.DataGridView
        {
            Dock = WinForms.DockStyle.Fill,
            ReadOnly = true,
            MultiSelect = false,
            SelectionMode = WinForms.DataGridViewSelectionMode.FullRowSelect,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = WinForms.DataGridViewAutoSizeColumnsMode.Fill
        };
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Tag", HeaderText = "Tag", FillWeight = 28, SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Trades", HeaderText = "Trades", FillWeight = 9, ValueType = typeof(int), SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Long", HeaderText = "Long", FillWeight = 8, ValueType = typeof(int), SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Short", HeaderText = "Short", FillWeight = 8, ValueType = typeof(int), SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "WinRate", HeaderText = "Win %", FillWeight = 10, ValueType = typeof(decimal), SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "AverageR", HeaderText = "Avg R", FillWeight = 10, ValueType = typeof(decimal), SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "NetR", HeaderText = "Net R", FillWeight = 10, ValueType = typeof(decimal), SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Payoff", HeaderText = "Payoff", FillWeight = 10, ValueType = typeof(decimal), SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Sharpe", HeaderText = "Trade Sharpe", FillWeight = 13, ValueType = typeof(decimal), SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        overview.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Drawdown", HeaderText = "Max DD", FillWeight = 11, ValueType = typeof(decimal), SortMode = WinForms.DataGridViewColumnSortMode.Automatic });
        foreach (WinForms.DataGridViewColumn column in overview.Columns)
        {
            if (column.ValueType == typeof(decimal))
                column.DefaultCellStyle.Format = "0.####";
        }

        using var detail = new WinForms.DataGridView
        {
            Dock = WinForms.DockStyle.Fill,
            ReadOnly = true,
            MultiSelect = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = WinForms.DataGridViewAutoSizeColumnsMode.Fill
        };
        detail.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Metric", HeaderText = "Metric", FillWeight = 28 });
        detail.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Tagged", HeaderText = "Tagged Actual", FillWeight = 18 });
        detail.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Other", HeaderText = "Other Trades", FillWeight = 18 });
        detail.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Batch", HeaderText = $"Tagged Batch {batchRewardRiskRatio:0.##}", FillWeight = 20 });
        detail.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Difference", HeaderText = "Tag - Other", FillWeight = 16 });

        split.Panel1.Controls.Add(overview);
        split.Panel2.Controls.Add(detail);
        root.Controls.Add(controls, 0, 0);
        root.Controls.Add(split, 0, 1);
        form.Controls.Add(root);

        var usedDefinitions = catalog.Tags
            .Where(definition => actualTrades.Any(trade => TradeHasTag(trade, definition.Id)))
            .ToList();

        string? SelectedTagId() => overview.CurrentRow?.Tag as string;

        void RefreshDetail()
        {
            detail.Rows.Clear();
            var tagId = SelectedTagId();
            if (string.IsNullOrWhiteSpace(tagId))
                return;

            var tagged = TradeStatistics.Calculate(actualTrades.Where(x => TradeHasTag(x, tagId)));
            var other = TradeStatistics.Calculate(actualTrades.Where(x => !TradeHasTag(x, tagId)));
            var batch = TradeStatistics.Calculate(batchTrades.Where(x => TradeHasTag(x, tagId)));

            detail.Rows.Add("交易笔数", tagged.TradeCount, other.TradeCount, batch.TradeCount, string.Empty);
            detail.Rows.Add("多 / 空", $"{tagged.LongTrades} / {tagged.ShortTrades}", $"{other.LongTrades} / {other.ShortTrades}", $"{batch.LongTrades} / {batch.ShortTrades}", string.Empty);
            detail.Rows.Add("胜率", FormatPercent(tagged.WinRate), FormatPercent(other.WinRate), FormatPercent(batch.WinRate), FormatSigned(tagged.WinRate - other.WinRate, "%"));
            detail.Rows.Add("平均 R", FormatRatio(tagged.AverageR), FormatRatio(other.AverageR), FormatRatio(batch.AverageR), FormatSigned(tagged.AverageR - other.AverageR));
            detail.Rows.Add("总 R", FormatRatio(tagged.NetR), FormatRatio(other.NetR), FormatRatio(batch.NetR), FormatSigned(tagged.NetR - other.NetR));
            detail.Rows.Add("盈亏比", FormatRatio(tagged.PayoffRatio), FormatRatio(other.PayoffRatio), FormatRatio(batch.PayoffRatio), FormatSigned(tagged.PayoffRatio - other.PayoffRatio));
            detail.Rows.Add("交易夏普", FormatRatio(tagged.TradeSharpeRatio), FormatRatio(other.TradeSharpeRatio), FormatRatio(batch.TradeSharpeRatio), FormatSigned(tagged.TradeSharpeRatio - other.TradeSharpeRatio));
            detail.Rows.Add("日夏普", FormatRatio(tagged.SharpeRatio), FormatRatio(other.SharpeRatio), FormatRatio(batch.SharpeRatio), FormatSigned(tagged.SharpeRatio - other.SharpeRatio));
            detail.Rows.Add("最大回撤", FormatMoney(tagged.MaxDrawdown), FormatMoney(other.MaxDrawdown), FormatMoney(batch.MaxDrawdown), FormatSigned(tagged.MaxDrawdown - other.MaxDrawdown));
            detail.Rows.Add("最大连赢", tagged.MaxConsecutiveWins, other.MaxConsecutiveWins, batch.MaxConsecutiveWins, string.Empty);
            detail.Rows.Add("最大连亏", tagged.MaxConsecutiveLosses, other.MaxConsecutiveLosses, batch.MaxConsecutiveLosses, string.Empty);
        }

        void RefreshOverview()
        {
            var preferredId = SelectedTagId();
            var source = modeBox.SelectedIndex == 1 ? batchTrades : actualTrades;
            var query = searchBox.Text.Trim();
            var minimum = (int)minimumBox.Value;
            overview.Rows.Clear();

            foreach (var definition in usedDefinitions
                         .Where(x => query.Length == 0 || x.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                         .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                var stats = TradeStatistics.Calculate(source.Where(x => TradeHasTag(x, definition.Id)));
                if (stats.TradeCount < minimum)
                    continue;

                var index = overview.Rows.Add(
                    definition.Name,
                    stats.TradeCount,
                    stats.LongTrades,
                    stats.ShortTrades,
                    stats.WinRate,
                    stats.AverageR,
                    stats.NetR,
                    stats.PayoffRatio,
                    stats.TradeSharpeRatio,
                    stats.MaxDrawdown);
                overview.Rows[index].Tag = definition.Id;
                if (string.Equals(definition.Id, preferredId, StringComparison.Ordinal))
                    overview.CurrentCell = overview.Rows[index].Cells[0];
            }

            if (overview.CurrentRow is null && overview.Rows.Count > 0)
                overview.CurrentCell = overview.Rows[0].Cells[0];

            RefreshDetail();
        }

        searchBox.TextChanged += (_, _) => RefreshOverview();
        modeBox.SelectedIndexChanged += (_, _) => RefreshOverview();
        minimumBox.ValueChanged += (_, _) => RefreshOverview();
        overview.SelectionChanged += (_, _) => RefreshDetail();
        closeButton.Click += (_, _) => form.Close();
        form.Shown += (_, _) =>
        {
            split.Panel1MinSize = 180;
            split.Panel2MinSize = 180;
            split.SplitterDistance = Math.Clamp(
                310,
                split.Panel1MinSize,
                Math.Max(split.Panel1MinSize, split.Height - split.Panel2MinSize - split.SplitterWidth));
        };

        RefreshOverview();
        form.ShowDialog();
    }

    private static bool TradeHasTag(ReplayTrade trade, string tagId)
    {
        return trade.TagIds?.Contains(tagId, StringComparer.Ordinal) == true;
    }

    private static string FormatSigned(decimal value, string suffix = "")
    {
        var prefix = value > 0 ? "+" : string.Empty;
        return $"{prefix}{value:0.####}{suffix}";
    }

    private static bool ShowTagManagerDialog(TradeTagCatalog catalog, IReadOnlyList<ReplayTrade> trades)
    {
        var changed = false;
        using var form = new WinForms.Form
        {
            Text = "Manage Trade Tags",
            TopMost = true,
            StartPosition = WinForms.FormStartPosition.CenterScreen,
            Width = 620,
            Height = 460,
            MinimizeBox = false,
            MaximizeBox = false
        };

        using var searchPanel = new WinForms.Panel
        {
            Dock = WinForms.DockStyle.Top,
            Height = 46,
            Padding = new WinForms.Padding(10, 10, 10, 6)
        };
        using var searchLabel = new WinForms.Label
        {
            Text = "Search",
            AutoSize = true,
            Left = 10,
            Top = 15
        };
        using var searchBox = new WinForms.TextBox
        {
            Left = 72,
            Top = 11,
            Width = 510,
            Anchor = WinForms.AnchorStyles.Left | WinForms.AnchorStyles.Top | WinForms.AnchorStyles.Right
        };
        searchPanel.Controls.Add(searchLabel);
        searchPanel.Controls.Add(searchBox);

        using var grid = new WinForms.DataGridView
        {
            Dock = WinForms.DockStyle.Fill,
            ReadOnly = true,
            MultiSelect = false,
            SelectionMode = WinForms.DataGridViewSelectionMode.FullRowSelect,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = WinForms.DataGridViewAutoSizeColumnsMode.Fill
        };
        grid.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Tag", FillWeight = 65 });
        grid.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", FillWeight = 18 });
        grid.Columns.Add(new WinForms.DataGridViewTextBoxColumn { Name = "Usage", HeaderText = "Trades", FillWeight = 17 });

        using var buttonPanel = new WinForms.FlowLayoutPanel
        {
            Dock = WinForms.DockStyle.Bottom,
            Height = 52,
            Padding = new WinForms.Padding(10, 8, 10, 8),
            FlowDirection = WinForms.FlowDirection.LeftToRight,
            WrapContents = false
        };
        using var addButton = new WinForms.Button { Text = "Add", Width = 88, Height = 30 };
        using var renameButton = new WinForms.Button { Text = "Rename", Width = 88, Height = 30 };
        using var activeButton = new WinForms.Button { Text = "Enable/Disable", Width = 110, Height = 30 };
        using var deleteButton = new WinForms.Button { Text = "Delete", Width = 88, Height = 30 };
        using var closeButton = new WinForms.Button { Text = "Close", Width = 88, Height = 30 };
        buttonPanel.Controls.Add(addButton);
        buttonPanel.Controls.Add(renameButton);
        buttonPanel.Controls.Add(activeButton);
        buttonPanel.Controls.Add(deleteButton);
        buttonPanel.Controls.Add(closeButton);

        string? SelectedTagId() => grid.CurrentRow?.Tag as string;

        void RefreshRows(string? preferredId = null)
        {
            preferredId ??= SelectedTagId();
            var query = searchBox.Text.Trim();
            grid.Rows.Clear();

            foreach (var definition in catalog.Tags
                         .Where(x => query.Length == 0 || x.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(x => x.Active)
                         .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                var index = grid.Rows.Add(
                    definition.Name,
                    definition.Active ? "Active" : "Disabled",
                    TradeTagCatalogService.CountUsage(trades, definition.Id));
                grid.Rows[index].Tag = definition.Id;
                if (string.Equals(definition.Id, preferredId, StringComparison.Ordinal))
                    grid.Rows[index].Selected = true;
            }
        }

        addButton.Click += (_, _) =>
        {
            if (!TryPromptText(form, "Add Tag", "Tag name", string.Empty, out var name))
                return;

            if (!TradeTagCatalogService.TryAdd(catalog, name, out var definition, out var error))
            {
                WinForms.MessageBox.Show(form, error, "Add Tag", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
                return;
            }

            changed = true;
            RefreshRows(definition!.Id);
        };

        renameButton.Click += (_, _) =>
        {
            var id = SelectedTagId();
            var definition = TradeTagCatalogService.FindById(catalog, id);
            if (definition is null)
                return;

            if (!TryPromptText(form, "Rename Tag", "Tag name", definition.Name, out var name))
                return;

            if (!TradeTagCatalogService.TryRename(catalog, definition.Id, name, out var error))
            {
                WinForms.MessageBox.Show(form, error, "Rename Tag", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
                return;
            }

            changed = true;
            RefreshRows(definition.Id);
        };

        activeButton.Click += (_, _) =>
        {
            var id = SelectedTagId();
            var definition = TradeTagCatalogService.FindById(catalog, id);
            if (definition is null)
                return;

            if (!TradeTagCatalogService.SetActive(catalog, definition.Id, !definition.Active, out var error))
            {
                WinForms.MessageBox.Show(form, error, "Update Tag", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
                return;
            }

            changed = true;
            RefreshRows(definition.Id);
        };

        deleteButton.Click += (_, _) =>
        {
            var id = SelectedTagId();
            var definition = TradeTagCatalogService.FindById(catalog, id);
            if (definition is null)
                return;

            var usage = TradeTagCatalogService.CountUsage(trades, definition.Id);
            if (usage > 0)
            {
                var result = WinForms.MessageBox.Show(
                    form,
                    $"Tag '{definition.Name}' is used by {usage} trades.\n\nYes: permanently remove it from those trades.\nNo: disable it but keep history.\nCancel: do nothing.",
                    "Delete Tag",
                    WinForms.MessageBoxButtons.YesNoCancel,
                    WinForms.MessageBoxIcon.Warning);

                if (result == WinForms.DialogResult.Cancel)
                    return;

                if (result == WinForms.DialogResult.No)
                {
                    TradeTagCatalogService.SetActive(catalog, definition.Id, false, out _);
                    changed = true;
                    RefreshRows(definition.Id);
                    return;
                }
            }
            else
            {
                var result = WinForms.MessageBox.Show(
                    form,
                    $"Delete unused tag '{definition.Name}'?",
                    "Delete Tag",
                    WinForms.MessageBoxButtons.YesNo,
                    WinForms.MessageBoxIcon.Question);
                if (result != WinForms.DialogResult.Yes)
                    return;
            }

            if (TradeTagCatalogService.Remove(catalog, trades, definition.Id))
            {
                changed = true;
                RefreshRows();
            }
        };

        searchBox.TextChanged += (_, _) => RefreshRows();
        closeButton.Click += (_, _) => form.Close();

        form.Controls.Add(grid);
        form.Controls.Add(buttonPanel);
        form.Controls.Add(searchPanel);
        RefreshRows();
        form.ShowDialog();
        return changed;
    }

    private static bool TryPromptText(WinForms.IWin32Window owner, string title, string label, string initialValue, out string value)
    {
        value = initialValue;
        using var form = new WinForms.Form
        {
            Text = title,
            TopMost = true,
            StartPosition = WinForms.FormStartPosition.CenterParent,
            Width = 420,
            Height = 155,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = WinForms.FormBorderStyle.FixedDialog
        };
        using var labelControl = new WinForms.Label { Text = label, Left = 12, Top = 16, AutoSize = true };
        using var textBox = new WinForms.TextBox { Text = initialValue, Left = 12, Top = 40, Width = 378 };
        using var ok = new WinForms.Button { Text = "OK", DialogResult = WinForms.DialogResult.OK, Left = 214, Top = 76, Width = 84 };
        using var cancel = new WinForms.Button { Text = "Cancel", DialogResult = WinForms.DialogResult.Cancel, Left = 306, Top = 76, Width = 84 };

        form.Controls.Add(labelControl);
        form.Controls.Add(textBox);
        form.Controls.Add(ok);
        form.Controls.Add(cancel);
        form.AcceptButton = ok;
        form.CancelButton = cancel;

        if (form.ShowDialog(owner) != WinForms.DialogResult.OK)
            return false;

        value = textBox.Text.Trim();
        return true;
    }

    private static bool TryEditTradeContextDialog(
        ReplayTrade trade,
        TradeTagCatalog catalog,
        out MarketBias bias,
        out List<string> tagIds,
        out string note1,
        out string note2,
        out string note3)
    {
        bias = trade.Bias;
        tagIds = trade.TagIds?.ToList() ?? new List<string>();
        note1 = trade.Note1 ?? string.Empty;
        note2 = trade.Note2 ?? string.Empty;
        note3 = trade.Note3 ?? string.Empty;
        var selectedIds = tagIds.ToHashSet(StringComparer.Ordinal);

        using var form = new WinForms.Form
        {
            Text = "Replay Trade Context / Notes",
            TopMost = true,
            StartPosition = WinForms.FormStartPosition.CenterScreen,
            Width = 620,
            Height = 520,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = WinForms.FormBorderStyle.FixedDialog
        };

        using var layout = new WinForms.TableLayoutPanel
        {
            Dock = WinForms.DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 8,
            Padding = new WinForms.Padding(12)
        };
        layout.ColumnStyles.Add(new WinForms.ColumnStyle(WinForms.SizeType.Absolute, 92));
        layout.ColumnStyles.Add(new WinForms.ColumnStyle(WinForms.SizeType.Percent, 100));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.AutoSize));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Absolute, 38));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Absolute, 32));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Percent, 100));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Absolute, 34));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Absolute, 34));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Absolute, 34));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.AutoSize));

        using var summary = new WinForms.Label
        {
            Text = $"{trade.Side} {trade.Mode} {trade.Result} | E {FormatPrice(trade.EntryPrice)} TP {FormatPrice(trade.TargetPrice)} SL {FormatPrice(trade.StopPrice)}",
            AutoSize = true,
            Dock = WinForms.DockStyle.Fill
        };
        layout.Controls.Add(summary, 0, 0);
        layout.SetColumnSpan(summary, 2);

        using var biasLabel = new WinForms.Label
        {
            Text = "市场偏见",
            AutoSize = true,
            Dock = WinForms.DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        using var biasPanel = new WinForms.FlowLayoutPanel
        {
            Dock = WinForms.DockStyle.Fill,
            FlowDirection = WinForms.FlowDirection.LeftToRight,
            WrapContents = false
        };
        using var neutralBias = new WinForms.RadioButton { Text = "中性偏见", AutoSize = true, Checked = bias == MarketBias.NeutralBias };
        using var longBias = new WinForms.RadioButton { Text = "多头偏见", AutoSize = true, Checked = bias == MarketBias.LongBias };
        using var shortBias = new WinForms.RadioButton { Text = "空头偏见", AutoSize = true, Checked = bias == MarketBias.ShortBias };
        biasPanel.Controls.Add(neutralBias);
        biasPanel.Controls.Add(longBias);
        biasPanel.Controls.Add(shortBias);
        layout.Controls.Add(biasLabel, 0, 1);
        layout.Controls.Add(biasPanel, 1, 1);

        using var searchLabel = new WinForms.Label
        {
            Text = "搜索 Tag",
            AutoSize = true,
            Dock = WinForms.DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        using var searchBox = new WinForms.TextBox { Dock = WinForms.DockStyle.Fill };
        layout.Controls.Add(searchLabel, 0, 2);
        layout.Controls.Add(searchBox, 1, 2);

        using var tagsLabel = new WinForms.Label
        {
            Text = "Tags",
            AutoSize = true,
            Dock = WinForms.DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        using var tagsList = new WinForms.CheckedListBox
        {
            Dock = WinForms.DockStyle.Fill,
            CheckOnClick = true,
            IntegralHeight = false
        };
        layout.Controls.Add(tagsLabel, 0, 3);
        layout.Controls.Add(tagsList, 1, 3);

        var note1Box = AddNoteRow(layout, 4, "Note 1", note1);
        var note2Box = AddNoteRow(layout, 5, "Note 2", note2);
        var note3Box = AddNoteRow(layout, 6, "Note 3", note3);

        using var buttons = new WinForms.FlowLayoutPanel
        {
            FlowDirection = WinForms.FlowDirection.RightToLeft,
            Dock = WinForms.DockStyle.Fill,
            AutoSize = true
        };
        using var ok = new WinForms.Button { Text = "OK", DialogResult = WinForms.DialogResult.OK, Width = 80 };
        using var cancel = new WinForms.Button { Text = "Cancel", DialogResult = WinForms.DialogResult.Cancel, Width = 80 };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 0, 7);
        layout.SetColumnSpan(buttons, 2);

        var suppressTagEvents = false;
        void RefreshTagList()
        {
            suppressTagEvents = true;
            tagsList.Items.Clear();
            var query = searchBox.Text.Trim();
            foreach (var definition in catalog.Tags
                         .Where(x => x.Active || selectedIds.Contains(x.Id))
                         .Where(x => query.Length == 0 || x.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                         .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                var item = new TagSelectionItem
                {
                    Id = definition.Id,
                    Name = definition.Name,
                    Active = definition.Active
                };
                var index = tagsList.Items.Add(item);
                tagsList.SetItemChecked(index, selectedIds.Contains(item.Id));
            }
            suppressTagEvents = false;
        }

        tagsList.ItemCheck += (_, e) =>
        {
            if (suppressTagEvents || tagsList.Items[e.Index] is not TagSelectionItem item)
                return;

            if (e.NewValue == WinForms.CheckState.Checked)
                selectedIds.Add(item.Id);
            else
                selectedIds.Remove(item.Id);
        };
        searchBox.TextChanged += (_, _) => RefreshTagList();

        form.Controls.Add(layout);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        RefreshTagList();

        if (form.ShowDialog() != WinForms.DialogResult.OK)
            return false;

        bias = longBias.Checked
            ? MarketBias.LongBias
            : shortBias.Checked
                ? MarketBias.ShortBias
                : MarketBias.NeutralBias;
        tagIds = catalog.Tags
            .Where(x => selectedIds.Contains(x.Id))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Id)
            .ToList();
        note1 = note1Box.Text.Trim();
        note2 = note2Box.Text.Trim();
        note3 = note3Box.Text.Trim();
        return true;
    }

    private static WinForms.TextBox AddNoteRow(WinForms.TableLayoutPanel layout, int row, string label, string value)
    {
        var labelControl = new WinForms.Label
        {
            Text = label,
            AutoSize = true,
            Dock = WinForms.DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var textBox = new WinForms.TextBox
        {
            Text = value,
            Multiline = false,
            ScrollBars = WinForms.ScrollBars.None,
            Dock = WinForms.DockStyle.Fill
        };

        layout.Controls.Add(labelControl, 0, row);
        layout.Controls.Add(textBox, 1, row);
        return textBox;
    }

    private bool DeleteSelectedTrade()
    {
        if (string.IsNullOrEmpty(_selectedTradeId))
            return false;

        var deleted = false;
        lock (StoreSync)
        {
            var state = LoadStateNoLock();
            deleted = state.Trades.RemoveAll(x => x.Id == _selectedTradeId) > 0;
            if (!deleted && _selectedTradeId.StartsWith("signal:", StringComparison.Ordinal))
            {
                var signalId = _selectedTradeId["signal:".Length..];
                deleted = state.Signals.RemoveAll(x => x.SignalId == signalId) > 0;
            }

            SaveStateNoLock(state);
        }

        if (deleted)
            _lastMessage = "Deleted selected item";

        _pendingExitBarTradeId = null;
        _selectedTradeId = null;
        return deleted;
    }

    private void ClearInstrumentTrades()
    {
        lock (StoreSync)
        {
            var state = LoadStateNoLock();
            var instrument = InstrumentKey();
            var timeFrame = CurrentTimeFrame();
            state.Trades.RemoveAll(x => x.Instrument == instrument && x.TimeFrame == timeFrame);
            state.Signals.RemoveAll(x => SignalSymbolMatches(x.Symbol, instrument) && x.TimeFrame == timeFrame);
            SaveStateNoLock(state);
        }

        _pendingLimit = null;
        _pendingManualTarget = null;
        _pendingExitBarTradeId = null;
        CancelPendingSmartImport();
        _selectedTradeId = null;
        _lastMessage = "Cleared instrument trades and signals";
    }

    private List<ReplayTrade> LoadTradesForInstrument()
    {
        lock (StoreSync)
        {
            var instrument = InstrumentKey();
            var timeFrame = CurrentTimeFrame();
            return LoadStateNoLock().Trades
                .Where(x => x.Instrument == instrument && x.TimeFrame == timeFrame)
                .OrderBy(x => x.SignalTime)
                .ToList();
        }
    }

    private List<SignalOrder> LoadSignalsForInstrument()
    {
        lock (StoreSync)
        {
            var instrument = InstrumentKey();
            var timeFrame = CurrentTimeFrame();
            return LoadStateNoLock().Signals
                .Where(x => SignalSymbolMatches(x.Symbol, instrument) && x.TimeFrame == timeFrame)
                .OrderBy(x => x.OrderTime)
                .ToList();
        }
    }

    private ReplayTrade BuildSignalPreviewTrade(SignalOrder signal)
    {
        var riskPoints = Math.Abs(signal.EntryPrice - signal.StopPrice);
        var rewardRiskRatio = riskPoints <= 0
            ? 0
            : RoundDisplay(Math.Abs(signal.TargetPrice - signal.EntryPrice) / riskPoints);
        var trade = new ReplayTrade
        {
            Id = $"signal:{signal.SignalId}",
            Instrument = signal.Symbol,
            TimeFrame = signal.TimeFrame,
            Side = signal.Side,
            Mode = EntryMode.Limit,
            Result = TradeResult.Open,
            SignalTime = signal.OrderTime,
            SignalBar = ResolveBar(signal.OrderTime),
            EntryPrice = signal.EntryPrice,
            StopPrice = signal.StopPrice,
            TargetPrice = signal.TargetPrice,
            Lots = Lots,
            PointValue = PointValue,
            RiskPoints = riskPoints,
            RewardRiskRatio = signal.TargetR ?? rewardRiskRatio,
            TargetMode = TargetMode.ManualTarget,
            TimeZone = string.IsNullOrWhiteSpace(TimeZoneLabel) ? "UTC+8" : TimeZoneLabel.Trim(),
            CreatedAt = signal.SignalTime,
            Tags = BuildSignalTags(signal),
            Note1 = $"signal {signal.SignalId}",
            Note2 = BuildSignalAuditLine(signal),
            Note3 = BuildSignalNote(signal)
        };

        EvaluateTrade(trade, ResolveBar(signal.OrderTime), signal.ExpireTime);
        return trade;
    }

    private SignalOrder BuildSignalExportRecord(SignalOrder signal)
    {
        var trade = BuildSignalPreviewTrade(signal);
        var comparison = CompareSignalResult(signal, trade);
        return CloneSignal(signal, trade, comparison);
    }

    private SignalResultComparison CompareSignalResult(SignalOrder signal, ReplayTrade trade)
    {
        var expectedStatus = NormalizeSignalStatus(signal.Status);
        if (string.IsNullOrWhiteSpace(expectedStatus))
            return new SignalResultComparison("no_expected", string.Empty);

        var atasStatus = SignalStatus(trade.Result);
        var reasons = new List<string>();
        if (!string.Equals(expectedStatus, atasStatus, StringComparison.OrdinalIgnoreCase))
            reasons.Add($"status expected {expectedStatus} actual {atasStatus}");

        if (signal.ExpectedExitPrice.HasValue && trade.ExitPrice.HasValue && signal.ExpectedExitPrice.Value != trade.ExitPrice.Value)
            reasons.Add($"exit_price expected {FormatPrice(signal.ExpectedExitPrice.Value)} actual {FormatPrice(trade.ExitPrice.Value)}");

        if (signal.ExpectedEntryTime.HasValue && trade.EntryTime.HasValue && signal.ExpectedEntryTime.Value != trade.EntryTime.Value)
        {
            reasons.Add($"entry_time expected {FormatAuditTime(signal.ExpectedEntryTime.Value)} actual {FormatAuditTime(trade.EntryTime.Value)}");
            if (HasDirectionalEntryTouchParam(signal.Params))
                reasons.Add("entry_touch_rule_diff expected directional_touch actual independent_auto_touch");
        }

        if (signal.ExpectedExitTime.HasValue && trade.ExitTime.HasValue && signal.ExpectedExitTime.Value != trade.ExitTime.Value)
            reasons.Add($"exit_time expected {FormatAuditTime(signal.ExpectedExitTime.Value)} actual {FormatAuditTime(trade.ExitTime.Value)}");

        return reasons.Count == 0
            ? new SignalResultComparison("match", string.Empty)
            : new SignalResultComparison("mismatch", string.Join("; ", reasons));
    }

    private SignalOrder CloneSignal(SignalOrder signal, ReplayTrade trade, SignalResultComparison comparison)
    {
        var tick = InstrumentTickSize();
        var pricePnl = trade.ExitPrice.HasValue
            ? RoundDisplay((trade.ExitPrice.Value - trade.EntryPrice) * Direction(trade.Side))
            : (decimal?)null;
        var atasPnlTicks = pricePnl.HasValue && tick > 0
            ? RoundDisplay(pricePnl.Value / tick)
            : (decimal?)null;

        return new SignalOrder
        {
            SignalId = signal.SignalId,
            SchemaVersion = signal.SchemaVersion,
            RecordType = signal.RecordType,
            Symbol = signal.Symbol,
            TimeFrame = signal.TimeFrame,
            Candidate = signal.Candidate,
            TimePolicy = signal.TimePolicy,
            Split = signal.Split,
            Side = signal.Side,
            Direction = signal.Direction,
            SignalTime = signal.SignalTime,
            SignalTimeUtc = signal.SignalTimeUtc,
            OrderTime = signal.OrderTime,
            OrderTimeUtc = signal.OrderTimeUtc,
            EntryPrice = signal.EntryPrice,
            StopPrice = signal.StopPrice,
            TargetPrice = signal.TargetPrice,
            ExpireTime = signal.ExpireTime,
            ExpireTimeUtc = signal.ExpireTimeUtc,
            SignalValidForExecution = signal.SignalValidForExecution,
            Status = signal.Status,
            ExpectedEntryTime = signal.ExpectedEntryTime,
            ExpectedEntryTimeUtc = signal.ExpectedEntryTimeUtc,
            ExpectedExitTime = signal.ExpectedExitTime,
            ExpectedExitTimeUtc = signal.ExpectedExitTimeUtc,
            ExpectedExitReason = signal.ExpectedExitReason,
            ExpectedExitPrice = signal.ExpectedExitPrice,
            ExpectedPnlTicks = signal.ExpectedPnlTicks,
            PnlMoney = trade.ExitPrice.HasValue ? trade.PnlMoney : null,
            ExpectedRMultiple = signal.ExpectedRMultiple,
            AtasStatus = SignalStatus(trade.Result),
            AtasEntryTime = trade.EntryTime,
            AtasExitTime = trade.ExitTime,
            AtasExitReason = SignalExitReason(trade.Result),
            AtasExitPrice = trade.ExitPrice,
            AtasPnlTicks = atasPnlTicks,
            AtasRMultiple = trade.RMultiple,
            AtasPnlMoney = trade.ExitPrice.HasValue ? trade.PnlMoney : null,
            ResultMatch = comparison.ResultMatch,
            MismatchReason = comparison.MismatchReason,
            RiskTicks = signal.RiskTicks,
            TargetR = signal.TargetR,
            ZoneId = signal.ZoneId,
            ZoneTime = signal.ZoneTime,
            ZoneTimeUtc = signal.ZoneTimeUtc,
            StopZoneId = signal.StopZoneId,
            DominantSide = signal.DominantSide,
            DominantSize = signal.DominantSize,
            TotalSize = signal.TotalSize,
            OrderToEntryMinutes = signal.OrderToEntryMinutes,
            SameBarEntry = signal.SameBarEntry,
            StrategyName = signal.StrategyName,
            Params = signal.Params,
            NoteTimeZone = signal.NoteTimeZone,
            Note = signal.Note
        };
    }

    private static List<string> BuildSignalTags(SignalOrder signal)
    {
        var tags = new List<string> { "signal" };
        if (!string.IsNullOrWhiteSpace(signal.StrategyName))
            tags.Add(signal.StrategyName.Trim());
        if (!string.IsNullOrWhiteSpace(signal.Status))
            tags.Add(signal.Status.Trim());
        if (!string.IsNullOrWhiteSpace(signal.Split))
            tags.Add(signal.Split.Trim());

        return TradeTags.Normalize(tags);
    }

    private static string BuildSignalAuditLine(SignalOrder signal)
    {
        var signalTime = signal.SignalTimeUtc ?? signal.SignalTime;
        var orderTime = signal.OrderTimeUtc ?? signal.OrderTime;
        return $"signal {FormatAuditTime(signalTime)} | order {FormatAuditTime(orderTime)}";
    }

    private static string BuildSignalNote(SignalOrder signal)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(signal.SchemaVersion))
            parts.Add(signal.SchemaVersion.Trim());
        if (!string.IsNullOrWhiteSpace(signal.Candidate))
            parts.Add(signal.Candidate.Trim());
        if (!string.IsNullOrWhiteSpace(signal.TimePolicy))
            parts.Add(signal.TimePolicy.Trim());
        if (!string.IsNullOrWhiteSpace(signal.ExpectedExitReason))
            parts.Add($"exit {signal.ExpectedExitReason.Trim()}");
        if (signal.ExpectedEntryTimeUtc.HasValue)
            parts.Add($"entry {FormatAuditTime(signal.ExpectedEntryTimeUtc.Value)}");
        if (signal.ExpectedExitTimeUtc.HasValue)
            parts.Add($"exit_time {FormatAuditTime(signal.ExpectedExitTimeUtc.Value)}");
        if (signal.ExpectedPnlTicks.HasValue)
            parts.Add($"pnl_ticks {signal.ExpectedPnlTicks.Value:0.########}");
        if (signal.ExpectedRMultiple.HasValue)
            parts.Add($"R {signal.ExpectedRMultiple.Value:0.########}");
        if (signal.RiskTicks.HasValue)
            parts.Add($"risk_ticks {signal.RiskTicks.Value:0.########}");
        if (!string.IsNullOrWhiteSpace(signal.ZoneId))
            parts.Add($"zone {signal.ZoneId.Trim()}");
        if (!string.IsNullOrWhiteSpace(signal.StopZoneId))
            parts.Add($"stop_zone {signal.StopZoneId.Trim()}");
        if (signal.OrderToEntryMinutes.HasValue)
            parts.Add($"order_to_entry {signal.OrderToEntryMinutes.Value}m");
        if (signal.SameBarEntry.HasValue)
            parts.Add($"same_bar {signal.SameBarEntry.Value.ToString().ToLowerInvariant()}");
        if (!string.IsNullOrWhiteSpace(signal.Params))
            parts.Add($"params {signal.Params.Trim()}");
        if (signal.ExpireTimeUtc.HasValue)
            parts.Add($"expire {FormatAuditTime(signal.ExpireTimeUtc.Value)}");
        if (!string.IsNullOrWhiteSpace(signal.Note))
            parts.Add(signal.Note.Trim());

        return string.Join(" | ", parts);
    }

    private static bool HasDirectionalEntryTouchParam(string paramsText)
    {
        return !string.IsNullOrWhiteSpace(paramsText)
            && paramsText.Contains("entry_touch_mode", StringComparison.OrdinalIgnoreCase)
            && paramsText.Contains("directional", StringComparison.OrdinalIgnoreCase);
    }

    private static TradeResult SignalResult(SignalOrder signal)
    {
        return signal.Status.Trim().ToLowerInvariant() switch
        {
            "win" => TradeResult.Win,
            "loss" => TradeResult.Loss,
            "no_fill" or "nofill" or "expired" or "cancelled" => TradeResult.NoFill,
            _ => TradeResult.Open
        };
    }

    private static string SignalStatus(TradeResult result)
    {
        return result switch
        {
            TradeResult.Win => "win",
            TradeResult.Loss => "loss",
            TradeResult.NoFill => "no_fill",
            _ => "open"
        };
    }

    private static string NormalizeSignalStatus(string value)
    {
        return value.Trim().ToLowerInvariant() switch
        {
            "win" => "win",
            "loss" => "loss",
            "no_fill" or "nofill" or "expired" or "cancelled" => "no_fill",
            "open" => "open",
            _ => string.Empty
        };
    }

    private static string SignalExitReason(TradeResult result)
    {
        return result switch
        {
            TradeResult.Win => "target",
            TradeResult.Loss => "stop",
            TradeResult.NoFill => "no_fill",
            _ => "open"
        };
    }

    private StoreState LoadStateNoLock()
    {
        var tradeStore = new ReplayTradeStore(StorePath());
        var state = tradeStore.Load();
        var catalogStore = new TradeTagCatalogStore(TagCatalogPath());
        var catalog = catalogStore.Load();

        if (TradeTagCatalogService.MigrateLegacyTags(catalog, state.Trades))
        {
            tradeStore.Save(state);
            catalogStore.Save(catalog);
        }

        return state;
    }

    private void SaveStateNoLock(StoreState state)
    {
        new ReplayTradeStore(StorePath()).Save(state);
    }

    private TradeTagCatalog LoadTagCatalogNoLock()
    {
        return new TradeTagCatalogStore(TagCatalogPath()).Load();
    }

    private void SaveTagCatalogNoLock(TradeTagCatalog catalog)
    {
        new TradeTagCatalogStore(TagCatalogPath()).Save(catalog);
    }

    private static HashSet<string> ResolveTagFilterIds(TradeTagCatalog catalog, IEnumerable<string> tagNames)
    {
        return tagNames
            .Select(name => TradeTagCatalogService.FindByName(catalog, name)?.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private void ExportCsv()
    {
        var filterTags = TradeTags.Parse(ExportTagFilter);
        List<ReplayTrade> trades;
        lock (StoreSync)
        {
            var instrument = InstrumentKey();
            var timeFrame = CurrentTimeFrame();
            var state = LoadStateNoLock();
            var catalog = LoadTagCatalogNoLock();
            var filterTagIds = ResolveTagFilterIds(catalog, filterTags);
            trades = state.Trades
                .Where(x => x.Instrument == instrument && x.TimeFrame == timeFrame)
                .Where(x => filterTags.Count == 0 || x.TagIds.Any(filterTagIds.Contains))
                .OrderBy(x => x.SignalTime)
                .ToList();
        }

        try
        {
            var path = ExportPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, BuildCsv(trades), new UTF8Encoding(true));
            var filterLabel = filterTags.Count == 0 ? string.Empty : $" matching tags [{TradeTags.Format(filterTags)}]";
            _lastMessage = $"Exported {trades.Count}{filterLabel} trades: {path}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"Export failed: {ex.Message}";
        }
    }

    private void ExportAtasExcel()
    {
        var filterTags = TradeTags.Parse(ExportTagFilter);
        List<ReplayTrade> trades;
        lock (StoreSync)
        {
            var instrument = InstrumentKey();
            var timeFrame = CurrentTimeFrame();
            var state = LoadStateNoLock();
            var catalog = LoadTagCatalogNoLock();
            var filterTagIds = ResolveTagFilterIds(catalog, filterTags);
            trades = state.Trades
                .Where(x => x.Instrument == instrument && x.TimeFrame == timeFrame)
                .Where(x => filterTags.Count == 0 || x.TagIds.Any(filterTagIds.Contains))
                .Where(IsCompletedAtasTrade)
                .OrderBy(x => x.EntryTime ?? x.SignalTime)
                .ToList();
        }

        if (trades.Count == 0)
        {
            var emptyFilterLabel = filterTags.Count == 0 ? string.Empty : $" matching tags [{TradeTags.Format(filterTags)}]";
            _lastMessage = $"ATAS export failed: no completed trades{emptyFilterLabel}";
            return;
        }

        try
        {
            var path = AtasExportPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WriteAtasWorkbook(path, trades);
            var filterLabel = filterTags.Count == 0 ? string.Empty : $" matching tags [{TradeTags.Format(filterTags)}]";
            _lastMessage = $"Exported ATAS Excel {trades.Count}{filterLabel} trades: {path}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"ATAS export failed: {ex.Message}";
        }
    }

    private void ExportSignalCsv()
    {
        var signals = LoadSignalsForInstrument();
        if (signals.Count == 0)
        {
            _lastMessage = "Signal CSV export failed: no signals";
            return;
        }

        try
        {
            var path = SignalExportPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, SignalOrderCsv.Build(signals.Select(BuildSignalExportRecord)), new UTF8Encoding(true));
            _lastMessage = $"Exported Signal CSV {signals.Count} signals: {path}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"Signal CSV export failed: {ex.Message}";
        }
    }

    private void ExportSignalAtasExcel()
    {
        var signals = LoadSignalsForInstrument();
        var trades = signals
            .Select(BuildSignalPreviewTrade)
            .Where(IsCompletedAtasTrade)
            .OrderBy(x => x.EntryTime ?? x.SignalTime)
            .ToList();

        if (trades.Count == 0)
        {
            _lastMessage = "Signal ATAS export failed: no completed signals";
            return;
        }

        try
        {
            var path = SignalAtasExportPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WriteAtasWorkbook(path, trades);
            _lastMessage = $"Exported Signal ATAS {trades.Count} signals: {path}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"Signal ATAS export failed: {ex.Message}";
        }
    }

    private static bool IsCompletedAtasTrade(ReplayTrade trade)
    {
        return trade.Result is TradeResult.Win or TradeResult.Loss &&
               trade.EntryTime.HasValue &&
               trade.ExitTime.HasValue &&
               trade.ExitPrice.HasValue;
    }

    private void WriteAtasWorkbook(string path, IReadOnlyList<ReplayTrade> trades)
    {
        AtasWorkbookExporter.Write(path, trades, EffectiveAtasExportSymbol(), InstrumentTickSize());
    }

    private void ImportCsv()
    {
        try
        {
            var importPath = BrowseImportCsvPath();
            if (string.IsNullOrWhiteSpace(importPath))
                return;

            CancelPendingSmartImport();

            var importedTrades = ReadReplayTradesFromCsv(importPath);
            if (importedTrades.Count == 0)
            {
                _lastMessage = "Import failed: no replay trades found";
                return;
            }

            var instrument = InstrumentKey();
            var timeFrame = CurrentTimeFrame();
            var badInstrument = importedTrades.FirstOrDefault(x => !string.Equals(x.Instrument, instrument, StringComparison.Ordinal));
            if (badInstrument is not null)
            {
                _lastMessage = $"Import failed: instrument mismatch. File={badInstrument.Instrument}, Chart={instrument}";
                return;
            }

            var badTimeFrame = importedTrades.FirstOrDefault(x => !string.Equals(x.TimeFrame, timeFrame, StringComparison.Ordinal));
            if (badTimeFrame is not null)
            {
                _lastMessage = $"Import failed: timeframe mismatch. File={badTimeFrame.TimeFrame}, Chart={timeFrame}";
                return;
            }

            ReplaceTradesFromImport(importedTrades, instrument, timeFrame, "Imported");
        }
        catch (Exception ex)
        {
            _lastMessage = $"Import failed: {ex.Message}";
        }
    }

    private void SmartImportCsv()
    {
        try
        {
            var importPath = BrowseImportCsvPath();
            if (string.IsNullOrWhiteSpace(importPath))
                return;

            CancelPendingSmartImport();

            var importedTrades = ReadReplayTradesFromCsv(importPath);
            if (!ReplayTradeSmartImportPlan.TryCreate(
                    importedTrades,
                    daysBefore: 7,
                    daysAfter: 2,
                    out var plan,
                    out var planError) ||
                plan is null)
            {
                _lastMessage = $"Smart Import failed: {planError}";
                return;
            }

            var chartInstrument = InstrumentKey();
            if (!string.Equals(plan.Instrument, chartInstrument, StringComparison.Ordinal))
            {
                _lastMessage = $"Smart Import failed: instrument mismatch. File={plan.Instrument}, Chart={chartInstrument}";
                return;
            }

            var pendingId = Guid.NewGuid().ToString("N");
            _pendingSmartImport = new PendingSmartImport
            {
                Request = new ReplayTradeSmartImportRequest
                {
                    Id = pendingId,
                    Path = importPath,
                    Trades = importedTrades,
                    Plan = plan,
                    CreatedAtUtc = DateTime.UtcNow
                },
                MinimumCalculationGeneration = _calculationGeneration + 1,
                AllowCurrentContextAfterUtc = DateTime.UtcNow.AddSeconds(15)
            };

            if (!PersistPendingSmartImport(_pendingSmartImport, out var persistError))
            {
                _pendingSmartImport = null;
                _lastMessage = $"Smart Import failed: cannot save pending task. {persistError}";
                return;
            }

            var automated = AtasChartAutomation.TryApplyTimeFrameAndDateRange(
                ChartInfo,
                plan.TimeFrame,
                plan.LoadStartDate,
                plan.LoadEndDate,
                error => HandleSmartImportAutomationCompletion(pendingId, error),
                out var automationMessage);
            if (!automated && _pendingSmartImport is not null)
            {
                _pendingSmartImport.MinimumCalculationGeneration = _calculationGeneration;
                _pendingSmartImport.AllowCurrentContextAfterUtc = DateTime.MinValue;
                TryCompletePendingSmartImport();
                if (_pendingSmartImport is null)
                    return;
            }

            if (_pendingSmartImport is null || _pendingSmartImport.AutomationCompleted)
                return;

            _lastMessage = automated
                ? $"Smart Import pending | {automationMessage}"
                : $"Smart pending: switch {plan.TimeFrame}, load {plan.LoadStartDate:yyyy-MM-dd}..{plan.LoadEndDate:yyyy-MM-dd}. {automationMessage}";
        }
        catch (Exception ex)
        {
            var pending = _pendingSmartImport;
            if (pending is null)
            {
                _lastMessage = $"Smart Import failed: {ex.Message}";
                return;
            }

            pending.MinimumCalculationGeneration = _calculationGeneration;
            pending.AllowCurrentContextAfterUtc = DateTime.MinValue;
            _lastMessage = $"Smart auto switch failed: {RootExceptionMessage(ex)} | Pending task retained";
            TryCompletePendingSmartImport();
        }
    }

    private void HandleSmartImportAutomationCompletion(string pendingId, Exception? error)
    {
        var pending = _pendingSmartImport;
        if (pending is null || !string.Equals(pending.Id, pendingId, StringComparison.Ordinal))
            return;

        pending.AutomationCompleted = true;
        if (error is not null)
        {
            pending.MinimumCalculationGeneration = _calculationGeneration;
            pending.AllowCurrentContextAfterUtc = DateTime.MinValue;
            _lastMessage = $"Smart auto switch failed: {RootExceptionMessage(error)} | Switch {pending.Plan.TimeFrame} {pending.Plan.LoadStartDate:yyyy-MM-dd}..{pending.Plan.LoadEndDate:yyyy-MM-dd}";
            TryCompletePendingSmartImport();
            return;
        }

        TryCompletePendingSmartImport();
    }

    private static string RootExceptionMessage(Exception error)
    {
        while (error.InnerException is not null)
            error = error.InnerException;

        return error.Message;
    }

    private void TryCompletePendingSmartImport()
    {
        var pending = _pendingSmartImport;
        if (pending is null ||
            (_calculationGeneration < pending.MinimumCalculationGeneration &&
             DateTime.UtcNow < pending.AllowCurrentContextAfterUtc) ||
            !SmartImportChartIsReady(pending.Plan))
        {
            return;
        }

        CompletePendingSmartImport(pending);
    }

    private void CompletePendingSmartImport(PendingSmartImport pending)
    {
        bool claimed;
        try
        {
            claimed = TryClaimPendingSmartImport(pending.Id);
        }
        catch (Exception ex)
        {
            _lastMessage = $"Smart Import pending: cannot claim task. {RootExceptionMessage(ex)}";
            return;
        }

        if (!claimed)
        {
            if (string.Equals(_pendingSmartImport?.Id, pending.Id, StringComparison.Ordinal))
                _pendingSmartImport = null;

            return;
        }

        if (ReplaceTradesFromImport(
                pending.Trades,
                pending.Plan.Instrument,
                pending.Plan.TimeFrame,
                $"Smart imported {Path.GetFileName(pending.Path)}"))
        {
            if (string.Equals(_pendingSmartImport?.Id, pending.Id, StringComparison.Ordinal))
                _pendingSmartImport = null;

            return;
        }

        pending.MinimumCalculationGeneration = _calculationGeneration + 1;
        pending.AllowCurrentContextAfterUtc = DateTime.UtcNow.AddSeconds(15);
        _pendingSmartImport = pending;
        if (!PersistPendingSmartImport(pending, out var persistError))
            _lastMessage = $"{_lastMessage} Pending retry could not be saved: {persistError}";
    }

    private void TryRestorePendingSmartImport()
    {
        if (_pendingSmartImportRestoreAttempted)
            return;

        _pendingSmartImportRestoreAttempted = true;
        ReplayTradeSmartImportRequest? request;
        try
        {
            lock (StoreSync)
            {
                var store = new ReplayTradeSmartImportStore(SmartImportPendingPath());
                request = store.Load();
                if (request is not null &&
                    (request.CreatedAtUtc == default || request.CreatedAtUtc < DateTime.UtcNow.AddDays(-1)))
                {
                    store.Delete();
                    request = null;
                }
            }
        }
        catch (Exception ex)
        {
            _lastMessage = $"Smart Import restore failed: {RootExceptionMessage(ex)}";
            return;
        }

        if (request is null ||
            string.IsNullOrWhiteSpace(request.Id) ||
            request.Trades.Count == 0 ||
            !string.Equals(InstrumentKey(), request.Plan.Instrument, StringComparison.Ordinal))
        {
            return;
        }

        _pendingSmartImport = new PendingSmartImport
        {
            Request = request,
            MinimumCalculationGeneration = _calculationGeneration,
            AllowCurrentContextAfterUtc = DateTime.MinValue,
            AutomationCompleted = true
        };
        _lastMessage = $"Smart Import restored | waiting for {request.Plan.TimeFrame} {request.Plan.LoadStartDate:yyyy-MM-dd}..{request.Plan.LoadEndDate:yyyy-MM-dd}";
    }

    private bool PersistPendingSmartImport(PendingSmartImport pending, out string error)
    {
        try
        {
            lock (StoreSync)
                new ReplayTradeSmartImportStore(SmartImportPendingPath()).Save(pending.Request);

            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = RootExceptionMessage(ex);
            return false;
        }
    }

    private bool TryClaimPendingSmartImport(string pendingId)
    {
        lock (StoreSync)
        {
            var store = new ReplayTradeSmartImportStore(SmartImportPendingPath());
            var request = store.Load();
            if (request is null || !string.Equals(request.Id, pendingId, StringComparison.Ordinal))
                return false;

            store.Delete();
            return true;
        }
    }

    private void CancelPendingSmartImport()
    {
        _pendingSmartImport = null;
        try
        {
            lock (StoreSync)
                new ReplayTradeSmartImportStore(SmartImportPendingPath()).Delete();
        }
        catch
        {
            // Cancellation is best-effort; a stale task expires after one day.
        }
    }

    private bool SmartImportChartIsReady(ReplayTradeSmartImportPlan plan)
    {
        if (!string.Equals(InstrumentKey(), plan.Instrument, StringComparison.Ordinal) ||
            !string.Equals(CurrentTimeFrame(), plan.TimeFrame, StringComparison.Ordinal) ||
            _barsByTime.Count == 0)
        {
            return false;
        }

        var firstDate = _barsByTime.Min(x => x.Time).Date;
        var lastDate = _barsByTime.Max(x => x.Time).Date;
        return firstDate <= plan.RequiredStartTime.Date && lastDate >= plan.RequiredEndTime.Date;
    }

    private bool ReplaceTradesFromImport(
        IReadOnlyList<ReplayTrade> importedTrades,
        string instrument,
        string timeFrame,
        string successPrefix)
    {
        List<ReplayTrade> existingTrades;
        lock (StoreSync)
        {
            existingTrades = LoadStateNoLock().Trades
                .Where(x => x.Instrument == instrument && x.TimeFrame == timeFrame)
                .OrderBy(x => x.SignalTime)
                .ToList();
        }

        string? backupPath = null;
        if (existingTrades.Count > 0 && !TryBackupBeforeImport(existingTrades, out backupPath, out var backupError))
        {
            _lastMessage = $"Import failed: set export directory. {backupError}";
            return false;
        }

        lock (StoreSync)
        {
            var state = LoadStateNoLock();
            var catalog = LoadTagCatalogNoLock();
            foreach (var trade in importedTrades)
                TradeTagCatalogService.MapImportedTags(catalog, trade);

            state.Trades.RemoveAll(x => x.Instrument == instrument && x.TimeFrame == timeFrame);
            state.Trades.AddRange(importedTrades.OrderBy(x => x.SignalTime));
            SaveTagCatalogNoLock(catalog);
            SaveStateNoLock(state);
        }

        _pendingLimit = null;
        _pendingManualTarget = null;
        _selectedTradeId = null;
        _lastMessage = backupPath is null
            ? $"{successPrefix}: {importedTrades.Count} trades"
            : $"{successPrefix}: {importedTrades.Count} trades. Backup: {backupPath}";
        return true;
    }

    private void ImportReferenceCsv()
    {
        try
        {
            var importPath = BrowseReferenceCsvPath();
            if (string.IsNullOrWhiteSpace(importPath))
                return;

            var importedTrades = ReadReplayTradesFromCsv(importPath);
            if (importedTrades.Count == 0)
            {
                _lastMessage = "Ref failed: no replay trades found";
                return;
            }

            var instrument = InstrumentKey();
            var timeFrame = CurrentTimeFrame();
            var badInstrument = importedTrades.FirstOrDefault(x => !string.Equals(x.Instrument, instrument, StringComparison.Ordinal));
            if (badInstrument is not null)
            {
                _lastMessage = $"Ref failed: instrument mismatch. File={badInstrument.Instrument}, Chart={instrument}";
                return;
            }

            var badTimeFrame = importedTrades.FirstOrDefault(x => !string.Equals(x.TimeFrame, timeFrame, StringComparison.Ordinal));
            if (badTimeFrame is not null)
            {
                _lastMessage = $"Ref failed: timeframe mismatch. File={badTimeFrame.TimeFrame}, Chart={timeFrame}";
                return;
            }

            _referenceTrades.Clear();
            _referenceTrades.AddRange(importedTrades.OrderBy(x => x.SignalTime));
            _referenceCsvPath = importPath;
            _showReferenceTrades = true;
            _lastMessage = $"Loaded Ref {_referenceTrades.Count} trades: {Path.GetFileName(importPath)}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"Ref failed: {ex.Message}";
        }
    }

    private void ToggleReferenceTrades()
    {
        if (_referenceTrades.Count == 0)
        {
            ImportReferenceCsv();
            return;
        }

        _showReferenceTrades = !_showReferenceTrades;
        _lastMessage = _showReferenceTrades
            ? $"Ref shown: {_referenceTrades.Count} trades"
            : "Ref hidden";
    }

    private void ToggleCurrentTrades()
    {
        _showCurrentTrades = !_showCurrentTrades;
        var tradeCount = LoadTradesForInstrument().Count;

        if (!_showCurrentTrades)
        {
            _selectedTradeId = null;
            _pendingExitBarTradeId = null;
        }

        _lastMessage = _showCurrentTrades
            ? $"Current trades shown: {tradeCount}"
            : $"Current trades hidden: {tradeCount}";
    }

    private void ClearReferenceTrades()
    {
        _referenceTrades.Clear();
        _referenceCsvPath = string.Empty;
        _showReferenceTrades = true;
        _showReferenceStatisticsPanel = false;
        _lastMessage = "Ref cleared";
    }

    private void ImportSignalCsv()
    {
        try
        {
            var importPath = BrowseSignalCsvPath();
            if (string.IsNullOrWhiteSpace(importPath))
                return;

            SignalCsvPath = importPath;
            ImportSignalCsvPath(importPath, isAutoLoad: false);
        }
        catch (Exception ex)
        {
            _lastMessage = $"Signal import failed: {ex.Message}";
        }
    }

    private void TryAutoLoadSignalCsv()
    {
        if (!AutoLoadSignalCsv)
            return;

        var path = NormalizePath(SignalCsvPath);
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            if (!File.Exists(path))
            {
                _lastMessage = $"Signal auto load waiting: {path}";
                return;
            }

            var lastWrite = File.GetLastWriteTimeUtc(path);
            if (string.Equals(path, _lastSignalCsvPathLoaded, StringComparison.OrdinalIgnoreCase) &&
                _lastSignalCsvWriteTimeUtc == lastWrite)
            {
                return;
            }

            _lastSignalCsvPathLoaded = path;
            _lastSignalCsvWriteTimeUtc = lastWrite;
            ImportSignalCsvPath(path, isAutoLoad: true);
        }
        catch (Exception ex)
        {
            _lastMessage = $"Signal auto load failed: {ex.Message}";
        }
    }

    private void ImportSignalCsvPath(string path, bool isAutoLoad)
    {
        path = NormalizePath(path);
        var importedSignals = SignalOrderCsv.ReadFromFile(path);
        if (importedSignals.Count == 0)
        {
            _lastMessage = "Signal import failed: no signals found";
            return;
        }

        var instrument = InstrumentKey();
        var timeFrame = CurrentTimeFrame();
        var badInstrument = importedSignals.FirstOrDefault(x => !SignalSymbolMatches(x.Symbol, instrument));
        if (badInstrument is not null)
        {
            _lastMessage = $"Signal import failed: symbol mismatch. File={badInstrument.Symbol}, Chart={instrument}";
            return;
        }

        var badTimeFrame = importedSignals.FirstOrDefault(x => !string.Equals(x.TimeFrame, timeFrame, StringComparison.Ordinal));
        if (badTimeFrame is not null)
        {
            _lastMessage = $"Signal import failed: timeframe mismatch. File={badTimeFrame.TimeFrame}, Chart={timeFrame}";
            return;
        }

        var offTickCount = importedSignals.Count(x =>
            !IsOnTick(x.EntryPrice) ||
            !IsOnTick(x.StopPrice) ||
            !IsOnTick(x.TargetPrice));

        foreach (var signal in importedSignals)
            RoundSignalPricesUpToTick(signal);

        lock (StoreSync)
        {
            var state = LoadStateNoLock();
            state.Signals.RemoveAll(x => SignalSymbolMatches(x.Symbol, instrument) && x.TimeFrame == timeFrame);
            state.Signals.AddRange(importedSignals.OrderBy(x => x.OrderTime));
            SaveStateNoLock(state);
        }

        _pendingLimit = null;
        _pendingManualTarget = null;
        _selectedTradeId = null;
        var prefix = isAutoLoad ? "Auto loaded" : "Imported";
        var tickMessage = offTickCount == 0
            ? string.Empty
            : $" ({offTickCount} rounded up to tick {InstrumentTickSize():0.########})";
        _lastMessage = $"{prefix} {importedSignals.Count} signals{tickMessage}: {ToExportPath(path)}";
    }

    private string? BrowseSignalCsvPath()
    {
        using var owner = new WinForms.Form
        {
            TopMost = true,
            ShowInTaskbar = false,
            StartPosition = WinForms.FormStartPosition.CenterScreen,
            Width = 1,
            Height = 1,
            Opacity = 0
        };

        using var dialog = new WinForms.OpenFileDialog
        {
            Title = "Import signal order CSV",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = ExistingDirectoryOrDesktop(string.IsNullOrWhiteSpace(SignalCsvPath) ? ExportRoot() : NormalizePath(SignalCsvPath))
        };

        owner.Show();
        return dialog.ShowDialog(owner) == WinForms.DialogResult.OK
            ? dialog.FileName
            : null;
    }

    private string? BrowseImportCsvPath()
    {
        using var owner = new WinForms.Form
        {
            TopMost = true,
            ShowInTaskbar = false,
            StartPosition = WinForms.FormStartPosition.CenterScreen,
            Width = 1,
            Height = 1,
            Opacity = 0
        };

        using var dialog = new WinForms.OpenFileDialog
        {
            Title = "Import replay trades CSV",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = ExistingDirectoryOrDesktop(ExportRoot())
        };

        owner.Show();
        return dialog.ShowDialog(owner) == WinForms.DialogResult.OK
            ? dialog.FileName
            : null;
    }

    private string? BrowseReferenceCsvPath()
    {
        using var owner = new WinForms.Form
        {
            TopMost = true,
            ShowInTaskbar = false,
            StartPosition = WinForms.FormStartPosition.CenterScreen,
            Width = 1,
            Height = 1,
            Opacity = 0
        };

        using var dialog = new WinForms.OpenFileDialog
        {
            Title = "Load reference replay trades CSV",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = ExistingDirectoryOrDesktop(string.IsNullOrWhiteSpace(_referenceCsvPath)
                ? ExportRoot()
                : Path.GetDirectoryName(_referenceCsvPath) ?? ExportRoot())
        };

        owner.Show();
        return dialog.ShowDialog(owner) == WinForms.DialogResult.OK
            ? dialog.FileName
            : null;
    }

    private bool TryBackupBeforeImport(IReadOnlyList<ReplayTrade> trades, out string? path, out string error)
    {
        path = null;
        error = string.Empty;

        try
        {
            var root = ExportRoot();
            Directory.CreateDirectory(root);
            path = Path.Combine(root, $"backtest-trades-before-import-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
            File.WriteAllText(path, BuildCsv(trades), new UTF8Encoding(true));
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private List<ReplayTrade> ReadReplayTradesFromCsv(string path)
    {
        return ReplayTradeCsv.ReadFromFile(
            path,
            ResolveBar,
            () => string.IsNullOrWhiteSpace(TimeZoneLabel) ? "UTC+8" : TimeZoneLabel.Trim());
    }

    private void ProbeF12Api()
    {
        try
        {
            var path = ApiProbePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, BuildApiProbeReport(), new UTF8Encoding(true));
            _lastMessage = $"API probe saved: {path}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"API probe failed: {ex.Message}";
        }
    }

    private string BuildApiProbeReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("AtasReplayTrader API probe");
        sb.AppendLine($"Created: {DateTime.Now:O}");
        sb.AppendLine($"Instrument: {InstrumentKey()}");
        sb.AppendLine($"TimeFrame: {CurrentTimeFrame()}");
        sb.AppendLine();

        AppendObjectProbe(sb, "Indicator", this, includeMembers: true);
        AppendObjectProbe(sb, "ChartInfo", ChartInfo, includeMembers: true);
        AppendObjectProbe(sb, "PriceChartContainer", ChartInfo?.PriceChartContainer, includeMembers: true);
        AppendObjectProbe(sb, "CoordinatesManager", ChartInfo?.CoordinatesManager, includeMembers: true);
        AppendObjectProbe(sb, "InstrumentInfo", InstrumentInfo, includeMembers: false);
        AppendObjectProbe(sb, "PlatformSettings", PlatformSettings, includeMembers: false);
        AppendDrawingObjectsRuntimeProbe(sb);

        sb.AppendLine();
        sb.AppendLine("# Loaded assembly scan");

        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(x => IsAtasAssembly(x.GetName().Name))
            .OrderBy(x => x.GetName().Name)
            .ToList();

        foreach (var assembly in assemblies)
            AppendAssemblyProbe(sb, assembly);

        return sb.ToString();
    }

    private void AppendDrawingObjectsRuntimeProbe(StringBuilder sb)
    {
        sb.AppendLine("# DrawingObjectsListInfo runtime");

        var drawingObjects = ChartInfo?.DrawingObjectsListInfo;
        if (drawingObjects is null)
        {
            sb.AppendLine("null");
            sb.AppendLine();
            return;
        }

        AppendRuntimeObject(sb, "DrawingObjectsListInfo", drawingObjects, maxDepth: 1);
        AppendEnumerableProperty(sb, drawingObjects, "HorizontalLines", maxItems: 80);
        AppendEnumerableProperty(sb, drawingObjects, "HorizontalChannels", maxItems: 80);
        sb.AppendLine();
    }

    private static object? TryReadMemberValue(object owner, string memberName)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = owner.GetType();

        try
        {
            var property = type.GetProperty(memberName, flags);
            if (property is not null && property.GetIndexParameters().Length == 0)
                return property.GetValue(owner);
        }
        catch
        {
            return null;
        }

        try
        {
            return type.GetField(memberName, flags)?.GetValue(owner);
        }
        catch
        {
            return null;
        }
    }

    private static decimal? TryReadDecimal(object owner, string memberName)
    {
        var value = TryReadMemberValue(owner, memberName);
        if (value is null)
            return null;

        try
        {
            return Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return null;
        }
    }

    private static Color? TryReadColor(object? owner, string? memberName = null)
    {
        if (owner is null)
            return null;

        var value = memberName is null ? owner : TryReadMemberValue(owner, memberName);
        return value is Color color ? color : null;
    }

    private static string? TryReadAnnotation(object owner)
    {
        foreach (var name in new[] { "Text", "Label", "Name", "Comment", "Description", "Title", "Caption", "Tag", "Note", "Content" })
        {
            var value = TryReadMemberValue(owner, name);
            if (value is string text && !string.IsNullOrWhiteSpace(text))
                return text.Trim();
        }

        return null;
    }

    private static void AppendEnumerableProperty(StringBuilder sb, object owner, string propertyName, int maxItems)
    {
        sb.AppendLine($"## {propertyName}");

        object? value;
        try
        {
            value = owner.GetType()
                .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(owner);
        }
        catch (Exception ex)
        {
            sb.AppendLine($"read failed: {ex.Message}");
            return;
        }

        if (value is not IEnumerable enumerable)
        {
            sb.AppendLine(value is null ? "null" : $"not enumerable: {TypeName(value.GetType())}");
            return;
        }

        var count = 0;
        foreach (var item in enumerable)
        {
            count++;
            sb.AppendLine($"### {propertyName}[{count - 1}]");
            AppendRuntimeObject(sb, "item", item, maxDepth: 2);

            if (count >= maxItems)
            {
                sb.AppendLine($"truncated at {maxItems} items");
                break;
            }
        }

        sb.AppendLine($"count seen: {count}");
    }

    private static void AppendRuntimeObject(StringBuilder sb, string label, object? value, int maxDepth)
    {
        sb.AppendLine($"{label}: {FormatRuntimeValue(value)}");
        if (value is null || maxDepth <= 0 || IsSimpleRuntimeValue(value.GetType()))
            return;

        var type = value.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        foreach (var property in type.GetProperties(flags).OrderBy(x => x.Name).Take(120))
        {
            if (property.GetIndexParameters().Length > 0)
                continue;

            object? propertyValue;
            try
            {
                propertyValue = property.GetValue(value);
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  prop {property.Name}: <error {ex.Message}>");
                continue;
            }

            sb.AppendLine($"  prop {property.Name}: {FormatRuntimeValue(propertyValue)}");
            if (propertyValue is not null && !ReferenceEquals(propertyValue, value) && !IsSimpleRuntimeValue(propertyValue.GetType()))
                AppendNestedRuntimeObject(sb, property.Name, propertyValue, maxDepth - 1, "    ");
        }

        foreach (var field in type.GetFields(flags).Where(x => !x.Name.Contains("BackingField", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Name).Take(120))
        {
            object? fieldValue;
            try
            {
                fieldValue = field.GetValue(value);
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  field {field.Name}: <error {ex.Message}>");
                continue;
            }

            sb.AppendLine($"  field {field.Name}: {FormatRuntimeValue(fieldValue)}");
            if (fieldValue is not null && !ReferenceEquals(fieldValue, value) && !IsSimpleRuntimeValue(fieldValue.GetType()))
                AppendNestedRuntimeObject(sb, field.Name, fieldValue, maxDepth - 1, "    ");
        }
    }

    private static void AppendNestedRuntimeObject(StringBuilder sb, string label, object value, int maxDepth, string indent)
    {
        if (maxDepth <= 0)
            return;

        var type = value.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        foreach (var property in type.GetProperties(flags).OrderBy(x => x.Name).Take(40))
        {
            if (property.GetIndexParameters().Length > 0)
                continue;

            try
            {
                sb.AppendLine($"{indent}{label}.{property.Name}: {FormatRuntimeValue(property.GetValue(value))}");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"{indent}{label}.{property.Name}: <error {ex.Message}>");
            }
        }

        foreach (var field in type.GetFields(flags).Where(x => !x.Name.Contains("BackingField", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Name).Take(40))
        {
            try
            {
                sb.AppendLine($"{indent}{label}.{field.Name}: {FormatRuntimeValue(field.GetValue(value))}");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"{indent}{label}.{field.Name}: <error {ex.Message}>");
            }
        }
    }

    private static string FormatRuntimeValue(object? value)
    {
        if (value is null)
            return "null";

        var type = value.GetType();
        if (value is string text)
            return $"\"{text}\"";

        if (value is DateTime dateTime)
            return $"{dateTime:O} ({TypeName(type)})";

        if (value is IEnumerable enumerable && value is not string)
            return $"{TypeName(type)} count:{TryCount(enumerable)}";

        return IsSimpleRuntimeValue(type)
            ? $"{value} ({TypeName(type)})"
            : TypeName(type);
    }

    private static bool IsSimpleRuntimeValue(Type type)
    {
        return type.IsPrimitive ||
               type.IsEnum ||
               type == typeof(string) ||
               type == typeof(decimal) ||
               type == typeof(DateTime) ||
               type == typeof(TimeSpan) ||
               type == typeof(Guid) ||
               type == typeof(Color) ||
               type == typeof(Point) ||
               type == typeof(Rectangle);
    }

    private static string TryCount(IEnumerable enumerable)
    {
        if (enumerable is ICollection collection)
            return collection.Count.ToString(CultureInfo.InvariantCulture);

        var count = 0;
        try
        {
            foreach (var _ in enumerable)
            {
                count++;
                if (count > 500)
                    return ">500";
            }

            return count.ToString(CultureInfo.InvariantCulture);
        }
        catch
        {
            return "unknown";
        }
    }

    private static void AppendObjectProbe(StringBuilder sb, string label, object? value, bool includeMembers)
    {
        sb.AppendLine($"# {label}");
        if (value is null)
        {
            sb.AppendLine("null");
            sb.AppendLine();
            return;
        }

        var type = value.GetType();
        sb.AppendLine(TypeName(type));
        sb.AppendLine($"Assembly: {type.Assembly.GetName().Name}");

        if (includeMembers)
        {
            foreach (var member in RelevantMembers(type).Take(120))
                sb.AppendLine($"  {DescribeMember(member)}");
        }

        sb.AppendLine();
    }

    private static void AppendAssemblyProbe(StringBuilder sb, Assembly assembly)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(x => x is not null).Cast<Type>().ToArray();
        }
        catch (Exception ex)
        {
            sb.AppendLine($"## {assembly.GetName().Name}");
            sb.AppendLine($"scan failed: {ex.Message}");
            return;
        }

        var matches = types
            .Where(IsRelevantApiType)
            .OrderBy(x => x.FullName)
            .Take(180)
            .ToList();

        if (matches.Count == 0)
            return;

        sb.AppendLine($"## {assembly.GetName().Name}");
        foreach (var type in matches)
        {
            sb.AppendLine(TypeName(type));
            foreach (var member in RelevantMembers(type).Take(40))
                sb.AppendLine($"  {DescribeMember(member)}");
        }

        sb.AppendLine();
    }

    private static IEnumerable<MemberInfo> RelevantMembers(Type type)
    {
        const BindingFlags flags = BindingFlags.Instance |
                                   BindingFlags.Static |
                                   BindingFlags.Public |
                                   BindingFlags.NonPublic;

        return type.GetMembers(flags)
            .Where(x => x.MemberType is MemberTypes.Property or MemberTypes.Field or MemberTypes.Method)
            .Where(x => !x.Name.Contains("BackingField", StringComparison.OrdinalIgnoreCase))
            .Where(x => IsRelevantApiName(x.Name) || IsRelevantMemberType(x))
            .OrderBy(x => x.MemberType)
            .ThenBy(x => x.Name);
    }

    private static bool IsRelevantMemberType(MemberInfo member)
    {
        var type = member switch
        {
            PropertyInfo property => property.PropertyType,
            FieldInfo field => field.FieldType,
            MethodInfo method => method.ReturnType,
            _ => null
        };

        return type is not null && IsRelevantApiName(TypeName(type));
    }

    private static bool IsAtasAssembly(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        return name.StartsWith("ATAS.", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("OFT.", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("CSharpAPI", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRelevantApiType(Type type)
    {
        return IsRelevantApiName(type.FullName ?? type.Name);
    }

    private static bool IsRelevantApiName(string name)
    {
        var keywords = new[]
        {
            "F12",
            "Drawing",
            "Draw",
            "ChartObject",
            "ChartObjects",
            "ObjectManager",
            "Annotation",
            "Fibo",
            "Fibonacci",
            "Horizontal",
            "Vertical",
            "Trend",
            "Line",
            "Ray",
            "Tool",
            "Selection",
            "Selected"
        };

        return keywords.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase));
    }

    private static string DescribeMember(MemberInfo member)
    {
        return member switch
        {
            PropertyInfo property => $"prop {TypeName(property.PropertyType)} {property.Name} get:{property.GetMethod?.IsPublic == true} set:{property.SetMethod?.IsPublic == true}",
            FieldInfo field => $"field {TypeName(field.FieldType)} {field.Name}",
            MethodInfo method => $"method {TypeName(method.ReturnType)} {method.Name}({FormatParameters(method.GetParameters())})",
            _ => $"{member.MemberType} {member.Name}"
        };
    }

    private static string FormatParameters(ParameterInfo[] parameters)
    {
        return string.Join(", ", parameters.Select(x => $"{TypeName(x.ParameterType)} {x.Name}"));
    }

    private static string TypeName(Type type)
    {
        if (!type.IsGenericType)
            return type.FullName ?? type.Name;

        var name = type.GetGenericTypeDefinition().FullName ?? type.Name;
        var tickIndex = name.IndexOf('`');
        if (tickIndex >= 0)
            name = name[..tickIndex];

        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
    }

    private void BrowseExportDirectory()
    {
        try
        {
            using var owner = new WinForms.Form
            {
                TopMost = true,
                ShowInTaskbar = false,
                StartPosition = WinForms.FormStartPosition.CenterScreen,
                Width = 1,
                Height = 1,
                Opacity = 0
            };

            using var dialog = new WinForms.FolderBrowserDialog
            {
                Description = "Select replay CSV export directory",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = ExistingDirectoryOrDesktop(ExportRoot())
            };

            owner.Show();
            if (dialog.ShowDialog(owner) != WinForms.DialogResult.OK)
                return;

            ExportDirectory = dialog.SelectedPath;
            _lastMessage = $"Export directory: {ExportDirectory}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"Browse failed: {ex.Message}";
        }
    }

    private string BuildCsv(IEnumerable<ReplayTrade> trades)
    {
        return ReplayTradeCsv.Build(trades);
    }

    private int GetSignalBar()
    {
        var container = ChartInfo?.PriceChartContainer;
        if (container is null)
            return -1;

        if (_lastCalculatedBar < 0)
            return -1;

        var first = Math.Max(0, container.FirstVisibleBarNumber);
        var last = Math.Max(first, container.LastVisibleBarNumber);
        var signalBar = Math.Min(_lastCalculatedBar, last);

        return signalBar >= first ? signalBar : -1;
    }

    private int ResolveBar(DateTime time)
    {
        if (_barByTime.TryGetValue(BuildBarLookupKey(time), out var bar))
            return bar;

        var bars = _barsByTime.OrderBy(x => x.Time).ToList();
        if (bars.Count == 0)
            return FirstVisibleBarNumber;

        for (var i = bars.Count - 1; i >= 0; i--)
        {
            if (bars[i].Time <= time)
                return bars[i].Bar;
        }

        return bars[0].Bar;
    }

    private bool TryResolveExactBar(DateTime time, out int bar)
    {
        if (_barByTime.TryGetValue(BuildBarLookupKey(time), out bar))
            return true;

        foreach (var item in _barsByTime)
        {
            if (item.Time == time)
            {
                bar = item.Bar;
                return true;
            }
        }

        bar = -1;
        return false;
    }

    private bool TryGetBarByX(int x, out int bar)
    {
        bar = -1;
        var container = ChartInfo?.PriceChartContainer;
        if (container is null || _lastCalculatedBar < 0)
            return false;

        var first = Math.Max(0, container.FirstVisibleBarNumber);
        var last = Math.Min(_lastCalculatedBar, Math.Max(first, container.LastVisibleBarNumber));
        if (last < first)
            return false;

        var bestBar = -1;
        var bestDistance = int.MaxValue;
        var minSpacing = int.MaxValue;
        int? previousX = null;

        for (var candidate = first; candidate <= last; candidate++)
        {
            var candidateX = GetXByBarSafe(candidate);
            if (previousX.HasValue)
                minSpacing = Math.Min(minSpacing, Math.Abs(candidateX - previousX.Value));

            previousX = candidateX;
            var distance = Math.Abs(candidateX - x);
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            bestBar = candidate;
        }

        if (bestBar < 0)
            return false;

        var threshold = minSpacing == int.MaxValue
            ? 24
            : Math.Clamp(minSpacing / 2 + 4, 14, 40);

        if (bestDistance > threshold)
            return false;

        bar = bestBar;
        return true;
    }

    private List<ReplayCandle> BuildReplayCandles()
    {
        var candles = new List<ReplayCandle>();
        for (var bar = 0; bar <= _lastCalculatedBar; bar++)
        {
            var candle = GetCandle(bar);
            if (candle is null)
                continue;

            candles.Add(new ReplayCandle
            {
                Bar = bar,
                Time = candle.Time,
                Open = candle.Open,
                High = candle.High,
                Low = candle.Low,
                Close = candle.Close
            });
        }

        return candles;
    }

    private string StorePath()
    {
        var dataPath = PlatformSettings?.DataPath;
        var root = string.IsNullOrWhiteSpace(dataPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ATAS", "ReplayTradeJournal")
            : Path.Combine(dataPath, "ReplayTradeJournal");

        return Path.Combine(root, "trades.json");
    }

    private string TagCatalogPath()
    {
        return Path.Combine(Path.GetDirectoryName(StorePath())!, "tag-catalog.json");
    }

    private string SmartImportPendingPath()
    {
        return Path.Combine(Path.GetDirectoryName(StorePath())!, "smart-import-pending.json");
    }

    private string ExportPath()
    {
        var fileName = $"backtest-trades-{DateTime.Now:yyyyMMdd-HHmmss}.csv";
        return Path.Combine(ExportRoot(), fileName);
    }

    private string AtasExportPath()
    {
        var fileName = $"ATAS_statistics_replay_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
        return Path.Combine(ExportRoot(), fileName);
    }

    private string SignalExportPath()
    {
        var fileName = $"atas-signals-{DateTime.Now:yyyyMMdd-HHmmss}.csv";
        return Path.Combine(ExportRoot(), fileName);
    }

    private string SignalAtasExportPath()
    {
        var fileName = $"ATAS_statistics_signals_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
        return Path.Combine(ExportRoot(), fileName);
    }

    private string ToExportPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        try
        {
            return Path.GetRelativePath(ExportRoot(), path);
        }
        catch
        {
            return path;
        }
    }

    private string ApiProbePath()
    {
        var fileName = $"atas-api-probe-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
        return Path.Combine(ExportRoot(), fileName);
    }

    private string ExportRoot()
    {
        if (!string.IsNullOrWhiteSpace(ExportDirectory))
            return Environment.ExpandEnvironmentVariables(ExportDirectory.Trim().Trim('"'));

        var dataPath = PlatformSettings?.DataPath;
        return string.IsNullOrWhiteSpace(dataPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ATAS", "ReplayTradeJournal")
            : Path.Combine(dataPath, "ReplayTradeJournal");
    }

    private static string NormalizePath(string? path)
    {
        return string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
    }

    private static string ExistingDirectoryOrDesktop(string path)
    {
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (Directory.Exists(path))
            return path;

        var parent = Directory.GetParent(path);
        while (parent is not null)
        {
            if (parent.Exists)
                return parent.FullName;

            parent = parent.Parent;
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    }

    private string InstrumentKey()
    {
        var instrument = InstrumentInfo?.Instrument;
        return string.IsNullOrWhiteSpace(instrument) ? "UnknownInstrument" : instrument;
    }

    private static bool SignalSymbolMatches(string signalSymbol, string chartInstrument)
    {
        if (string.Equals(signalSymbol, chartInstrument, StringComparison.Ordinal))
            return true;

        var normalizedSignal = NormalizeSymbol(signalSymbol);
        var normalizedChart = NormalizeSymbol(chartInstrument);
        return normalizedSignal.Length > 0 &&
               (string.Equals(normalizedSignal, normalizedChart, StringComparison.OrdinalIgnoreCase) ||
                normalizedChart.StartsWith(normalizedSignal, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeSymbol(string value)
    {
        return new string((value ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .ToArray());
    }

    private string EffectiveAtasExportSymbol()
    {
        return string.IsNullOrWhiteSpace(AtasExportSymbol)
            ? InstrumentKey()
            : AtasExportSymbol.Trim();
    }

    private string CurrentTimeFrame()
    {
        var timeFrame = ChartInfo?.TimeFrame;
        return string.IsNullOrWhiteSpace(timeFrame) ? "UnknownTimeFrame" : timeFrame;
    }

    private decimal InstrumentTickSize()
    {
        var tick = InstrumentInfo?.TickSize ?? 0m;
        return tick > 0 ? tick : 0.01m;
    }

    private decimal RoundToTick(decimal price)
    {
        var tick = InstrumentTickSize();
        if (tick <= 0)
            return price;

        return Math.Round(price / tick, MidpointRounding.AwayFromZero) * tick;
    }

    private bool IsOnTick(decimal price)
    {
        return RoundToTick(price) == price;
    }

    private void RoundSignalPricesUpToTick(SignalOrder signal)
    {
        signal.EntryPrice = RoundUpToTick(signal.EntryPrice);
        signal.StopPrice = RoundUpToTick(signal.StopPrice);
        signal.TargetPrice = RoundUpToTick(signal.TargetPrice);

        if (signal.ExpectedExitPrice.HasValue)
            signal.ExpectedExitPrice = RoundUpToTick(signal.ExpectedExitPrice.Value);
    }

    private decimal RoundUpToTick(decimal price)
    {
        var tick = InstrumentTickSize();
        if (tick <= 0)
            return price;

        return Math.Ceiling(price / tick) * tick;
    }

    private static decimal RoundDisplay(decimal value) => Math.Round(value, 8, MidpointRounding.AwayFromZero);

    private int GetXByBarSafe(int bar)
    {
        if (ChartInfo is null)
            return 0;

        return global::ATAS.Indicators.Extensions.GetXByBar(ChartInfo, bar, false);
    }

    private static int PriceToY(decimal price, decimal chartHigh, decimal chartLow, Rectangle area)
    {
        var range = chartHigh - chartLow;
        if (range <= 0)
            return area.Top;

        var relative = (double)((chartHigh - price) / range);
        return area.Top + (int)Math.Round(relative * area.Height);
    }

    private static decimal YToPrice(int y, decimal chartHigh, decimal chartLow, Rectangle area)
    {
        var high = Math.Max(chartHigh, chartLow);
        var low = Math.Min(chartHigh, chartLow);
        var range = high - low;
        if (range <= 0 || area.Height <= 0)
            return high;

        var relative = (decimal)(y - area.Top) / area.Height;
        return high - range * relative;
    }

    private static Rectangle Union(Rectangle a, Rectangle b)
    {
        var left = Math.Min(a.Left, b.Left);
        var top = Math.Min(a.Top, b.Top);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    private static long HitBoxArea(Rectangle rect)
    {
        return (long)Math.Max(0, rect.Width) * Math.Max(0, rect.Height);
    }

    private static int Direction(TradeSide side) => side == TradeSide.Long ? 1 : -1;

    private static string BuildBarLookupKey(DateTime time) => time.ToString("O", CultureInfo.InvariantCulture);

    private static string SideLabel(TradeSide side) => side == TradeSide.Long ? "\u591a" : "\u7a7a";

    private static string ModeLabel(EntryMode mode) => mode switch
    {
        EntryMode.Market => "\u5e02\u4ef7",
        EntryMode.Midpoint => "\u4e2d\u70b9",
        _ => "\u6302\u5355"
    };

    private static string TargetModeLabel(TargetMode mode) => mode switch
    {
        TargetMode.ManualTarget => "TP",
        _ => "RR"
    };

    private static string MarketBiasLabel(MarketBias bias) => bias switch
    {
        MarketBias.LongBias => "多头偏见",
        MarketBias.ShortBias => "空头偏见",
        _ => "中性偏见"
    };

    private static string MouseActionLabel(MouseShortcutAction action) => action switch
    {
        MouseShortcutAction.PriceAction => "price",
        MouseShortcutAction.ToggleSide => "side",
        _ => "off"
    };

    private static string ResultLabel(TradeResult result) => result switch
    {
        TradeResult.Win => "win",
        TradeResult.Loss => "loss",
        TradeResult.NoFill => "no fill",
        _ => "open"
    };

    private static string FormatAuditTime(DateTime value)
    {
        return value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<string> FormatDisplayLines(ReplayTrade trade)
    {
        var lines = new List<string>();
        var tags = TradeTags.Normalize(trade.Tags);
        var context = new List<string> { MarketBiasLabel(trade.Bias) };
        context.AddRange(tags);
        lines.Add(TruncateDisplayLine($"[{string.Join(", ", context)}]"));

        foreach (var note in new[] { trade.Note1, trade.Note2, trade.Note3 })
        {
            var line = SingleLine(note);
            if (!string.IsNullOrWhiteSpace(line))
                lines.Add(TruncateDisplayLine(line));
        }

        return lines;
    }

    private static string SingleLine(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Replace("\r", " ").Replace("\n", " ").Trim();
    }

    private static string TruncateDisplayLine(string value)
    {
        return value.Length <= 80
            ? value
            : value[..80] + "...";
    }

    private static string FormatPercent(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture) + "%";

    private static string FormatRatio(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string FormatMoney(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string FormatPrice(decimal price) => price.ToString("0.########", CultureInfo.InvariantCulture);
}
