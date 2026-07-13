namespace AtasReplayTrader;

public static class TradeTagCatalogService
{
    public static bool MigrateLegacyTags(TradeTagCatalog catalog, IEnumerable<ReplayTrade> trades)
    {
        catalog.Tags ??= new List<TradeTagDefinition>();
        var changed = false;

        foreach (var trade in trades)
        {
            trade.TagIds ??= new List<string>();
            if (trade.TagIds.Count > 0)
                continue;

            var legacyTags = TradeTags.Normalize(trade.Tags);
            if (legacyTags.Count == 0)
                continue;

            foreach (var name in legacyTags)
            {
                var definition = FindByName(catalog, name);
                if (definition is null)
                {
                    definition = CreateDefinition(name);
                    catalog.Tags.Add(definition);
                    changed = true;
                }

                if (!trade.TagIds.Contains(definition.Id, StringComparer.Ordinal))
                {
                    trade.TagIds.Add(definition.Id);
                    changed = true;
                }
            }
        }

        return changed;
    }

    public static TradeTagDefinition? FindByName(TradeTagCatalog catalog, string? name)
    {
        var normalizedName = NormalizeName(name);
        if (normalizedName.Length == 0)
            return null;

        return (catalog.Tags ?? new List<TradeTagDefinition>())
            .FirstOrDefault(x => string.Equals(NormalizeName(x.Name), normalizedName, StringComparison.OrdinalIgnoreCase));
    }

    public static TradeTagDefinition? FindById(TradeTagCatalog catalog, string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return (catalog.Tags ?? new List<TradeTagDefinition>())
            .FirstOrDefault(x => string.Equals(x.Id, id.Trim(), StringComparison.Ordinal));
    }

    public static IReadOnlyList<string> ResolveNames(TradeTagCatalog catalog, IEnumerable<string>? tagIds)
    {
        if (tagIds is null)
            return Array.Empty<string>();

        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in tagIds)
        {
            var definition = FindById(catalog, id);
            if (definition is null || !seen.Add(definition.Name))
                continue;

            names.Add(definition.Name);
        }

        return names;
    }

    public static bool TryAdd(TradeTagCatalog catalog, string? name, out TradeTagDefinition? definition, out string error)
    {
        catalog.Tags ??= new List<TradeTagDefinition>();
        var normalizedName = NormalizeName(name);
        if (normalizedName.Length == 0)
        {
            definition = null;
            error = "Tag name is required";
            return false;
        }

        if (FindByName(catalog, normalizedName) is not null)
        {
            definition = null;
            error = $"Tag already exists: {normalizedName}";
            return false;
        }

        definition = CreateDefinition(normalizedName);
        catalog.Tags.Add(definition);
        error = string.Empty;
        return true;
    }

    public static bool TryRename(TradeTagCatalog catalog, string id, string? newName, out string error)
    {
        var definition = FindById(catalog, id);
        if (definition is null)
        {
            error = "Tag was not found";
            return false;
        }

        var normalizedName = NormalizeName(newName);
        if (normalizedName.Length == 0)
        {
            error = "Tag name is required";
            return false;
        }

        var duplicate = FindByName(catalog, normalizedName);
        if (duplicate is not null && !string.Equals(duplicate.Id, definition.Id, StringComparison.Ordinal))
        {
            error = $"Tag already exists: {normalizedName}";
            return false;
        }

        definition.Name = normalizedName;
        definition.UpdatedAt = DateTime.Now;
        error = string.Empty;
        return true;
    }

    public static bool SetActive(TradeTagCatalog catalog, string id, bool active, out string error)
    {
        var definition = FindById(catalog, id);
        if (definition is null)
        {
            error = "Tag was not found";
            return false;
        }

        definition.Active = active;
        definition.UpdatedAt = DateTime.Now;
        error = string.Empty;
        return true;
    }

    public static int CountUsage(IEnumerable<ReplayTrade> trades, string tagId)
    {
        return trades.Count(trade => trade.TagIds?.Contains(tagId, StringComparer.Ordinal) == true);
    }

    public static bool Remove(TradeTagCatalog catalog, IEnumerable<ReplayTrade> trades, string id)
    {
        var removed = catalog.Tags.RemoveAll(x => string.Equals(x.Id, id, StringComparison.Ordinal)) > 0;
        if (!removed)
            return false;

        foreach (var trade in trades)
            trade.TagIds?.RemoveAll(x => string.Equals(x, id, StringComparison.Ordinal));

        SynchronizeLegacyTags(catalog, trades);
        return true;
    }

    public static bool SynchronizeLegacyTags(TradeTagCatalog catalog, IEnumerable<ReplayTrade> trades)
    {
        var changed = false;
        foreach (var trade in trades)
        {
            trade.TagIds ??= new List<string>();
            var removedIds = trade.TagIds.RemoveAll(id => FindById(catalog, id) is null);
            changed = changed || removedIds > 0;

            var names = ResolveNames(catalog, trade.TagIds).ToList();
            var current = TradeTags.Normalize(trade.Tags);
            if (current.SequenceEqual(names, StringComparer.Ordinal))
                continue;

            trade.Tags = names;
            changed = true;
        }

        return changed;
    }

    public static bool MapImportedTags(TradeTagCatalog catalog, ReplayTrade trade)
    {
        catalog.Tags ??= new List<TradeTagDefinition>();
        var importedNames = TradeTags.Normalize(trade.Tags);
        var importedIds = TradeTags.Normalize(trade.TagIds);
        var mappedIds = new List<string>();
        var catalogChanged = false;

        for (var i = 0; i < importedNames.Count; i++)
        {
            var name = importedNames[i];
            var importedId = i < importedIds.Count ? importedIds[i] : string.Empty;
            var definition = FindById(catalog, importedId) ?? FindByName(catalog, name);
            if (definition is null)
            {
                definition = CreateDefinition(name, importedId);
                catalog.Tags.Add(definition);
                catalogChanged = true;
            }

            if (!mappedIds.Contains(definition.Id, StringComparer.Ordinal))
                mappedIds.Add(definition.Id);
        }

        for (var i = importedNames.Count; i < importedIds.Count; i++)
        {
            var definition = FindById(catalog, importedIds[i]);
            if (definition is not null && !mappedIds.Contains(definition.Id, StringComparer.Ordinal))
                mappedIds.Add(definition.Id);
        }

        var idsChanged = !(trade.TagIds ?? new List<string>()).SequenceEqual(mappedIds, StringComparer.Ordinal);
        trade.TagIds = mappedIds;
        var namesChanged = SynchronizeLegacyTags(catalog, new[] { trade });
        return catalogChanged || idsChanged || namesChanged;
    }

    public static string NormalizeName(string? name) => name?.Trim() ?? string.Empty;

    private static TradeTagDefinition CreateDefinition(string name, string? preferredId = null)
    {
        var now = DateTime.Now;
        return new TradeTagDefinition
        {
            Id = string.IsNullOrWhiteSpace(preferredId) ? Guid.NewGuid().ToString("N") : preferredId.Trim(),
            Name = NormalizeName(name),
            Active = true,
            CreatedAt = now,
            UpdatedAt = now
        };
    }
}
