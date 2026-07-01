namespace AtasReplayTrader;

public static class TradePricing
{
    public static TradeSide ResolveTradeSide(
        bool autoSideFromEntryStop,
        TradeSide configuredSide,
        EntryMode mode,
        decimal entryPrice,
        decimal stopPrice)
    {
        if (!autoSideFromEntryStop || mode == EntryMode.Market || entryPrice == stopPrice)
            return configuredSide;

        return stopPrice < entryPrice ? TradeSide.Long : TradeSide.Short;
    }

    public static TradePriceResult BuildFixedRewardRisk(
        TradeSide side,
        decimal entryPrice,
        decimal stopPrice,
        decimal rewardRiskRatio,
        Func<decimal, decimal> roundToTick)
    {
        var validation = ValidateStop(side, entryPrice, stopPrice);
        if (!validation.Success)
            return validation;

        var riskPoints = Math.Abs(entryPrice - stopPrice);
        var targetPrice = side == TradeSide.Long
            ? entryPrice + riskPoints * rewardRiskRatio
            : entryPrice - riskPoints * rewardRiskRatio;

        return TradePriceResult.Ok(roundToTick(targetPrice), riskPoints, rewardRiskRatio);
    }

    public static TradePriceResult BuildManualTarget(
        TradeSide side,
        decimal entryPrice,
        decimal stopPrice,
        decimal targetPrice)
    {
        var validation = ValidateStop(side, entryPrice, stopPrice);
        if (!validation.Success)
            return validation;

        if (side == TradeSide.Long && targetPrice <= entryPrice)
            return TradePriceResult.Fail("Long target must be above entry");

        if (side == TradeSide.Short && targetPrice >= entryPrice)
            return TradePriceResult.Fail("Short target must be below entry");

        var riskPoints = Math.Abs(entryPrice - stopPrice);
        var rewardRiskRatio = RoundDisplay(Math.Abs(targetPrice - entryPrice) / riskPoints);
        return rewardRiskRatio <= 0
            ? TradePriceResult.Fail("Target must differ from entry")
            : TradePriceResult.Ok(targetPrice, riskPoints, rewardRiskRatio);
    }

    private static TradePriceResult ValidateStop(TradeSide side, decimal entryPrice, decimal stopPrice)
    {
        var riskPoints = Math.Abs(entryPrice - stopPrice);
        if (riskPoints <= 0)
            return TradePriceResult.Fail("Stop must differ from entry");

        if (side == TradeSide.Long && stopPrice >= entryPrice)
            return TradePriceResult.Fail("Long stop must be below entry");

        if (side == TradeSide.Short && stopPrice <= entryPrice)
            return TradePriceResult.Fail("Short stop must be above entry");

        return TradePriceResult.Ok(0, riskPoints, 0);
    }

    private static decimal RoundDisplay(decimal value) => Math.Round(value, 8, MidpointRounding.AwayFromZero);
}
