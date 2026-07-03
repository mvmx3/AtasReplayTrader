namespace AtasReplayTrader;

public sealed class SignalOrder
{
    public string SignalId { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public string TimeFrame { get; set; } = string.Empty;
    public TradeSide Side { get; set; }
    public DateTime SignalTime { get; set; }
    public DateTime OrderTime { get; set; }
    public decimal EntryPrice { get; set; }
    public decimal StopPrice { get; set; }
    public decimal TargetPrice { get; set; }
    public DateTime? ExpireTime { get; set; }
    public string StrategyName { get; set; } = string.Empty;
    public string Params { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}
