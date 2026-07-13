using System.Globalization;

namespace AtasReplayTrader;

public sealed class TradeStatistics
{
    public int TradeCount { get; init; }
    public int LongTrades { get; init; }
    public int ShortTrades { get; init; }
    public decimal GrossPnl { get; init; }
    public decimal NetPnl { get; init; }
    public decimal NetR { get; init; }
    public decimal AverageR { get; init; }
    public decimal MaxDrawdown { get; init; }
    public string MaxDrawdownTime { get; init; } = string.Empty;
    public decimal MaxRelativeDrawdown { get; init; }
    public decimal ProfitFactor { get; init; }
    public decimal Profitability { get; init; }
    public int WinningTrades { get; init; }
    public decimal WinningTotal { get; init; }
    public decimal GrossProfit { get; init; }
    public decimal AverageProfit { get; init; }
    public int LosingTrades { get; init; }
    public decimal LosingTotal { get; init; }
    public decimal GrossLoss { get; init; }
    public decimal AverageLoss { get; init; }
    public decimal WinRate { get; init; }
    public decimal PayoffRatio { get; init; }
    public int TotalDays { get; init; }
    public int ProfitableDays { get; init; }
    public int LosingDays { get; init; }
    public decimal ProfitableDayPercent { get; init; }
    public decimal DailyPnl { get; init; }
    public decimal TradesPerDay { get; init; }
    public decimal BestTrade { get; init; }
    public decimal WorstTrade { get; init; }
    public decimal TradeSharpeRatio { get; init; }
    public decimal SharpeRatio { get; init; }
    public string AverageDuration { get; init; } = string.Empty;
    public int MaxConsecutiveWins { get; init; }
    public int MaxConsecutiveLosses { get; init; }
    public int AccountAgeDays { get; init; }
    public string LastTradeTime { get; init; } = string.Empty;
    public decimal Commission { get; init; }
    public int OpenTrades { get; init; }
    public int NoFillTrades { get; init; }

