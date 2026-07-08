namespace AtasReplayTrader;

public static class TradeEvaluator
{
    public static bool TryApplyManualExitBar(
        ReplayTrade trade,
        IReadOnlyList<ReplayCandle> candles,
        int exitBar,
        out string message)
    {
        var orderedCandles = candles.OrderBy(x => x.Bar).ToList();
        var exitCandle = orderedCandles.FirstOrDefault(x => x.Bar == exitBar);
        if (exitCandle is null)
        {
            message = "No candle data for selected bar";
            return false;
        }

        var entryBar = ResolveEntryBar(trade, orderedCandles);
        if (entryBar < 0)
        {
            message = "Selected trade has no filled entry";
            return false;
        }

        if (exitBar < entryBar)
        {
            message = "Exit bar is before entry";
            return false;
        }

        var stopHit = IsStopHit(trade, exitCandle);
        var targetHit = IsTargetHit(trade, exitCandle);
        if (!stopHit && !targetHit)
        {
            message = "Selected bar does not touch TP or SL";
            return false;
        }

        if (stopHit)
        {
            RecordLoss(trade, exitCandle);
            message = "Manual exit: Loss";
        }
        else
        {
            RecordWin(trade, exitCandle);
            message = "Manual exit: Win";
        }

        RecalculateExcursion(trade, orderedCandles, entryBar, exitBar);
        trade.PnlMoney = RoundDisplay((trade.ExitPrice!.Value - trade.EntryPrice) *
                                      Direction(trade.Side) *
                                      trade.PointValue *
                                      trade.Lots);
        return true;
    }

