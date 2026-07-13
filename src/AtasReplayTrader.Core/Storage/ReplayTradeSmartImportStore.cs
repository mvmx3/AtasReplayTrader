using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtasReplayTrader;

public sealed class ReplayTradeSmartImportStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;

    public ReplayTradeSmartImportStore(string path)
    {
        _path = path;
    }

    public ReplayTradeSmartImportRequest? Load()
    {
        if (!File.Exists(_path))
            return null;

        try
        {
            return JsonSerializer.Deserialize<ReplayTradeSmartImportRequest>(File.ReadAllText(_path), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Save(ReplayTradeSmartImportRequest request)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(request, JsonOptions));
    }

    public void Delete()
    {
        if (File.Exists(_path))
            File.Delete(_path);
    }
}