    public static TradeStatistics Calculate(IEnumerable<ReplayTrade> trades)
    {
        var tradeList = trades.ToList();
        var completed = tradeList
            .Where(x => x.Result is TradeResult.Win or TradeResult.Loss)
            .OrderBy(x => x.ExitTime ?? x.EntryTime ?? x.SignalTime)
            .ToList();

        if (completed.Count == 0)
        {
            return new TradeStatistics
            {
                OpenTrades = tradeList.Count(x => x.Result == TradeResult.Open),
                NoFillTrades = tradeList.Count(x => x.Result == TradeResult.NoFill)
            };
        }

        var pnls = completed.Select(x => x.PnlMoney).ToList();
        var tradeReturns = completed.Select(x => x.RMultiple).ToList();
        var wins = pnls.Where(x => x > 0).ToList();
        var losses = pnls.Where(x => x < 0).ToList();
        var daily = completed
            .GroupBy(x => (x.ExitTime ?? x.EntryTime ?? x.SignalTime).Date)
            .Select(x => x.Sum(t => t.PnlMoney))
            .ToList();

        var cumulative = 0m;
        var peak = 0m;
        var maxDrawdown = 0m;
        var maxDrawdownTime = string.Empty;
        foreach (var trade in completed)
        {
            cumulative += trade.PnlMoney;
            peak = Math.Max(peak, cumulative);
            var drawdown = peak - cumulative;
            if (drawdown > maxDrawdown)
            {
                maxDrawdown = drawdown;
                maxDrawdownTime = FormatDateTime(trade.ExitTime ?? trade.EntryTime ?? trade.SignalTime);
            }
        }

        var first = completed.Min(x => x.EntryTime ?? x.SignalTime).Date;
        var last = completed.Max(x => x.ExitTime ?? x.EntryTime ?? x.SignalTime).Date;
        var accountAgeDays = Math.Max(1, (last - first).Days + 1);
        var totalDays = daily.Count;
        var grossProfit = wins.Sum();
        var grossLoss = losses.Sum();
        var averageProfit = wins.Count == 0 ? 0 : grossProfit / wins.Count;
        var averageLoss = losses.Count == 0 ? 0 : grossLoss / losses.Count;

        return new TradeStatistics
        {
            TradeCount = completed.Count,
            LongTrades = completed.Count(x => x.Side == TradeSide.Long),
            ShortTrades = completed.Count(x => x.Side == TradeSide.Short),
            GrossPnl = RoundDisplay(pnls.Sum()),
            NetPnl = RoundDisplay(pnls.Sum()),
            NetR = RoundDisplay(tradeReturns.Sum()),
            AverageR = RoundDisplay(tradeReturns.Average()),
            MaxDrawdown = RoundDisplay(maxDrawdown),
            MaxDrawdownTime = maxDrawdownTime,
            MaxRelativeDrawdown = peak <= 0 ? 0 : RoundDisplay(maxDrawdown / peak * 100m),
            ProfitFactor = grossLoss == 0 ? 0 : RoundDisplay(grossProfit / Math.Abs(grossLoss)),
            Profitability = completed.Count == 0 ? 0 : RoundDisplay((decimal)wins.Count / completed.Count),
            WinningTrades = wins.Count,
            WinningTotal = RoundDisplay(grossProfit),
            GrossProfit = RoundDisplay(grossProfit),
            AverageProfit = RoundDisplay(averageProfit),
            LosingTrades = losses.Count,
            LosingTotal = RoundDisplay(grossLoss),
            GrossLoss = RoundDisplay(grossLoss),
            AverageLoss = RoundDisplay(averageLoss),
            WinRate = completed.Count == 0 ? 0 : RoundDisplay((decimal)wins.Count / completed.Count * 100m),
            PayoffRatio = averageLoss == 0 ? 0 : RoundDisplay(averageProfit / Math.Abs(averageLoss)),
            TotalDays = totalDays,
            ProfitableDays = daily.Count(x => x > 0),
            LosingDays = daily.Count(x => x < 0),
            ProfitableDayPercent = totalDays == 0 ? 0 : RoundDisplay((decimal)daily.Count(x => x > 0) / totalDays * 100m),
            DailyPnl = totalDays == 0 ? 0 : RoundDisplay(pnls.Sum() / totalDays),
            TradesPerDay = totalDays == 0 ? 0 : RoundDisplay((decimal)completed.Count / totalDays),
            BestTrade = RoundDisplay(pnls.Max()),
            WorstTrade = RoundDisplay(pnls.Min()),
            TradeSharpeRatio = CalculateSharpe(tradeReturns),
            SharpeRatio = CalculateSharpe(daily),
            AverageDuration = FormatDuration(completed),
            MaxConsecutiveWins = MaxConsecutive(completed, x => x.PnlMoney > 0),
            MaxConsecutiveLosses = MaxConsecutive(completed, x => x.PnlMoney < 0),
            AccountAgeDays = accountAgeDays,
            LastTradeTime = FormatDateTime(completed.Max(x => x.ExitTime ?? x.EntryTime ?? x.SignalTime)),
            Commission = 0,
            OpenTrades = tradeList.Count(x => x.Result == TradeResult.Open),
            NoFillTrades = tradeList.Count(x => x.Result == TradeResult.NoFill)
        };
    }

    private static decimal CalculateSharpe(IReadOnlyList<decimal> values)
    {
        if (values.Count < 2)
            return 0;

        var average = values.Average();
        var variance = values.Sum(x => (x - average) * (x - average)) / values.Count;
        if (variance <= 0)
            return 0;

        var stdDev = (decimal)Math.Sqrt((double)variance);
        return stdDev == 0 ? 0 : RoundDisplay(average / stdDev * (decimal)Math.Sqrt(252));
    }

    private static string FormatDuration(IReadOnlyList<ReplayTrade> trades)
    {
        var durations = trades
            .Where(x => x.EntryTime.HasValue && x.ExitTime.HasValue)
            .Select(x => x.ExitTime!.Value - x.EntryTime!.Value)
            .Where(x => x.Ticks >= 0)
            .ToList();

        if (durations.Count == 0)
            return string.Empty;

        var averageTicks = (long)durations.Average(x => x.Ticks);
        var average = TimeSpan.FromTicks(averageTicks);
        if (average.TotalHours >= 1)
            return $"{(int)average.TotalHours}h {average.Minutes}m";

        if (average.TotalMinutes >= 1)
            return $"{(int)average.TotalMinutes}m";

        return $"{Math.Max(1, (int)Math.Round(average.TotalSeconds))}s";
    }

    private static int MaxConsecutive(IReadOnlyList<ReplayTrade> trades, Func<ReplayTrade, bool> predicate)
    {
        var best = 0;
        var current = 0;
        foreach (var trade in trades)
        {
            if (predicate(trade))
            {
                current++;
                best = Math.Max(best, current);
            }
            else
            {
                current = 0;
            }
        }

        return best;
    }

    private static string FormatDateTime(DateTime value)
    {
        return value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static decimal RoundDisplay(decimal value) => Math.Round(value, 8, MidpointRounding.AwayFromZero);
}