    public static void Evaluate(
        ReplayTrade trade,
        IReadOnlyList<ReplayCandle> candles,
        int scanStartBar,
        bool aggressiveEntryBarTakeProfit = false)
    {
        var signalCandle = candles.FirstOrDefault(x => x.Bar == trade.SignalBar || x.Time == trade.SignalTime);
        var signalBar = signalCandle?.Bar ?? trade.SignalBar;
        trade.SignalBar = signalBar;

        var direction = trade.Side == TradeSide.Long ? 1 : -1;
        var entryBar = trade.Mode == EntryMode.Market ? signalBar : -1;
        var maxFavorable = 0m;
        var maxAdverse = 0m;

        ResetResultFields(trade);

        if (trade.Mode == EntryMode.Market)
        {
            trade.EntryTime = trade.SignalTime;
        }
        else
        {
            foreach (var candle in candles.Where(x => x.Bar >= Math.Max(0, scanStartBar)).OrderBy(x => x.Bar))
            {
                if (!IsEntryHit(trade, candle, signalCandle))
                    continue;

                entryBar = candle.Bar;
                trade.EntryTime = candle.Time;
                break;
            }

            if (entryBar < 0)
            {
                trade.Result = TradeResult.NoFill;
                return;
            }
        }

        var exitScanStartBar = trade.Mode == EntryMode.Market ? scanStartBar : entryBar + 1;

        if (trade.Mode is EntryMode.Limit or EntryMode.Midpoint)
        {
            var entryCandle = candles.FirstOrDefault(x => x.Bar == entryBar);
            if (entryCandle is not null && IsStopHit(trade, entryCandle))
            {
                RecordLoss(trade, entryCandle);
                maxAdverse = -trade.RiskPoints;
            }
            else if (aggressiveEntryBarTakeProfit &&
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

        foreach (var candle in candles.Where(x => x.Bar >= Math.Max(0, exitScanStartBar)).OrderBy(x => x.Bar))
        {
            if (trade.ExitPrice.HasValue)
                break;

            var favorable = trade.Side == TradeSide.Long
                ? candle.High - trade.EntryPrice
                : trade.EntryPrice - candle.Low;
            var adverse = trade.Side == TradeSide.Long
                ? candle.Low - trade.EntryPrice
                : trade.EntryPrice - candle.High;

            maxFavorable = Math.Max(maxFavorable, favorable);
            maxAdverse = Math.Min(maxAdverse, adverse);

            var stopHit = IsStopHit(trade, candle);
            var targetHit = IsTargetHit(trade, candle);

            if (!stopHit && !targetHit)
                continue;

            if (stopHit)
            {
                RecordLoss(trade, candle);
            }
            else
            {
                RecordWin(trade, candle);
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

    private static void ResetResultFields(ReplayTrade trade)
    {
        trade.Result = TradeResult.Open;
        trade.ExitTime = null;
        trade.ExitPrice = null;
        trade.RMultiple = 0;
        trade.PnlMoney = 0;
        trade.MaxFavorablePoints = 0;
        trade.MaxAdversePoints = 0;
        trade.MaxFavorableMoney = 0;
        trade.MaxAdverseMoney = 0;
    }

    private static bool IsStopHit(ReplayTrade trade, ReplayCandle candle)
    {
        return trade.Side == TradeSide.Long
            ? candle.Low <= trade.StopPrice
            : candle.High >= trade.StopPrice;
    }

    private static bool IsTargetHit(ReplayTrade trade, ReplayCandle candle)
    {
        return trade.Side == TradeSide.Long
            ? candle.High >= trade.TargetPrice
            : candle.Low <= trade.TargetPrice;
    }

    private static bool IsEntryHit(ReplayTrade trade, ReplayCandle candle, ReplayCandle? signalCandle)
    {
        var referencePrice = signalCandle?.Close ?? trade.EntryPrice;

        if (trade.Side == TradeSide.Long)
        {
            var isBreakoutEntry = trade.EntryPrice > referencePrice;
            return isBreakoutEntry ? candle.High >= trade.EntryPrice : candle.Low <= trade.EntryPrice;
        }

        var isShortBreakoutEntry = trade.EntryPrice < referencePrice;
        return isShortBreakoutEntry ? candle.Low <= trade.EntryPrice : candle.High >= trade.EntryPrice;
    }

    private static bool TryInferEntryBarTakeProfit(
        ReplayTrade trade,
        ReplayCandle entryCandle)
    {
        return trade.Side == TradeSide.Long
            ? entryCandle.High >= trade.TargetPrice
            : entryCandle.Low <= trade.TargetPrice;
    }

    private static void RecordLoss(ReplayTrade trade, ReplayCandle candle)
    {
        trade.Result = TradeResult.Loss;
        trade.ExitPrice = trade.StopPrice;
        trade.RMultiple = -1m;
        trade.ExitTime = candle.Time;
    }

    private static void RecordWin(ReplayTrade trade, ReplayCandle candle)
    {
        trade.Result = TradeResult.Win;
        trade.ExitPrice = trade.TargetPrice;
        trade.RMultiple = trade.RewardRiskRatio;
        trade.ExitTime = candle.Time;
    }

    private static int ResolveEntryBar(ReplayTrade trade, IReadOnlyList<ReplayCandle> candles)
    {
        if (trade.EntryTime.HasValue)
        {
            var exactEntryCandle = candles.FirstOrDefault(x => x.Time == trade.EntryTime.Value);
            if (exactEntryCandle is not null)
                return exactEntryCandle.Bar;

            var previousEntryCandle = candles.LastOrDefault(x => x.Time <= trade.EntryTime.Value);
            if (previousEntryCandle is not null)
                return previousEntryCandle.Bar;
        }

        return trade.Mode == EntryMode.Market
            ? trade.SignalBar
            : -1;
    }

    private static void RecalculateExcursion(
        ReplayTrade trade,
        IReadOnlyList<ReplayCandle> candles,
        int entryBar,
        int exitBar)
    {
        var maxFavorable = 0m;
        var maxAdverse = 0m;

        foreach (var candle in candles.Where(x => x.Bar >= entryBar && x.Bar <= exitBar))
        {
            var favorable = trade.Side == TradeSide.Long
                ? candle.High - trade.EntryPrice
                : trade.EntryPrice - candle.Low;
            var adverse = trade.Side == TradeSide.Long
                ? candle.Low - trade.EntryPrice
                : trade.EntryPrice - candle.High;

            maxFavorable = Math.Max(maxFavorable, favorable);
            maxAdverse = Math.Min(maxAdverse, adverse);
        }

        trade.MaxFavorablePoints = RoundDisplay(maxFavorable);
        trade.MaxAdversePoints = RoundDisplay(maxAdverse);
        trade.MaxFavorableMoney = RoundDisplay(maxFavorable * trade.PointValue * trade.Lots);
        trade.MaxAdverseMoney = RoundDisplay(maxAdverse * trade.PointValue * trade.Lots);
    }

    private static int Direction(TradeSide side) => side == TradeSide.Long ? 1 : -1;

    private static decimal RoundDisplay(decimal value) => Math.Round(value, 8, MidpointRounding.AwayFromZero);
}
