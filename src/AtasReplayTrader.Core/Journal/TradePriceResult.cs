namespace AtasReplayTrader;

public readonly record struct TradePriceResult(
    bool Success,
    decimal TargetPrice,
    decimal RiskPoints,
    decimal RewardRiskRatio,
    string Error)
{
    public static TradePriceResult Ok(decimal targetPrice, decimal riskPoints, decimal rewardRiskRatio)
        => new(true, targetPrice, riskPoints, rewardRiskRatio, string.Empty);

    public static TradePriceResult Fail(string error)
        => new(false, 0, 0, 0, error);
}
