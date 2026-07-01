using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtasReplayTrader;

public sealed class ReplayTradeStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;

    public ReplayTradeStore(string path)
    {
        _path = path;
    }

    public StoreState Load()
    {
        if (!File.Exists(_path))
            return new StoreState();

        try
        {
            return JsonSerializer.Deserialize<StoreState>(File.ReadAllText(_path), JsonOptions) ?? new StoreState();
        }
        catch
        {
            return new StoreState();
        }
    }

    public void Save(StoreState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(state, JsonOptions));
    }
}
