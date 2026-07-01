namespace AtasReplayTrader;

public sealed class ReplayCandle
{
    public int Bar { get; init; }
    public DateTime Time { get; init; }
    public decimal Open { get; init; }
    public decimal High { get; init; }
    public decimal Low { get; init; }
    public decimal Close { get; init; }
}
