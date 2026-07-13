namespace AtasReplayTrader;

public sealed class ReplayTradeSmartImportRequest
{
    public string Id { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public List<ReplayTrade> Trades { get; set; } = new();
    public ReplayTradeSmartImportPlan Plan { get; set; } = new();
    public DateTime CreatedAtUtc { get; set; }
}
