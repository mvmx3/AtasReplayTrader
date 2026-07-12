namespace AtasReplayTrader;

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
    public MarketBias Bias { get; set; } = MarketBias.NeutralBias;
    public List<string> TagIds { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public string Note1 { get; set; } = string.Empty;
    public string Note2 { get; set; } = string.Empty;
    public string Note3 { get; set; } = string.Empty;
}
