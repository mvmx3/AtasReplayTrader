namespace AtasReplayTrader;

public sealed class SignalOrder
{
    public string SignalId { get; set; } = string.Empty;
    public string SchemaVersion { get; set; } = string.Empty;
    public string RecordType { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public string TimeFrame { get; set; } = string.Empty;
    public string Candidate { get; set; } = string.Empty;
    public string TimePolicy { get; set; } = string.Empty;
    public string Split { get; set; } = string.Empty;
    public TradeSide Side { get; set; }
    public string Direction { get; set; } = string.Empty;
    public DateTime SignalTime { get; set; }
    public DateTime? SignalTimeUtc { get; set; }
    public DateTime OrderTime { get; set; }
    public DateTime? OrderTimeUtc { get; set; }
    public decimal EntryPrice { get; set; }
    public decimal StopPrice { get; set; }
    public decimal TargetPrice { get; set; }
    public DateTime? ExpireTime { get; set; }
    public DateTime? ExpireTimeUtc { get; set; }
    public bool? SignalValidForExecution { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime? ExpectedEntryTime { get; set; }
    public DateTime? ExpectedEntryTimeUtc { get; set; }
    public DateTime? ExpectedExitTime { get; set; }
    public DateTime? ExpectedExitTimeUtc { get; set; }
    public string ExpectedExitReason { get; set; } = string.Empty;
    public decimal? ExpectedExitPrice { get; set; }
    public decimal? ExpectedPnlTicks { get; set; }
    public decimal? PnlMoney { get; set; }
    public decimal? ExpectedRMultiple { get; set; }
    public string AtasStatus { get; set; } = string.Empty;
    public DateTime? AtasEntryTime { get; set; }
    public DateTime? AtasExitTime { get; set; }
    public string AtasExitReason { get; set; } = string.Empty;
    public decimal? AtasExitPrice { get; set; }
    public decimal? AtasPnlTicks { get; set; }
    public decimal? AtasRMultiple { get; set; }
    public decimal? AtasPnlMoney { get; set; }
    public string ResultMatch { get; set; } = string.Empty;
    public string MismatchReason { get; set; } = string.Empty;
    public decimal? RiskTicks { get; set; }
    public decimal? TargetR { get; set; }
    public string ZoneId { get; set; } = string.Empty;
    public DateTime? ZoneTime { get; set; }
    public DateTime? ZoneTimeUtc { get; set; }
    public string StopZoneId { get; set; } = string.Empty;
    public string DominantSide { get; set; } = string.Empty;
    public decimal? DominantSize { get; set; }
    public decimal? TotalSize { get; set; }
    public int? OrderToEntryMinutes { get; set; }
    public bool? SameBarEntry { get; set; }
    public string StrategyName { get; set; } = string.Empty;
    public string Params { get; set; } = string.Empty;
    public string NoteTimeZone { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}
