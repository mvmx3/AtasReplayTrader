using System.IO;
using System.Text.Json;

namespace AtasReplayTrader;

public sealed class TradeTagCatalogStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _path;

    public TradeTagCatalogStore(string path)
    {
        _path = path;
    }

    public TradeTagCatalog Load()
    {
        if (!File.Exists(_path))
            return new TradeTagCatalog();

        try
        {
            var catalog = JsonSerializer.Deserialize<TradeTagCatalog>(File.ReadAllText(_path), JsonOptions) ?? new TradeTagCatalog();
            catalog.Tags ??= new List<TradeTagDefinition>();
            return catalog;
        }
        catch
        {
            return new TradeTagCatalog();
        }
    }

    public void Save(TradeTagCatalog catalog)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(catalog, JsonOptions));
    }
}
