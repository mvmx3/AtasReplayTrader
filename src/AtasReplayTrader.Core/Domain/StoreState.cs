namespace AtasReplayTrader;

public sealed class StoreState
{
    public List<ReplayTrade> Trades { get; set; } = new();
    public List<SignalOrder> Signals { get; set; } = new();
}
