using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Collections;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO.Compression;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    public enum TradeSide
    {
        Long,
        Short
    }

    public enum EntryMode
    {
        Market,
        Limit,
        Midpoint
    }

    public enum TargetMode
    {
        FixedRewardRisk,
        ManualTarget
    }

    public enum MouseShortcutAction
    {
        None,
        PriceAction,
        ToggleSide
    }

    public enum TradeResult
    {
        Open,
        Win,
        Loss,
        NoFill
    }

    public sealed class ReplayTrade
    {
        public string Id { get; set; } = string.Empty;
        public string Instrument { get; set; } = string.Empty;
        public string TimeFrame { get; set; } = string.Empty;
        public TradeSide Side { get; set; }
        public EntryMode Mode { get; set; }
        public TradeResult Result { get; set; }
        public DateTime SignalTime { get; set; }
        public int SignalBar { get; set; }
        public DateTime? EntryTime { get; set; }
        public DateTime? ExitTime { get; set; }
        public decimal EntryPrice { get; set; }
        public decimal StopPrice { get; set; }
        public decimal TargetPrice { get; set; }
        public decimal? ExitPrice { get; set; }
        public decimal RMultiple { get; set; }
        public int Lots { get; set; }
        public decimal PointValue { get; set; }
        public decimal PnlMoney { get; set; }
        public decimal MaxFavorablePoints { get; set; }
        public decimal MaxAdversePoints { get; set; }
        public decimal MaxFavorableMoney { get; set; }
        public decimal MaxAdverseMoney { get; set; }
        public decimal RiskPoints { get; set; }
        public decimal RewardRiskRatio { get; set; }
        public TargetMode TargetMode { get; set; }
        public string TimeZone { get; set; } = "UTC+8";
        public DateTime CreatedAt { get; set; }
        public string Note1 { get; set; } = string.Empty;
        public string Note2 { get; set; } = string.Empty;
        public string Note3 { get; set; } = string.Empty;
    }

    public sealed class StoreState
    {
        public List<ReplayTrade> Trades { get; set; } = new();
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

    private sealed class CandleSnapshot
    {
        public int Bar { get; init; }
        public DateTime Time { get; init; }
        public decimal Open { get; init; }
        public decimal High { get; init; }
        public decimal Low { get; init; }
        public decimal Close { get; init; }
        public List<PriceLevelSnapshot> PriceLevels { get; } = new();
    }

    private sealed class PriceLevelSnapshot
    {
        public decimal Price { get; init; }
        public decimal Bid { get; init; }
        public decimal Ask { get; init; }
        public decimal Delta { get; init; }
        public bool HasData { get; init; }
    }

    private sealed class DrawingChannelSnapshot
    {
        public decimal FirstPrice { get; init; }
        public decimal SecondPrice { get; init; }
        public decimal HighPrice => Math.Max(FirstPrice, SecondPrice);
        public decimal LowPrice => Math.Min(FirstPrice, SecondPrice);
        public Color LineColor { get; init; }
        public Color BackgroundColor { get; init; }
        public string? Annotation { get; init; }
    }

    private sealed class BigTradeLineSnapshot
    {
        public string Id { get; set; } = string.Empty;
        public string Instrument { get; set; } = string.Empty;
        public string SourceTimeFrame { get; set; } = string.Empty;
        public DateTime BarTime { get; set; }
        public int SourceBar { get; set; }
        public decimal Price { get; set; }
        public decimal Volume { get; set; }
        public string Mode { get; set; } = string.Empty;
        public int ColorArgb { get; set; }
        public bool Hidden { get; set; }
    }

    private sealed class BigTradeLinesStoreState
    {
        public List<BigTradeLineSnapshot> Lines { get; set; } = new();
    }

    private static readonly object StoreSync = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly List<(string Id, Rectangle HitBox)> _tradeHitBoxes = new();
    private readonly List<(string Key, Rectangle HitBox)> _toolbarHitBoxes = new();
    private readonly Dictionary<string, int> _barByTime = new(StringComparer.Ordinal);
    private readonly List<(DateTime Time, int Bar)> _barsByTime = new();
    private string? _selectedTradeId;
    private PendingLimit? _pendingLimit;
    private PendingManualTarget? _pendingManualTarget;
    private int _lastCalculatedBar = -1;
    private string _lastMessage = "XButton1 price, XButton2 side, Alt+Q/W/E mode";

    [DisplayName("Side")]
    public TradeSide Side { get; set; } = TradeSide.Long;

    [DisplayName("Entry mode")]
    public EntryMode Mode { get; set; } = EntryMode.Market;

    [DisplayName("Target mode")]
    public TargetMode TargetPriceMode { get; set; } = TargetMode.FixedRewardRisk;

    [DisplayName("Auto side from entry stop")]
    public bool AutoSideFromEntryStop { get; set; } = true;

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

    [DisplayName("ATAS export symbol")]
    public string AtasExportSymbol { get; set; } = string.Empty;

    private const int OverviewBarsBefore = 45;
    private const int OverviewBarsAfter = 18;
    private const int DetailBarsBefore = 7;
    private const int DetailBarsAfter = 4;
    private const int ScreenshotWidth = 1280;
    private const int ScreenshotHeight = 720;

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

    public ReplayTradeJournalIndicator()
        : base(true)
    {
        EnableCustomDrawing = true;
        DrawAbovePrice = true;
        SubscribeToDrawingEvents(DrawingLayouts.Final | DrawingLayouts.LatestBar);
    }

    protected override void OnCalculate(int bar, decimal value)
    {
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
            UpdateUnfinishedTrades();
    }

    protected override void OnRecalculate()
    {
        _lastCalculatedBar = -1;
        _barByTime.Clear();
        _barsByTime.Clear();
        _selectedTradeId = null;
        _pendingLimit = null;
        _pendingManualTarget = null;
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

        if (TryGetMouseShortcutAction(e, out var mouseAction))
        {
            HandleMouseShortcut(mouseAction, e.Y);
            e.Handled = true;
            return true;
        }

        var hit = _tradeHitBoxes.FirstOrDefault(x => x.HitBox.Contains(e.X, e.Y));
        if (!string.IsNullOrEmpty(hit.Id))
        {
            _selectedTradeId = _selectedTradeId == hit.Id ? null : hit.Id;
            e.Handled = true;
            return true;
        }

        _selectedTradeId = null;
        return base.ProcessMouseClick(e);
    }

    protected override void OnRender(RenderContext context, DrawingLayouts layout)
    {
        var container = ChartInfo?.PriceChartContainer;
        if (container is null)
            return;

        var area = container.Region;
        _tradeHitBoxes.Clear();
        _toolbarHitBoxes.Clear();

        var chartHigh = Math.Max(container.High, container.Low);
        var chartLow = Math.Min(container.High, container.Low);
        var trades = LoadTradesForInstrument();

        foreach (var trade in trades)
            DrawTrade(context, area, chartHigh, chartLow, trade);

        DrawPendingLimit(context, area, chartHigh, chartLow);
        DrawPendingManualTarget(context, area, chartHigh, chartLow);
        DrawToolbar(context, area, trades.Count);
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
            case "note":
                EditSelectedTradeNotes();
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
        _lastMessage = $"Target: {TargetModeLabel(TargetPriceMode)}";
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
            CreatedAt = DateTime.Now
        };

        EvaluateTrade(trade, scanStartBar);
        SaveTrade(trade);
        _selectedTradeId = trade.Id;
        _lastMessage = $"{trade.Side} {trade.Mode} {trade.Result} {trade.RMultiple:0.##}R";
    }

    private TradeSide ResolveTradeSide(EntryMode mode, decimal entryPrice, decimal stopPrice)
    {
        if (!AutoSideFromEntryStop || mode == EntryMode.Market || entryPrice == stopPrice)
            return Side;

        return stopPrice < entryPrice
            ? TradeSide.Long
            : TradeSide.Short;
    }

    private bool TryBuildPrices(TradeSide side, decimal entryPrice, decimal stopPrice, out decimal targetPrice, out decimal riskPoints)
    {
        targetPrice = 0;
        riskPoints = Math.Abs(entryPrice - stopPrice);

        if (riskPoints <= 0)
        {
            _lastMessage = "Stop must differ from entry";
            return false;
        }

        if (side == TradeSide.Long && stopPrice >= entryPrice)
        {
            _lastMessage = "Long stop must be below entry";
            return false;
        }

        if (side == TradeSide.Short && stopPrice <= entryPrice)
        {
            _lastMessage = "Short stop must be above entry";
            return false;
        }

        targetPrice = side == TradeSide.Long
            ? entryPrice + riskPoints * RewardRiskRatio
            : entryPrice - riskPoints * RewardRiskRatio;

        targetPrice = RoundToTick(targetPrice);
        return true;
    }

    private bool TryBuildManualTarget(TradeSide side, decimal entryPrice, decimal stopPrice, decimal targetPrice, out decimal rewardRiskRatio)
    {
        rewardRiskRatio = 0;
        var riskPoints = Math.Abs(entryPrice - stopPrice);
        if (riskPoints <= 0)
        {
            _lastMessage = "Stop must differ from entry";
            return false;
        }

        if (side == TradeSide.Long)
        {
            if (stopPrice >= entryPrice)
            {
                _lastMessage = "Long stop must be below entry";
                return false;
            }

            if (targetPrice <= entryPrice)
            {
                _lastMessage = "Long target must be above entry";
                return false;
            }
        }
        else
        {
            if (stopPrice <= entryPrice)
            {
                _lastMessage = "Short stop must be above entry";
                return false;
            }

            if (targetPrice >= entryPrice)
            {
                _lastMessage = "Short target must be below entry";
                return false;
            }
        }

        rewardRiskRatio = RoundDisplay(Math.Abs(targetPrice - entryPrice) / riskPoints);
        if (rewardRiskRatio <= 0)
        {
            _lastMessage = "Target must differ from entry";
            return false;
        }

        return true;
    }

    private void EvaluateTrade(ReplayTrade trade, int scanStartBar)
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

                if (!IsEntryHit(trade, candle, signalCandle))
                    continue;

                entryBar = bar;
                trade.EntryTime = candle.Time;
                break;
            }

            if (entryBar < 0)
            {
                trade.Result = TradeResult.NoFill;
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

        var font = new RenderFont("Segoe UI", 10);
        var label = $"{SideLabel(trade.Side)} {ModeLabel(trade.Mode)} {TargetModeLabel(trade.TargetMode)} {ResultLabel(trade.Result)} {trade.RMultiple:0.##}R";
        var labelY = Math.Min(entryY, targetY) - 18;
        context.DrawString(label, font, selected ? SelectedColor : Color.WhiteSmoke, x1 + 4, labelY);
        var note = FormatDisplayNote(trade);
        if (!string.IsNullOrWhiteSpace(note))
            context.DrawString(note, font, selected ? SelectedColor : Color.FromArgb(245, 255, 220, 120), x1 + 4, labelY + 16);
        context.DrawString($"E {FormatPrice(trade.EntryPrice)}", font, Color.WhiteSmoke, x2 + 4, entryY - 8);
        context.DrawString($"TP {FormatPrice(trade.TargetPrice)}", font, Color.FromArgb(235, 45, 170, 90), x2 + 4, targetY - 8);
        context.DrawString($"SL {FormatPrice(trade.StopPrice)}", font, Color.FromArgb(235, 220, 65, 75), x2 + 4, stopY - 8);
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
        var font = new RenderFont("Segoe UI", 10);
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
        var font = new RenderFont("Segoe UI", 10);
        var entryColor = Color.FromArgb(240, 240, 240, 240);
        var stopColor = Color.FromArgb(235, 220, 65, 75);
        var targetColor = Color.FromArgb(235, 45, 170, 90);
        context.DrawLine(new RenderPen(entryColor, 1), x1, entryY, area.Right, entryY);
        context.DrawLine(new RenderPen(stopColor, 1), x1, stopY, area.Right, stopY);
        context.DrawString("Click target", font, targetColor, x1 + 6, Math.Min(entryY, stopY) - 18);
    }

    private void DrawToolbar(RenderContext context, Rectangle area, int tradeCount)
    {
        var font = new RenderFont("Segoe UI", 10);
        const int toolbarWidth = 1320;
        var x = Math.Max(area.Left + 8, area.Left + (area.Width - toolbarWidth) / 2);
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

        x = Math.Max(area.Left + 8, area.Left + (area.Width - toolbarWidth) / 2);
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
        x = DrawButton(context, font, "note", "Note", x, y, 60, height, false);
        x += gap;
        x = DrawButton(context, font, "clear", "Clear", x, y, 62, height, false, Color.FromArgb(170, 95, 45, 45));
        x += gap + 8;
        var statusWidth = Math.Max(360, area.Right - x - 8);
        DrawPanel(context, font, $"{tradeCount} trades | X1 {MouseActionLabel(XButton1Action)} | X2 {MouseActionLabel(XButton2Action)} | {_lastMessage}", x, y, statusWidth, height);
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

    private void EditSelectedTradeNotes()
    {
        if (string.IsNullOrWhiteSpace(_selectedTradeId))
        {
            _lastMessage = "Select a trade before editing notes";
            return;
        }

        ReplayTrade? selectedTrade;
        lock (StoreSync)
        {
            selectedTrade = LoadStateNoLock().Trades.FirstOrDefault(x => x.Id == _selectedTradeId);
        }

        if (selectedTrade is null)
        {
            _lastMessage = "Selected trade was not found";
            _selectedTradeId = null;
            return;
        }

        if (!TryEditNotesDialog(selectedTrade, out var note1, out var note2, out var note3))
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

            trade.Note1 = note1;
            trade.Note2 = note2;
            trade.Note3 = note3;
            SaveStateNoLock(state);
        }

        _lastMessage = "Trade notes updated";
    }

    private static bool TryEditNotesDialog(ReplayTrade trade, out string note1, out string note2, out string note3)
    {
        note1 = trade.Note1 ?? string.Empty;
        note2 = trade.Note2 ?? string.Empty;
        note3 = trade.Note3 ?? string.Empty;

        using var form = new WinForms.Form
        {
            Text = "Replay Trade Notes",
            TopMost = true,
            StartPosition = WinForms.FormStartPosition.CenterScreen,
            Width = 520,
            Height = 300,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = WinForms.FormBorderStyle.FixedDialog
        };

        using var layout = new WinForms.TableLayoutPanel
        {
            Dock = WinForms.DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 5,
            Padding = new WinForms.Padding(12)
        };
        layout.ColumnStyles.Add(new WinForms.ColumnStyle(WinForms.SizeType.Absolute, 72));
        layout.ColumnStyles.Add(new WinForms.ColumnStyle(WinForms.SizeType.Percent, 100));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.AutoSize));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Percent, 33));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Percent, 33));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.Percent, 34));
        layout.RowStyles.Add(new WinForms.RowStyle(WinForms.SizeType.AutoSize));

        using var summary = new WinForms.Label
        {
            Text = $"{trade.Side} {trade.Mode} {trade.Result} | E {FormatPrice(trade.EntryPrice)} TP {FormatPrice(trade.TargetPrice)} SL {FormatPrice(trade.StopPrice)}",
            AutoSize = true,
            Dock = WinForms.DockStyle.Fill
        };
        layout.Controls.Add(summary, 0, 0);
        layout.SetColumnSpan(summary, 2);

        var note1Box = AddNoteRow(layout, 1, "Note 1", note1);
        var note2Box = AddNoteRow(layout, 2, "Note 2", note2);
        var note3Box = AddNoteRow(layout, 3, "Note 3", note3);

        using var buttons = new WinForms.FlowLayoutPanel
        {
            FlowDirection = WinForms.FlowDirection.RightToLeft,
            Dock = WinForms.DockStyle.Fill,
            AutoSize = true
        };
        using var ok = new WinForms.Button
        {
            Text = "OK",
            DialogResult = WinForms.DialogResult.OK,
            Width = 80
        };
        using var cancel = new WinForms.Button
        {
            Text = "Cancel",
            DialogResult = WinForms.DialogResult.Cancel,
            Width = 80
        };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 0, 4);
        layout.SetColumnSpan(buttons, 2);

        form.Controls.Add(layout);
        form.AcceptButton = ok;
        form.CancelButton = cancel;

        if (form.ShowDialog() != WinForms.DialogResult.OK)
            return false;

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
            Multiline = true,
            ScrollBars = WinForms.ScrollBars.Vertical,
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
            SaveStateNoLock(state);
        }

        if (deleted)
            _lastMessage = "Deleted selected trade";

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
            SaveStateNoLock(state);
        }

        _pendingLimit = null;
        _pendingManualTarget = null;
        _selectedTradeId = null;
        _lastMessage = "Cleared instrument trades";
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

    private StoreState LoadStateNoLock()
    {
        var path = StorePath();
        if (!File.Exists(path))
            return new StoreState();

        try
        {
            return JsonSerializer.Deserialize<StoreState>(File.ReadAllText(path), JsonOptions) ?? new StoreState();
        }
        catch
        {
            return new StoreState();
        }
    }

    private void SaveStateNoLock(StoreState state)
    {
        var path = StorePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(state, JsonOptions));
    }

    private void ExportCsv()
    {
        List<ReplayTrade> trades;
        lock (StoreSync)
        {
            var instrument = InstrumentKey();
            var timeFrame = CurrentTimeFrame();
            trades = LoadStateNoLock().Trades
                .Where(x => x.Instrument == instrument && x.TimeFrame == timeFrame)
                .OrderBy(x => x.SignalTime)
                .ToList();
        }

        try
        {
            var path = ExportPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, BuildCsv(trades), new UTF8Encoding(true));
            _lastMessage = $"Exported {trades.Count} trades: {path}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"Export failed: {ex.Message}";
        }
    }

    private void ExportAtasExcel()
    {
        List<ReplayTrade> trades;
        lock (StoreSync)
        {
            var instrument = InstrumentKey();
            var timeFrame = CurrentTimeFrame();
            trades = LoadStateNoLock().Trades
                .Where(x => x.Instrument == instrument && x.TimeFrame == timeFrame)
                .Where(IsCompletedAtasTrade)
                .OrderBy(x => x.EntryTime ?? x.SignalTime)
                .ToList();
        }

        if (trades.Count == 0)
        {
            _lastMessage = "ATAS export failed: no completed trades";
            return;
        }

        try
        {
            var path = AtasExportPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WriteAtasWorkbook(path, trades);
            _lastMessage = $"Exported ATAS Excel {trades.Count} trades: {path}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"ATAS export failed: {ex.Message}";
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
        if (File.Exists(path))
            File.Delete(path);

        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        AddZipEntry(archive, "[Content_Types].xml", BuildAtasContentTypesXml());
        AddZipEntry(archive, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        AddZipEntry(archive, "docProps/app.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>AtasReplayTrader</Application></Properties>");
        AddZipEntry(archive, "xl/workbook.xml", BuildAtasWorkbookXml());
        AddZipEntry(archive, "xl/_rels/workbook.xml.rels", BuildAtasWorkbookRelsXml());
        AddZipEntry(archive, "xl/styles.xml", BuildAtasStylesXml());
        AddZipEntry(archive, "xl/worksheets/sheet1.xml", BuildAtasWorksheetXml(BuildAtasStatisticsRows(trades), AtasStatisticsColumnWidths()));
        AddZipEntry(archive, "xl/worksheets/sheet2.xml", BuildAtasWorksheetXml(BuildAtasLogRows(trades), AtasLogColumnWidths()));
        AddZipEntry(archive, "xl/worksheets/sheet3.xml", BuildAtasWorksheetXml(BuildAtasExecutionRows(trades), AtasExecutionColumnWidths()));
    }

    private static string BuildAtasContentTypesXml()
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

    private static string BuildAtasWorkbookXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
               "<sheets>" +
               "<sheet name=\"统计数据\" sheetId=\"1\" r:id=\"rId1\"/>" +
               "<sheet name=\"日志\" sheetId=\"2\" r:id=\"rId2\"/>" +
               "<sheet name=\"交易情况\" sheetId=\"3\" r:id=\"rId3\"/>" +
               "</sheets></workbook>";
    }

    private static string BuildAtasWorkbookRelsXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
               "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
               "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/>" +
               "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet3.xml\"/>" +
               "<Relationship Id=\"rId4\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
               "</Relationships>";
    }

    private static string BuildAtasStylesXml()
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

    private string BuildAtasWorksheetXml(IReadOnlyList<IReadOnlyList<object?>> rows, IReadOnlyDictionary<int, double> widths)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><cols>");
        foreach (var width in widths.OrderBy(x => x.Key))
            sb.Append($"<col min=\"{width.Key}\" max=\"{width.Key}\" width=\"{width.Value.ToString("0.######", CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");

        sb.Append("</cols><sheetData>");
        for (var r = 0; r < rows.Count; r++)
            AppendAtasRow(sb, r + 1, rows[r], r == 0);

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private static void AppendAtasRow(StringBuilder sb, int rowIndex, IReadOnlyList<object?> values, bool header)
    {
        sb.Append($"<row r=\"{rowIndex}\">");
        for (var i = 0; i < values.Count; i++)
            AppendAtasCell(sb, rowIndex, i + 1, values[i], header);

        sb.Append("</row>");
    }

    private static void AppendAtasCell(StringBuilder sb, int rowIndex, int columnIndex, object? value, bool header)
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

    private IReadOnlyList<IReadOnlyList<object?>> BuildAtasStatisticsRows(IReadOnlyList<ReplayTrade> trades)
    {
        var all = BuildAtasStatistics(trades);
        var longs = BuildAtasStatistics(trades.Where(x => x.Side == TradeSide.Long).ToList());
        var shorts = BuildAtasStatistics(trades.Where(x => x.Side == TradeSide.Short).ToList());
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "名称", "总数", "多头头寸", "空头头寸" }
        };

        foreach (var row in AtasStatisticsRowNames())
            rows.Add(new object?[] { row.Label, row.Value(all), row.Value(longs), row.Value(shorts) });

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

    private static AtasStats BuildAtasStatistics(IReadOnlyList<ReplayTrade> trades)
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
                maxDrawdownTime = FormatAtasDateTime(trade.ExitTime ?? trade.EntryTime ?? trade.SignalTime);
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
            LastTradeTime = FormatAtasDateTime(ordered.Max(x => x.ExitTime ?? x.EntryTime ?? x.SignalTime)),
            Commission = 0
        };
    }

    private static IReadOnlyList<(string Label, Func<AtasStats, object?> Value)> AtasStatisticsRowNames()
    {
        return new (string, Func<AtasStats, object?>)[]
        {
            ("交易总笔数", x => x.TradeCount),
            ("总盈亏", x => x.GrossPnl),
            ("净盈亏", x => x.NetPnl),
            ("最大回撤", x => x.MaxDrawdown),
            ("最大回撤日期", x => x.MaxDrawdownTime),
            ("最大相对跌幅", x => x.MaxRelativeDrawdown),
            ("利润系数", x => x.ProfitFactor),
            ("利润率", x => x.Profitability),
            ("盈利的交易", x => x.WinningTrades),
            ("盈利总计", x => x.WinningTotal),
            ("总盈利", x => x.GrossProfit),
            ("平均盈利", x => x.AverageProfit),
            ("亏损的交易", x => x.LosingTrades),
            ("亏损总额", x => x.LosingTotal),
            ("总亏损", x => x.GrossLoss),
            ("平均亏损", x => x.AverageLoss),
            ("胜率", x => x.WinRate),
            ("盈亏比", x => x.PayoffRatio),
            ("总天数", x => x.TotalDays),
            ("盈利天数", x => x.ProfitableDays),
            ("亏损天数", x => x.LosingDays),
            ("盈利日 %", x => x.ProfitableDayPercent),
            ("每日盈亏", x => x.DailyPnl),
            ("最佳交易", x => x.BestTrade),
            ("最差交易", x => x.WorstTrade),
            ("夏普比率", x => x.SharpeRatio),
            ("每日交易次数", x => x.TradesPerDay),
            ("平均交易时长", x => x.AverageDuration),
            ("最大连续盈利", x => x.MaxConsecutiveWins),
            ("最大连续亏损", x => x.MaxConsecutiveLosses),
            ("账户年龄(天)", x => x.AccountAgeDays),
            ("最后交易日期", x => x.LastTradeTime),
            ("手续费", x => x.Commission)
        };
    }

    private IReadOnlyList<IReadOnlyList<object?>> BuildAtasLogRows(IReadOnlyList<ReplayTrade> trades)
    {
        var account = "Replay";
        var symbol = EffectiveAtasExportSymbol();
        var tick = InstrumentTickSize();
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "账户", "品种", "开仓时间", "开仓价", "开仓量", "平仓时间", "平仓价", "平仓量", "价格盈亏", "利润(ticks)", "PnL", "备注" }
        };

        foreach (var trade in trades)
        {
            var direction = Direction(trade.Side);
            var pricePnl = RoundDisplay((trade.ExitPrice!.Value - trade.EntryPrice) * direction);
            var ticks = tick <= 0 ? 0 : RoundDisplay(pricePnl / tick);
            var openQty = trade.Side == TradeSide.Long ? trade.Lots : -trade.Lots;
            var closeQty = -openQty;
            rows.Add(new object?[]
            {
                account,
                symbol,
                FormatAtasDateTime(trade.EntryTime!.Value),
                trade.EntryPrice,
                openQty,
                FormatAtasDateTime(trade.ExitTime!.Value),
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

    private IReadOnlyList<IReadOnlyList<object?>> BuildAtasExecutionRows(IReadOnlyList<ReplayTrade> trades)
    {
        var account = "Replay";
        var symbol = EffectiveAtasExportSymbol();
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "账户", "品种", "时间", "市场ID", "方向", "价格", "交易量", "路径", "手续费" }
        };

        var index = 1;
        foreach (var trade in trades)
        {
            var entrySide = trade.Side == TradeSide.Long ? "Buy" : "Sell";
            var exitSide = trade.Side == TradeSide.Long ? "Sell" : "Buy";
            rows.Add(new object?[]
            {
                account,
                symbol,
                FormatAtasDateTime(trade.EntryTime!.Value),
                $"R{index:000000}-E",
                entrySide,
                trade.EntryPrice,
                trade.Lots,
                null,
                0
            });
            rows.Add(new object?[]
            {
                account,
                symbol,
                FormatAtasDateTime(trade.ExitTime!.Value),
                $"R{index:000000}-X",
                exitSide,
                trade.ExitPrice!.Value,
                trade.Lots,
                null,
                0
            });
            index++;
        }

        return rows;
    }

    private void ImportCsv()
    {
        try
        {
            var importPath = BrowseImportCsvPath();
            if (string.IsNullOrWhiteSpace(importPath))
                return;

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
                return;
            }

            lock (StoreSync)
            {
                var state = LoadStateNoLock();
                state.Trades.RemoveAll(x => x.Instrument == instrument && x.TimeFrame == timeFrame);
                state.Trades.AddRange(importedTrades.OrderBy(x => x.SignalTime));
                SaveStateNoLock(state);
            }

            _pendingLimit = null;
            _pendingManualTarget = null;
            _selectedTradeId = null;
            _lastMessage = backupPath is null
                ? $"Imported {importedTrades.Count} trades"
                : $"Imported {importedTrades.Count} trades. Backup: {backupPath}";
        }
        catch (Exception ex)
        {
            _lastMessage = $"Import failed: {ex.Message}";
        }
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
        var records = ParseCsvRecords(File.ReadAllText(path, Encoding.UTF8));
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
                SignalBar = ResolveBar(signalTime),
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
                Note1 = FirstNonEmptyField(row, headerByName, "replayNote1", "\u5907\u6ce81"),
                Note2 = FirstNonEmptyField(row, headerByName, "replayNote2", "\u5907\u6ce82"),
                Note3 = FirstNonEmptyField(row, headerByName, "replayNote3", "\u5907\u6ce83")
            };

            trade.PnlMoney = trade.ExitPrice.HasValue
                ? RoundDisplay((trade.ExitPrice.Value - trade.EntryPrice) * Direction(trade.Side) * trade.PointValue * trade.Lots)
                : 0;

            if (string.IsNullOrWhiteSpace(trade.TimeZone))
                trade.TimeZone = string.IsNullOrWhiteSpace(TimeZoneLabel) ? "UTC+8" : TimeZoneLabel.Trim();

            trades.Add(trade);
        }

        return trades;
    }

    private static List<string[]> ParseCsvRecords(string text)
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

    private Dictionary<string, (string Overview, string Detail, string Footprint)> ExportTradeScreenshots(string csvPath, IReadOnlyList<ReplayTrade> trades)
    {
        var screenshots = new Dictionary<string, (string Overview, string Detail, string Footprint)>(StringComparer.Ordinal);
        if (trades.Count == 0)
            return screenshots;

        var root = Path.Combine(
            Path.GetDirectoryName(csvPath)!,
            $"{Path.GetFileNameWithoutExtension(csvPath)}-screenshots");
        Directory.CreateDirectory(root);

        var channels = LoadDrawingChannels();
        var bigTradeLines = LoadBigTradeLines();
        for (var i = 0; i < trades.Count; i++)
        {
            var trade = trades[i];
            var stem = $"{i + 1:000}_{SanitizeFilePart(trade.SignalTime.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture))}_{trade.Id[..Math.Min(8, trade.Id.Length)]}";
            var overviewPath = Path.Combine(root, $"{stem}_overview.png");
            var detailPath = Path.Combine(root, $"{stem}_detail.png");
            var footprintPath = Path.Combine(root, $"{stem}_footprint.png");
            SaveTradeScreenshot(overviewPath, trade, channels, bigTradeLines, isDetail: false);
            SaveTradeScreenshot(detailPath, trade, channels, bigTradeLines, isDetail: true);
            SaveFootprintScreenshot(footprintPath, trade, channels, bigTradeLines);
            screenshots[trade.Id] = (overviewPath, detailPath, footprintPath);
        }

        return screenshots;
    }

    private void SaveTradeScreenshot(string path, ReplayTrade trade, IReadOnlyList<DrawingChannelSnapshot> channels, IReadOnlyList<BigTradeLineSnapshot> bigTradeLines, bool isDetail)
    {
        var width = Math.Clamp(ScreenshotWidth, 800, 2600);
        var height = Math.Clamp(ScreenshotHeight, 500, 1800);

        if (!TryResolveExactBar(trade.SignalTime, out var signalBar))
        {
            SaveUnavailableScreenshot(path, trade, width, height, isDetail, "Signal candle is not loaded in the current chart history.");
            return;
        }

        var firstBar = Math.Max(0, signalBar - (isDetail ? DetailBarsBefore : OverviewBarsBefore));
        var lastBar = Math.Min(_lastCalculatedBar, signalBar + (isDetail ? DetailBarsAfter : OverviewBarsAfter));
        if (trade.ExitTime.HasValue)
            lastBar = Math.Min(_lastCalculatedBar, Math.Max(lastBar, ResolveBarForScreenshot(trade.ExitTime.Value, signalBar) + 2));

        if (lastBar < firstBar)
            lastBar = firstBar;

        var candles = LoadCandleSnapshots(firstBar, lastBar);
        if (candles.Count == 0)
        {
            SaveUnavailableScreenshot(path, trade, width, height, isDetail, "No candle data is loaded for this screenshot window.");
            return;
        }

        using var bitmap = new Bitmap(width, height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var canvas = new Rectangle(0, 0, width, height);
        var chart = Rectangle.FromLTRB(74, 54, width - 112, height - 72);
        using var background = new SolidBrush(Color.FromArgb(255, 18, 21, 26));
        graphics.FillRectangle(background, canvas);

        var visibleChannels = channels
            .Where(x => PriceRangesOverlap(x.LowPrice, x.HighPrice, candles.Min(c => c.Low), candles.Max(c => c.High)))
            .ToList();
        var priceLow = candles.Min(x => x.Low);
        var priceHigh = candles.Max(x => x.High);
        IncludeTradePrices(trade, ref priceLow, ref priceHigh);
        foreach (var channel in visibleChannels)
        {
            priceLow = Math.Min(priceLow, channel.LowPrice);
            priceHigh = Math.Max(priceHigh, channel.HighPrice);
        }

        var visibleBigTradeLines = bigTradeLines
            .Where(x => IsVisibleBigTradeLine(x, firstBar, lastBar, candles.First().Time, candles.Last().Time, priceLow, priceHigh))
            .ToList();
        foreach (var line in visibleBigTradeLines)
        {
            priceLow = Math.Min(priceLow, line.Price);
            priceHigh = Math.Max(priceHigh, line.Price);
        }

        var padding = Math.Max(InstrumentTickSize() * 4, (priceHigh - priceLow) * 0.08m);
        priceLow -= padding;
        priceHigh += padding;
        if (priceHigh <= priceLow)
            priceHigh = priceLow + InstrumentTickSize() * 10;

        DrawScreenshotFrame(graphics, chart, trade, isDetail);
        DrawGrid(graphics, chart, priceLow, priceHigh);
        DrawDrawingChannels(graphics, chart, priceLow, priceHigh, visibleChannels);
        DrawScreenshotCandles(graphics, chart, candles, priceLow, priceHigh, isDetail);
        DrawBigTradeLines(graphics, chart, priceLow, priceHigh, firstBar, lastBar, visibleBigTradeLines);
        var tradeEndBar = trade.ExitTime.HasValue ? ResolveBarForScreenshot(trade.ExitTime.Value, signalBar) : lastBar;
        DrawScreenshotTrade(graphics, chart, trade, priceLow, priceHigh, firstBar, lastBar, signalBar, tradeEndBar);
        DrawScreenshotTimeFooter(graphics, chart, trade, candles);

        bitmap.Save(path, ImageFormat.Png);
    }

    private void SaveFootprintScreenshot(string path, ReplayTrade trade, IReadOnlyList<DrawingChannelSnapshot> channels, IReadOnlyList<BigTradeLineSnapshot> bigTradeLines)
    {
        var width = Math.Clamp(ScreenshotWidth, 900, 2600);
        var height = Math.Clamp(ScreenshotHeight, 620, 1800);

        if (!TryResolveExactBar(trade.SignalTime, out var signalBar))
        {
            SaveUnavailableScreenshot(path, trade, width, height, isDetail: true, "Signal candle is not loaded in the current chart history.");
            return;
        }

        var firstBar = Math.Max(0, signalBar - 1);
        var lastBar = Math.Min(_lastCalculatedBar, signalBar + 1);

        if (lastBar < firstBar)
            lastBar = firstBar;

        var candles = LoadCandleSnapshots(firstBar, lastBar);
        if (candles.Count == 0)
        {
            SaveUnavailableScreenshot(path, trade, width, height, isDetail: true, "No candle data is loaded for this footprint window.");
            return;
        }

        using var bitmap = new Bitmap(width, height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var canvas = new Rectangle(0, 0, width, height);
        var chart = Rectangle.FromLTRB(70, 54, width - 104, height - 64);
        using var background = new SolidBrush(Color.FromArgb(255, 18, 21, 26));
        graphics.FillRectangle(background, canvas);

        var priceLow = candles.Min(x => x.Low);
        var priceHigh = candles.Max(x => x.High);

        var visibleChannels = channels
            .Where(x => PriceRangesOverlap(x.LowPrice, x.HighPrice, priceLow, priceHigh))
            .ToList();

        var visibleBigTradeLines = bigTradeLines
            .Where(x => IsVisibleBigTradeLine(x, firstBar, lastBar, candles.First().Time, candles.Last().Time, priceLow, priceHigh))
            .ToList();

        var padding = Math.Max(InstrumentTickSize() * 2, (priceHigh - priceLow) * 0.04m);
        priceLow -= padding;
        priceHigh += padding;
        if (priceHigh <= priceLow)
            priceHigh = priceLow + InstrumentTickSize() * 10;

        DrawScreenshotFrame(graphics, chart, trade, isDetail: true, "footprint");
        DrawGrid(graphics, chart, priceLow, priceHigh);
        DrawFootprintReferenceChannels(graphics, chart, priceLow, priceHigh, visibleChannels);
        DrawFootprintCandles(graphics, chart, candles, priceLow, priceHigh);
        DrawFootprintBigTradeReferences(graphics, chart, priceLow, priceHigh, visibleBigTradeLines);
        DrawFootprintTradeLevels(graphics, chart, trade, priceLow, priceHigh);
        DrawScreenshotTimeFooter(graphics, chart, trade, candles);

        bitmap.Save(path, ImageFormat.Png);
    }

    private static void SaveUnavailableScreenshot(string path, ReplayTrade trade, int width, int height, bool isDetail, string message)
    {
        using var bitmap = new Bitmap(width, height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        graphics.Clear(Color.FromArgb(255, 18, 21, 26));

        using var titleFont = new Font("Segoe UI", 12, FontStyle.Bold);
        using var textFont = new Font("Segoe UI", 10, FontStyle.Regular);
        using var titleBrush = new SolidBrush(Color.FromArgb(238, 244, 246, 248));
        using var mutedBrush = new SolidBrush(Color.FromArgb(190, 210, 216, 224));
        using var borderPen = new Pen(Color.FromArgb(110, 210, 220, 230), 1);

        var chart = Rectangle.FromLTRB(74, 54, width - 112, height - 72);
        graphics.DrawRectangle(borderPen, chart);
        graphics.DrawString($"{trade.Instrument} {trade.TimeFrame} {trade.Side} {trade.Mode} {TargetModeLabel(trade.TargetMode)} {ResultLabel(trade.Result)} {trade.RMultiple:0.##}R", titleFont, titleBrush, chart.Left, 18);
        graphics.DrawString(isDetail ? "detail" : "overview", textFont, mutedBrush, chart.Right - 76, 22);
        graphics.DrawString(message, textFont, mutedBrush, chart.Left + 20, chart.Top + 28);
        graphics.DrawString($"Signal time: {trade.SignalTime:yyyy-MM-dd HH:mm:ss}", textFont, mutedBrush, chart.Left + 20, chart.Top + 56);
        graphics.DrawString("Load/scroll the chart to include this date, then export again.", textFont, mutedBrush, chart.Left + 20, chart.Top + 84);

        bitmap.Save(path, ImageFormat.Png);
    }

    private List<CandleSnapshot> LoadCandleSnapshots(int firstBar, int lastBar)
    {
        var candles = new List<CandleSnapshot>();
        for (var bar = firstBar; bar <= lastBar; bar++)
        {
            var candle = GetCandle(bar);
            if (candle is null)
                continue;

            var snapshot = new CandleSnapshot
            {
                Bar = bar,
                Time = candle.Time,
                Open = candle.Open,
                High = candle.High,
                Low = candle.Low,
                Close = candle.Close
            };

            snapshot.PriceLevels.AddRange(ReadPriceLevels(candle));
            candles.Add(snapshot);
        }

        return candles;
    }

    private List<PriceLevelSnapshot> ReadPriceLevels(IndicatorCandle candle)
    {
        var levels = ReadPriceLevelsFromApi(candle);
        if (levels.Count > 0)
            return NormalizePriceLevels(levels);

        foreach (var memberName in new[] { "PriceVolumeInfo", "PriceLevels", "Levels", "Trades", "ClusterItems" })
        {
            var value = TryReadMemberValue(candle, memberName);
            if (value is IEnumerable enumerable and not string)
                ReadPriceLevelsFromEnumerable(enumerable, levels);

            if (levels.Count > 0)
                break;
        }

        return NormalizePriceLevels(levels);
    }

    private static List<PriceLevelSnapshot> ReadPriceLevelsFromApi(IndicatorCandle candle)
    {
        var levels = new List<PriceLevelSnapshot>();
        try
        {
            foreach (var level in candle.GetAllPriceLevels())
            {
                levels.Add(new PriceLevelSnapshot
                {
                    Price = level.Price,
                    Bid = level.Bid,
                    Ask = level.Ask,
                    Delta = level.Ask - level.Bid,
                    HasData = level.Bid > 0 || level.Ask > 0
                });
            }
        }
        catch
        {
            return new List<PriceLevelSnapshot>();
        }

        return levels;
    }

    private static List<PriceLevelSnapshot> NormalizePriceLevels(IEnumerable<PriceLevelSnapshot> levels)
    {
        return levels
            .Where(x => x.HasData)
            .GroupBy(x => x.Price)
            .Select(x => new PriceLevelSnapshot
            {
                Price = x.Key,
                Bid = x.Sum(v => v.Bid),
                Ask = x.Sum(v => v.Ask),
                Delta = x.Sum(v => v.Delta),
                HasData = true
            })
            .OrderByDescending(x => x.Price)
            .ToList();
    }

    private static void ReadPriceLevelsFromEnumerable(IEnumerable enumerable, List<PriceLevelSnapshot> levels)
    {
        foreach (var item in enumerable)
        {
            if (item is null)
                continue;

            var price = TryReadDecimal(item, "Price");
            var bid = TryReadDecimal(item, "Bid") ?? TryReadDecimal(item, "BidVolume") ?? TryReadDecimal(item, "Sell");
            var ask = TryReadDecimal(item, "Ask") ?? TryReadDecimal(item, "AskVolume") ?? TryReadDecimal(item, "Buy");
            var delta = TryReadDecimal(item, "Delta") ?? ((ask ?? 0m) - (bid ?? 0m));
            if (!price.HasValue)
                continue;

            levels.Add(new PriceLevelSnapshot
            {
                Price = price.Value,
                Bid = bid ?? 0m,
                Ask = ask ?? 0m,
                Delta = delta,
                HasData = bid.HasValue || ask.HasValue
            });
        }
    }

    private static void DrawScreenshotFrame(Graphics graphics, Rectangle chart, ReplayTrade trade, bool isDetail, string? label = null)
    {
        using var chartBrush = new SolidBrush(Color.FromArgb(255, 24, 28, 34));
        using var borderPen = new Pen(Color.FromArgb(110, 210, 220, 230), 1);
        graphics.FillRectangle(chartBrush, chart);
        graphics.DrawRectangle(borderPen, chart);

        using var titleFont = new Font("Segoe UI", 12, FontStyle.Bold);
        using var smallFont = new Font("Segoe UI", 9, FontStyle.Regular);
        using var titleBrush = new SolidBrush(Color.FromArgb(238, 244, 246, 248));
        using var mutedBrush = new SolidBrush(Color.FromArgb(180, 210, 216, 224));
        var title = $"{trade.Instrument} {trade.TimeFrame} {trade.Side} {trade.Mode} {TargetModeLabel(trade.TargetMode)} {ResultLabel(trade.Result)} {trade.RMultiple:0.##}R";
        graphics.DrawString(title, titleFont, titleBrush, chart.Left, 18);
        graphics.DrawString(label ?? (isDetail ? "detail" : "overview"), smallFont, mutedBrush, chart.Right - 90, 22);
    }

    private static void DrawGrid(Graphics graphics, Rectangle chart, decimal priceLow, decimal priceHigh)
    {
        using var gridPen = new Pen(Color.FromArgb(42, 210, 220, 230), 1);
        using var textBrush = new SolidBrush(Color.FromArgb(150, 218, 224, 230));
        using var font = new Font("Segoe UI", 8, FontStyle.Regular);
        for (var i = 0; i <= 6; i++)
        {
            var y = chart.Top + (int)Math.Round(chart.Height * i / 6.0);
            graphics.DrawLine(gridPen, chart.Left, y, chart.Right, y);
            var price = priceHigh - (priceHigh - priceLow) * i / 6m;
            graphics.DrawString(FormatPrice(price), font, textBrush, chart.Right + 6, y - 7);
        }
    }

    private static void DrawScreenshotTimeFooter(Graphics graphics, Rectangle chart, ReplayTrade trade, IReadOnlyList<CandleSnapshot> candles)
    {
        if (candles.Count == 0)
            return;

        using var font = new Font("Segoe UI", 8, FontStyle.Regular);
        using var strongFont = new Font("Segoe UI", 8, FontStyle.Bold);
        using var mutedBrush = new SolidBrush(Color.FromArgb(175, 210, 216, 224));
        using var strongBrush = new SolidBrush(Color.FromArgb(235, 244, 246, 248));

        var y = chart.Bottom + 12;
        var first = candles.First().Time;
        var last = candles.Last().Time;
        graphics.DrawString($"{first:yyyy-MM-dd HH:mm}  ->  {last:HH:mm}", font, mutedBrush, chart.Left, y);

        var entryText = trade.EntryTime.HasValue ? trade.EntryTime.Value.ToString("HH:mm", CultureInfo.InvariantCulture) : "--";
        var exitText = trade.ExitTime.HasValue ? trade.ExitTime.Value.ToString("HH:mm", CultureInfo.InvariantCulture) : "--";
        var tradeText = $"Signal {trade.SignalTime:HH:mm}   Entry {entryText}   Exit {exitText}";
        var size = graphics.MeasureString(tradeText, strongFont);
        graphics.DrawString(tradeText, strongFont, strongBrush, chart.Left + Math.Max(0, (chart.Width - size.Width) / 2f), y);
    }

    private static void DrawDrawingChannels(Graphics graphics, Rectangle chart, decimal priceLow, decimal priceHigh, IReadOnlyList<DrawingChannelSnapshot> channels)
    {
        using var font = new Font("Segoe UI", 8, FontStyle.Bold);
        foreach (var channel in channels)
        {
            var y1 = PriceToY(channel.FirstPrice, priceHigh, priceLow, chart);
            var y2 = PriceToY(channel.SecondPrice, priceHigh, priceLow, chart);
            var top = Math.Min(y1, y2);
            var bottom = Math.Max(y1, y2);
            if (bottom < chart.Top || top > chart.Bottom)
                continue;

            top = Math.Clamp(top, chart.Top, chart.Bottom);
            bottom = Math.Clamp(bottom, chart.Top, chart.Bottom);
            if (bottom == top)
                bottom = Math.Min(chart.Bottom, top + 2);

            using var fill = new SolidBrush(Color.FromArgb(Math.Clamp((int)channel.BackgroundColor.A, 28, 96), channel.BackgroundColor));
            using var pen = new Pen(Color.FromArgb(220, channel.LineColor), 2);
            graphics.FillRectangle(fill, Rectangle.FromLTRB(chart.Left, top, chart.Right, bottom));
            graphics.DrawLine(pen, chart.Left, y1, chart.Right, y1);
            graphics.DrawLine(pen, chart.Left, y2, chart.Right, y2);

            var label = string.IsNullOrWhiteSpace(channel.Annotation)
                ? $"{FormatPrice(channel.HighPrice)} / {FormatPrice(channel.LowPrice)}"
                : channel.Annotation!;
            DrawTextBadge(graphics, label, font, channel.LineColor, chart.Left + 8, top + 3);
        }
    }

    private static void DrawBigTradeLines(Graphics graphics, Rectangle chart, decimal priceLow, decimal priceHigh, int firstBar, int lastBar, IReadOnlyList<BigTradeLineSnapshot> lines)
    {
        if (lines.Count == 0)
            return;

        using var font = new Font("Segoe UI", 7, FontStyle.Bold);
        var labelRows = new Dictionary<int, int>();
        foreach (var line in lines.OrderBy(x => x.Price))
        {
            var y = PriceToY(line.Price, priceHigh, priceLow, chart);
            if (y < chart.Top - 6 || y > chart.Bottom + 6)
                continue;

            var sourceBar = Math.Clamp(line.SourceBar, firstBar, lastBar);
            var x1 = BarToScreenshotX(sourceBar, firstBar, lastBar, chart);
            var color = SafeColorFromArgb(line.ColorArgb, Color.FromArgb(255, 25, 118, 210));
            using var pen = new Pen(Color.FromArgb(235, color), 2);
            graphics.DrawLine(pen, x1, y, chart.Right, y);

            if (line.SourceBar >= firstBar && line.SourceBar <= lastBar)
            {
                using var dotBrush = new SolidBrush(Color.FromArgb(245, color));
                graphics.FillEllipse(dotBrush, x1 - 3, y - 3, 6, 6);
            }

            var rowKey = Math.Clamp(y / 12, -10000, 10000);
            labelRows.TryGetValue(rowKey, out var labelRow);
            labelRows[rowKey] = labelRow + 1;
            var label = $"{line.SourceTimeFrame} {line.Mode} {line.Volume:0}";
            var labelX = Math.Min(chart.Right - 112, Math.Max(x1 + 4, chart.Left + 4));
            DrawTextBadge(graphics, label, font, color, labelX, y - 18 - labelRow * 14);
        }
    }

    private static void DrawFootprintReferenceChannels(Graphics graphics, Rectangle chart, decimal priceLow, decimal priceHigh, IReadOnlyList<DrawingChannelSnapshot> channels)
    {
        foreach (var channel in channels)
        {
            var y1 = PriceToY(channel.FirstPrice, priceHigh, priceLow, chart);
            var y2 = PriceToY(channel.SecondPrice, priceHigh, priceLow, chart);
            var top = Math.Min(y1, y2);
            var bottom = Math.Max(y1, y2);
            if (bottom < chart.Top || top > chart.Bottom)
                continue;

            top = Math.Clamp(top, chart.Top, chart.Bottom);
            bottom = Math.Clamp(bottom, chart.Top, chart.Bottom);
            using var fill = new SolidBrush(Color.FromArgb(22, channel.BackgroundColor));
            using var pen = new Pen(Color.FromArgb(90, channel.LineColor), 1);
            graphics.FillRectangle(fill, Rectangle.FromLTRB(chart.Left, top, chart.Right, Math.Max(top + 1, bottom)));
            graphics.DrawLine(pen, chart.Left, y1, chart.Right, y1);
            graphics.DrawLine(pen, chart.Left, y2, chart.Right, y2);
        }
    }

    private static void DrawFootprintBigTradeReferences(Graphics graphics, Rectangle chart, decimal priceLow, decimal priceHigh, IReadOnlyList<BigTradeLineSnapshot> lines)
    {
        using var font = new Font("Segoe UI", 7, FontStyle.Bold);
        foreach (var line in lines.OrderByDescending(x => x.Volume).Take(4))
        {
            var y = PriceToY(line.Price, priceHigh, priceLow, chart);
            if (y < chart.Top - 6 || y > chart.Bottom + 6)
                continue;

            var color = SafeColorFromArgb(line.ColorArgb, Color.FromArgb(255, 226, 138, 0));
            using var pen = new Pen(Color.FromArgb(135, color), 1);
            graphics.DrawLine(pen, chart.Left, y, chart.Right, y);
            DrawTextBadge(graphics, $"{line.Mode} {line.Volume:0}", font, color, chart.Left + 8, y - 12);
        }
    }

    private static void DrawFootprintTradeLevels(Graphics graphics, Rectangle chart, ReplayTrade trade, decimal priceLow, decimal priceHigh)
    {
        using var font = new Font("Segoe UI", 7, FontStyle.Bold);
        DrawFootprintTradeLevel(graphics, chart, priceLow, priceHigh, trade.EntryPrice, "E", Color.WhiteSmoke, font);
        DrawFootprintTradeLevel(graphics, chart, priceLow, priceHigh, trade.TargetPrice, "TP", Color.FromArgb(70, 220, 130), font);
        DrawFootprintTradeLevel(graphics, chart, priceLow, priceHigh, trade.StopPrice, "SL", Color.FromArgb(245, 100, 100), font);
    }

    private static void DrawFootprintTradeLevel(Graphics graphics, Rectangle chart, decimal priceLow, decimal priceHigh, decimal price, string label, Color color, Font font)
    {
        if (price < priceLow || price > priceHigh)
            return;

        var y = PriceToY(price, priceHigh, priceLow, chart);
        using var pen = new Pen(Color.FromArgb(150, color), 1);
        graphics.DrawLine(pen, chart.Left, y, chart.Right, y);
        DrawTextBadge(graphics, $"{label} {FormatPrice(price)}", font, color, chart.Right - 78, y - 12);
    }

    private static void DrawFootprintCandles(Graphics graphics, Rectangle chart, IReadOnlyList<CandleSnapshot> candles, decimal priceLow, decimal priceHigh)
    {
        if (candles.Count == 0)
            return;

        var maxLevelVolume = candles
            .SelectMany(x => x.PriceLevels)
            .Select(x => Math.Max(x.Bid, x.Ask))
            .DefaultIfEmpty(1m)
            .Max();
        if (maxLevelVolume <= 0)
            maxLevelVolume = 1m;

        using var priceFont = new Font("Consolas", 9, FontStyle.Bold);
        using var outlinePen = new Pen(Color.FromArgb(135, 235, 238, 242), 1);
        using var upBodyPen = new Pen(Color.FromArgb(235, 36, 170, 100), 2);
        using var downBodyPen = new Pen(Color.FromArgb(235, 225, 70, 78), 2);
        using var candleFill = new SolidBrush(Color.FromArgb(28, 238, 242, 246));

        var slot = chart.Width / (double)Math.Max(candles.Count, 1);
        for (var i = 0; i < candles.Count; i++)
        {
            var candle = candles[i];
            var centerX = chart.Left + (int)Math.Round((i + 0.5) * slot);
            var candleWidth = Math.Clamp((int)Math.Round(slot * 0.72), 180, 280);
            var left = centerX - candleWidth / 2;
            var right = centerX + candleWidth / 2;
            var bidRight = centerX - 14;
            var askLeft = centerX + 14;
            var highY = PriceToY(candle.High, priceHigh, priceLow, chart);
            var lowY = PriceToY(candle.Low, priceHigh, priceLow, chart);
            var openY = PriceToY(candle.Open, priceHigh, priceLow, chart);
            var closeY = PriceToY(candle.Close, priceHigh, priceLow, chart);
            var up = candle.Close >= candle.Open;

            var bodyPen = up ? upBodyPen : downBodyPen;
            graphics.FillRectangle(candleFill, Rectangle.FromLTRB(left, highY, right, lowY));
            graphics.DrawLine(outlinePen, centerX, highY, centerX, lowY);
            graphics.DrawRectangle(outlinePen, Rectangle.FromLTRB(left, Math.Min(openY, closeY), right, Math.Max(openY, closeY)));
            graphics.DrawLine(bodyPen, centerX, openY, centerX, closeY);

            var lastLevelY = int.MinValue;
            foreach (var level in candle.PriceLevels)
            {
                var y = PriceToY(level.Price, priceHigh, priceLow, chart);
                if (y < chart.Top + 4 || y > chart.Bottom - 10)
                    continue;

                if (Math.Abs(y - lastLevelY) < 15)
                    continue;

                lastLevelY = y;
                var bidWidth = (int)Math.Round((double)(level.Bid / maxLevelVolume) * (candleWidth * 0.26));
                var askWidth = (int)Math.Round((double)(level.Ask / maxLevelVolume) * (candleWidth * 0.26));
                using var bidBar = new SolidBrush(Color.FromArgb(95, 155, 38, 54));
                using var askBar = new SolidBrush(Color.FromArgb(95, 30, 185, 105));
                using var bidText = new SolidBrush(Color.FromArgb(245, 255, 104, 116));
                using var askText = new SolidBrush(Color.FromArgb(245, 82, 226, 144));

                graphics.FillRectangle(bidBar, bidRight - bidWidth, y - 5, bidWidth, 10);
                graphics.FillRectangle(askBar, askLeft, y - 5, askWidth, 10);

                var bid = ((int)level.Bid).ToString(CultureInfo.InvariantCulture);
                var ask = ((int)level.Ask).ToString(CultureInfo.InvariantCulture);
                var bidSize = graphics.MeasureString(bid, priceFont);
                graphics.DrawString(bid, priceFont, bidText, bidRight - bidSize.Width - 2, y - 7);
                graphics.DrawString(ask, priceFont, askText, askLeft + 2, y - 7);
            }
        }
    }

    private void DrawScreenshotCandles(Graphics graphics, Rectangle chart, IReadOnlyList<CandleSnapshot> candles, decimal priceLow, decimal priceHigh, bool isDetail)
    {
        if (candles.Count == 0)
            return;

        var slot = chart.Width / (double)Math.Max(candles.Count, 1);
        for (var i = 0; i < candles.Count; i++)
        {
            var candle = candles[i];
            var x = chart.Left + (int)Math.Round((i + 0.5) * slot);
            var bodyHalf = Math.Max(2, (int)Math.Round(slot * (isDetail ? 0.27 : 0.20)));
            var highY = PriceToY(candle.High, priceHigh, priceLow, chart);
            var lowY = PriceToY(candle.Low, priceHigh, priceLow, chart);
            var openY = PriceToY(candle.Open, priceHigh, priceLow, chart);
            var closeY = PriceToY(candle.Close, priceHigh, priceLow, chart);
            var up = candle.Close >= candle.Open;
            var color = up ? Color.FromArgb(235, 40, 170, 100) : Color.FromArgb(235, 225, 70, 78);

            using var pen = new Pen(color, 1.5f);
            using var brush = new SolidBrush(Color.FromArgb(up ? 210 : 235, color));
            graphics.DrawLine(pen, x, highY, x, lowY);
            var body = Rectangle.FromLTRB(x - bodyHalf, Math.Min(openY, closeY), x + bodyHalf, Math.Max(openY, closeY));
            if (body.Height < 2)
                body.Height = 2;
            graphics.FillRectangle(brush, body);
            graphics.DrawRectangle(pen, body);

        }
    }

    private static void DrawFootprintApproximation(Graphics graphics, Rectangle chart, CandleSnapshot candle, int x, int bodyHalf, decimal priceLow, decimal priceHigh)
    {
        if (candle.PriceLevels.Count == 0)
            return;

        using var font = new Font("Consolas", 7, FontStyle.Regular);
        var leftX = x - bodyHalf - 42;
        var rightX = x + bodyHalf + 8;
        foreach (var level in candle.PriceLevels)
        {
            var y = PriceToY(level.Price, priceHigh, priceLow, chart) - 5;
            if (y < chart.Top || y > chart.Bottom - 10)
                continue;

            var deltaColor = level.Delta >= 0 ? Color.FromArgb(215, 76, 190, 118) : Color.FromArgb(215, 235, 88, 92);
            using var bidBrush = new SolidBrush(Color.FromArgb(190, 235, 105, 105));
            using var askBrush = new SolidBrush(Color.FromArgb(190, 85, 205, 135));
            using var deltaBrush = new SolidBrush(deltaColor);
            graphics.DrawString(((int)level.Bid).ToString(CultureInfo.InvariantCulture), font, bidBrush, leftX, y);
            graphics.DrawString(((int)level.Ask).ToString(CultureInfo.InvariantCulture), font, askBrush, rightX, y);
            graphics.DrawString(((int)level.Delta).ToString(CultureInfo.InvariantCulture), font, deltaBrush, x - 13, y + 8);
        }
    }

    private static void DrawScreenshotTrade(Graphics graphics, Rectangle chart, ReplayTrade trade, decimal priceLow, decimal priceHigh, int firstBar, int lastBar, int signalBar, int tradeEndBar)
    {
        var x1 = BarToScreenshotX(signalBar, firstBar, lastBar, chart);
        var exitBar = Math.Clamp(tradeEndBar, firstBar, lastBar);
        var x2 = BarToScreenshotX(exitBar, firstBar, lastBar, chart);
        var entryY = PriceToY(trade.EntryPrice, priceHigh, priceLow, chart);
        var targetY = PriceToY(trade.TargetPrice, priceHigh, priceLow, chart);
        var stopY = PriceToY(trade.StopPrice, priceHigh, priceLow, chart);

        using var entryPen = new Pen(Color.FromArgb(245, 240, 240, 240), 2);
        using var targetPen = new Pen(Color.FromArgb(230, 48, 190, 105), 2);
        using var stopPen = new Pen(Color.FromArgb(230, 235, 76, 82), 2);
        using var profitFill = new SolidBrush(Color.FromArgb(38, 45, 170, 95));
        using var lossFill = new SolidBrush(Color.FromArgb(42, 215, 70, 80));
        using var font = new Font("Segoe UI", 8, FontStyle.Bold);

        graphics.FillRectangle(profitFill, Rectangle.FromLTRB(x1, Math.Min(entryY, targetY), x2, Math.Max(entryY, targetY)));
        graphics.FillRectangle(lossFill, Rectangle.FromLTRB(x1, Math.Min(entryY, stopY), x2, Math.Max(entryY, stopY)));
        graphics.DrawLine(entryPen, x1, entryY, x2, entryY);
        graphics.DrawLine(targetPen, x1, targetY, x2, targetY);
        graphics.DrawLine(stopPen, x1, stopY, x2, stopY);
        DrawTextBadge(graphics, $"E {FormatPrice(trade.EntryPrice)}", font, Color.WhiteSmoke, x2 + 4, entryY - 12);
        DrawTextBadge(graphics, $"TP {FormatPrice(trade.TargetPrice)}", font, Color.FromArgb(70, 220, 130), x2 + 4, targetY - 12);
        DrawTextBadge(graphics, $"SL {FormatPrice(trade.StopPrice)}", font, Color.FromArgb(245, 100, 100), x2 + 4, stopY - 12);
    }

    private static void DrawTextBadge(Graphics graphics, string text, Font font, Color color, int x, int y)
    {
        var size = graphics.MeasureString(text, font);
        var rect = new Rectangle(x, y, (int)Math.Ceiling(size.Width) + 8, (int)Math.Ceiling(size.Height) + 4);
        using var fill = new SolidBrush(Color.FromArgb(190, 18, 21, 26));
        using var border = new Pen(Color.FromArgb(160, color), 1);
        using var brush = new SolidBrush(color);
        graphics.FillRectangle(fill, rect);
        graphics.DrawRectangle(border, rect);
        graphics.DrawString(text, font, brush, x + 4, y + 2);
    }

    private static Color SafeColorFromArgb(int argb, Color fallback)
    {
        try
        {
            var color = Color.FromArgb(argb);
            return color.A == 0 ? fallback : color;
        }
        catch
        {
            return fallback;
        }
    }

    private static void IncludeTradePrices(ReplayTrade trade, ref decimal priceLow, ref decimal priceHigh)
    {
        priceLow = Math.Min(priceLow, Math.Min(trade.EntryPrice, Math.Min(trade.StopPrice, trade.TargetPrice)));
        priceHigh = Math.Max(priceHigh, Math.Max(trade.EntryPrice, Math.Max(trade.StopPrice, trade.TargetPrice)));
    }

    private static bool PriceRangesOverlap(decimal lowA, decimal highA, decimal lowB, decimal highB)
    {
        return highA >= lowB && lowA <= highB;
    }

    private static int BarToScreenshotX(int bar, int firstBar, int lastBar, Rectangle chart)
    {
        var count = Math.Max(1, lastBar - firstBar + 1);
        var index = Math.Clamp(bar - firstBar, 0, count - 1);
        return chart.Left + (int)Math.Round((index + 0.5) * chart.Width / count);
    }

    private static string SanitizeFilePart(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray();
        return new string(chars);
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

    private List<DrawingChannelSnapshot> LoadDrawingChannels()
    {
        var drawingObjects = ChartInfo?.DrawingObjectsListInfo;
        if (drawingObjects is null)
            return new List<DrawingChannelSnapshot>();

        var value = TryReadMemberValue(drawingObjects, "HorizontalChannels");
        if (value is not IEnumerable enumerable)
            return new List<DrawingChannelSnapshot>();

        var channels = new List<DrawingChannelSnapshot>();
        foreach (var item in enumerable)
        {
            if (item is null)
                continue;

            var firstPrice = TryReadDecimal(item, "FirstPrice");
            var secondPrice = TryReadDecimal(item, "SecondPrice");
            if (!firstPrice.HasValue || !secondPrice.HasValue)
                continue;

            channels.Add(new DrawingChannelSnapshot
            {
                FirstPrice = firstPrice.Value,
                SecondPrice = secondPrice.Value,
                LineColor = TryReadColor(TryReadMemberValue(item, "Pen"), "Color") ?? Color.FromArgb(230, 96, 96, 255),
                BackgroundColor = TryReadColor(item, "Background") ?? Color.FromArgb(48, 96, 96, 255),
                Annotation = TryReadAnnotation(item)
            });
        }

        return channels;
    }

    private List<BigTradeLineSnapshot> LoadBigTradeLines()
    {
        var path = BigTradeLinesStorePath();
        if (!File.Exists(path))
            return new List<BigTradeLineSnapshot>();

        try
        {
            var state = JsonSerializer.Deserialize<BigTradeLinesStoreState>(File.ReadAllText(path), JsonOptions);
            var instrument = InstrumentKey();
            return state?.Lines
                .Where(x => x.Instrument == instrument)
                .Where(x => !x.Hidden)
                .Where(x => IsDirectionalBigTradeMode(x.Mode))
                .Select(NormalizeBigTradeLine)
                .ToList() ?? new List<BigTradeLineSnapshot>();
        }
        catch
        {
            return new List<BigTradeLineSnapshot>();
        }
    }

    private bool IsVisibleBigTradeLine(BigTradeLineSnapshot line, int firstBar, int lastBar, DateTime firstTime, DateTime lastTime, decimal visibleLow, decimal visibleHigh)
    {
        if (line.Price < visibleLow || line.Price > visibleHigh)
            return false;

        if (line.BarTime > lastTime)
            return false;

        line.SourceBar = line.BarTime <= firstTime
            ? firstBar
            : Math.Clamp(ResolveBar(line.BarTime), firstBar, lastBar);

        return line.SourceBar <= lastBar;
    }

    private static bool IsDirectionalBigTradeMode(string mode)
    {
        return mode.Equals("Buy", StringComparison.OrdinalIgnoreCase) ||
               mode.Equals("Sell", StringComparison.OrdinalIgnoreCase);
    }

    private static BigTradeLineSnapshot NormalizeBigTradeLine(BigTradeLineSnapshot line)
    {
        if (line.ColorArgb == 0)
            line.ColorArgb = Color.FromArgb(255, 25, 118, 210).ToArgb();

        return line;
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
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", CsvHeaders().Select(EscapeCsv)));

        foreach (var trade in trades)
            sb.AppendLine(string.Join(",", CsvFields(trade).Select(EscapeCsv)));

        return sb.ToString();
    }

    private static IReadOnlyList<string> CsvHeaders()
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
            "replayNote1",
            "replayNote2",
            "replayNote3"
        };
    }

    private IReadOnlyList<string> CsvFields(ReplayTrade trade)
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
            trade.Note1 ?? string.Empty,
            trade.Note2 ?? string.Empty,
            trade.Note3 ?? string.Empty
        };
    }

    private static string FormatReplayDateTime(DateTime? value)
    {
        return value?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private void ExportXlsxWithScreenshots(string csvPath, IReadOnlyList<ReplayTrade> trades, IReadOnlyDictionary<string, (string Overview, string Detail, string Footprint)> screenshots)
    {
        var xlsxPath = Path.ChangeExtension(csvPath, ".xlsx");
        if (File.Exists(xlsxPath))
            File.Delete(xlsxPath);

        using var archive = ZipFile.Open(xlsxPath, ZipArchiveMode.Create);
        var xlsxScreenshots = screenshots
            .Where(x => File.Exists(x.Value.Overview) && File.Exists(x.Value.Detail) && File.Exists(x.Value.Footprint))
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);

        AddZipEntry(archive, "[Content_Types].xml", BuildContentTypesXml(trades, xlsxScreenshots));
        AddZipEntry(archive, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        AddZipEntry(archive, "xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"trades\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
        AddZipEntry(archive, "xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
        AddZipEntry(archive, "xl/worksheets/sheet1.xml", BuildWorksheetXml(trades, xlsxScreenshots));
        AddZipEntry(archive, "xl/worksheets/_rels/sheet1.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing\" Target=\"../drawings/drawing1.xml\"/></Relationships>");
        AddZipEntry(archive, "xl/drawings/drawing1.xml", BuildDrawingXml(trades, xlsxScreenshots));
        AddZipEntry(archive, "xl/drawings/_rels/drawing1.xml.rels", BuildDrawingRelsXml(trades, xlsxScreenshots));

        var imageIndex = 1;
        foreach (var trade in trades)
        {
            if (!xlsxScreenshots.TryGetValue(trade.Id, out var paths))
                continue;

            AddImageEntry(archive, paths.Overview, imageIndex++);
            AddImageEntry(archive, paths.Detail, imageIndex++);
            AddImageEntry(archive, paths.Footprint, imageIndex++);
        }
    }

    private static void AddZipEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static void AddImageEntry(ZipArchive archive, string path, int imageIndex)
    {
        if (!File.Exists(path))
            return;

        var entry = archive.CreateEntry($"xl/media/image{imageIndex}.png", CompressionLevel.Optimal);
        using var input = File.OpenRead(path);
        using var output = entry.Open();
        input.CopyTo(output);
    }

    private static string BuildContentTypesXml(IReadOnlyList<ReplayTrade> trades, IReadOnlyDictionary<string, (string Overview, string Detail, string Footprint)> screenshots)
    {
        var hasImages = screenshots.Count > 0 && trades.Any(x => screenshots.ContainsKey(x.Id));
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
               "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
               "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
               (hasImages ? "<Default Extension=\"png\" ContentType=\"image/png\"/>" : string.Empty) +
               "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
               "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
               "<Override PartName=\"/xl/drawings/drawing1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawing+xml\"/>" +
               "</Types>";
    }

    private string BuildWorksheetXml(IReadOnlyList<ReplayTrade> trades, IReadOnlyDictionary<string, (string Overview, string Detail, string Footprint)> screenshots)
    {
        var headers = CsvHeaders().ToList();
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
        sb.Append("<cols>");
        for (var i = 1; i <= headers.Count - 3; i++)
            sb.Append($"<col min=\"{i}\" max=\"{i}\" width=\"14\" customWidth=\"1\"/>");
        sb.Append("<col min=\"22\" max=\"24\" width=\"32\" customWidth=\"1\"/>");
        sb.Append("</cols><sheetData>");
        AppendXlsxRow(sb, 1, headers);

        for (var i = 0; i < trades.Count; i++)
        {
            var values = CsvFields(trades[i]);
            AppendXlsxRow(sb, i + 2, values);
        }

        sb.Append("</sheetData><drawing r:id=\"rId1\"/></worksheet>");
        return sb.ToString();
    }

    private static void AppendXlsxRow(StringBuilder sb, int rowIndex, IReadOnlyList<string> values)
    {
        var height = rowIndex == 1 ? 18 : 96;
        sb.Append($"<row r=\"{rowIndex}\" ht=\"{height}\" customHeight=\"1\">");
        for (var i = 0; i < values.Count; i++)
            sb.Append($"<c r=\"{ColumnName(i + 1)}{rowIndex}\" t=\"inlineStr\"><is><t>{EscapeXml(values[i])}</t></is></c>");

        sb.Append("</row>");
    }

    private static string BuildDrawingXml(IReadOnlyList<ReplayTrade> trades, IReadOnlyDictionary<string, (string Overview, string Detail, string Footprint)> screenshots)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.Append("<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
        var imageIndex = 1;
        for (var i = 0; i < trades.Count; i++)
        {
            if (!screenshots.ContainsKey(trades[i].Id))
                continue;

            AppendPictureAnchor(sb, row: i + 1, column: 21, imageIndex, $"overview-{i + 1}");
            imageIndex++;
            AppendPictureAnchor(sb, row: i + 1, column: 22, imageIndex, $"detail-{i + 1}");
            imageIndex++;
            AppendPictureAnchor(sb, row: i + 1, column: 23, imageIndex, $"footprint-{i + 1}");
            imageIndex++;
        }

        sb.Append("</xdr:wsDr>");
        return sb.ToString();
    }

    private static void AppendPictureAnchor(StringBuilder sb, int row, int column, int imageIndex, string name)
    {
        sb.Append("<xdr:twoCellAnchor editAs=\"oneCell\">");
        sb.Append($"<xdr:from><xdr:col>{column}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{row}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>");
        sb.Append($"<xdr:to><xdr:col>{column + 1}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{row + 1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>");
        sb.Append($"<xdr:pic><xdr:nvPicPr><xdr:cNvPr id=\"{imageIndex}\" name=\"{EscapeXml(name)}\"/><xdr:cNvPicPr/></xdr:nvPicPr><xdr:blipFill><a:blip r:embed=\"rId{imageIndex}\"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic>");
        sb.Append("<xdr:clientData/></xdr:twoCellAnchor>");
    }

    private static string BuildDrawingRelsXml(IReadOnlyList<ReplayTrade> trades, IReadOnlyDictionary<string, (string Overview, string Detail, string Footprint)> screenshots)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        var imageIndex = 1;
        foreach (var trade in trades)
        {
            if (!screenshots.ContainsKey(trade.Id))
                continue;

            sb.Append($"<Relationship Id=\"rId{imageIndex}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"../media/image{imageIndex}.png\"/>");
            imageIndex++;
            sb.Append($"<Relationship Id=\"rId{imageIndex}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"../media/image{imageIndex}.png\"/>");
            imageIndex++;
            sb.Append($"<Relationship Id=\"rId{imageIndex}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"../media/image{imageIndex}.png\"/>");
            imageIndex++;
        }

        sb.Append("</Relationships>");
        return sb.ToString();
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

    private int ResolveBarForScreenshot(DateTime time, int fallbackBar)
    {
        return TryResolveExactBar(time, out var bar) ? bar : fallbackBar;
    }

    private string StorePath()
    {
        var dataPath = PlatformSettings?.DataPath;
        var root = string.IsNullOrWhiteSpace(dataPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ATAS", "ReplayTradeJournal")
            : Path.Combine(dataPath, "ReplayTradeJournal");

        return Path.Combine(root, "trades.json");
    }

    private string BigTradeLinesStorePath()
    {
        var dataPath = PlatformSettings?.DataPath;
        var root = string.IsNullOrWhiteSpace(dataPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ATAS", "BigTradeLines")
            : Path.Combine(dataPath, "BigTradeLines");

        return Path.Combine(root, "lines.json");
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

    private static string ResultExportLabel(TradeResult result) => result switch
    {
        TradeResult.Win => "win",
        TradeResult.Loss => "loss",
        TradeResult.NoFill => "no_fill",
        _ => "open"
    };

    private static string FormatDisplayNote(ReplayTrade trade)
    {
        var note = string.Join(" | ", new[] { trade.Note1, trade.Note2, trade.Note3 }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim()));

        return note.Length <= 80
            ? note
            : note[..80] + "...";
    }

    private static string FormatFullNote(ReplayTrade trade)
    {
        return string.Join(" | ", new[] { trade.Note1, trade.Note2, trade.Note3 }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim()));
    }

    private static string FormatAtasDateTime(DateTime value)
    {
        return value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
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

    private static IReadOnlyDictionary<int, double> AtasStatisticsColumnWidths()
    {
        return new Dictionary<int, double>
        {
            [1] = 14,
            [2] = 18,
            [3] = 18,
            [4] = 18
        };
    }

    private static IReadOnlyDictionary<int, double> AtasLogColumnWidths()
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

    private static IReadOnlyDictionary<int, double> AtasExecutionColumnWidths()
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

    private static string EscapeCsv(string value)
    {
        if (!value.Contains(',') && !value.Contains('"') && !value.Contains('\n') && !value.Contains('\r'))
            return value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string FormatPrice(decimal price) => price.ToString("0.########", CultureInfo.InvariantCulture);
}
