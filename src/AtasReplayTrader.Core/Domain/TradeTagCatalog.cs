namespace AtasReplayTrader;

public sealed class TradeTagCatalog
{
    public int Version { get; set; } = 1;
    public List<TradeTagDefinition> Tags { get; set; } = new();
}
