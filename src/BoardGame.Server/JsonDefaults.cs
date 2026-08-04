using System.Text.Json;
using System.Text.Json.Serialization;

namespace BoardGame.Server;

public static class JsonDefaults
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static JsonSerializerOptions StorageOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };
}

