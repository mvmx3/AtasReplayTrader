namespace AtasReplayTrader;

public static class TradeEvaluator
{
    public static void Evaluate(ReplayTrade trade, IReadOnlyList<ReplayCandle> candles, int scanStartBar)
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

    private static bool IsEntryHit(ReplayTrade trade, ReplayCandle candle, ReplayCandle? signalCandle)
    {
        if (trade.EntryTouchMode == EntryTouchMode.Directional)
        {
            return trade.Side == TradeSide.Long
                ? candle.Open >= trade.EntryPrice && candle.Low <= trade.EntryPrice
                : candle.Open <= trade.EntryPrice && candle.High >= trade.EntryPrice;
        }

        var referencePrice = signalCandle?.Close ?? trade.EntryPrice;

        if (trade.Side == TradeSide.Long)
        {
            var isBreakoutEntry = trade.EntryPrice > referencePrice;
            return isBreakoutEntry ? candle.High >= trade.EntryPrice : candle.Low <= trade.EntryPrice;
        }

        var isShortBreakoutEntry = trade.EntryPrice < referencePrice;
        return isShortBreakoutEntry ? candle.Low <= trade.EntryPrice : candle.High >= trade.EntryPrice;
    }

    private static void RecordLoss(ReplayTrade trade, ReplayCandle candle)
    {
        trade.Result = TradeResult.Loss;
        trade.ExitPrice = trade.StopPrice;
        trade.RMultiple = -1m;
        trade.ExitTime = candle.Time;
    }

    private static decimal RoundDisplay(decimal value) => Math.Round(value, 8, MidpointRounding.AwayFromZero);
}
