namespace AtasReplayTrader;

public static class TradeTags
{
    private static readonly char[] Separators = { ';', ',', '；', '，' };

    public static List<string> Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return new List<string>();

        return Normalize(value.Split(Separators, StringSplitOptions.None));
    }

    public static List<string> Normalize(IEnumerable<string>? tags)
    {
        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (tags is null)
            return normalized;

        foreach (var tag in tags)
        {
            var value = tag.Trim();
            if (string.IsNullOrWhiteSpace(value))
                continue;

            if (seen.Add(value))
                normalized.Add(value);
        }

        return normalized;
    }

    public static string Format(IEnumerable<string>? tags)
    {
        return string.Join(";", Normalize(tags));
    }

    public static bool MatchesAny(IEnumerable<string>? tradeTags, IEnumerable<string>? filterTags)
    {
        var filters = Normalize(filterTags);
        if (filters.Count == 0)
            return true;

        var tradeTagSet = Normalize(tradeTags).ToHashSet(StringComparer.Ordinal);
        return filters.Any(tradeTagSet.Contains);
    }
}
