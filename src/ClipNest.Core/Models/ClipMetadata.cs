using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipNest.Core.Models;

public sealed class ClipMetadata
{
    public int? Width { get; init; }
    public int? Height { get; init; }
    public long? Bytes { get; init; }
    public long? DurationMs { get; init; }
    public string? Domain { get; init; }
    public List<ClipFileRef>? Files { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string ToJson(ClipMetadata? metadata) =>
        metadata is null ? "{}" : JsonSerializer.Serialize(metadata, Options);

    public static ClipMetadata? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<ClipMetadata>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed record ClipFileRef
{
    public string Path { get; init; } = string.Empty;
    public long Bytes { get; init; }
    public long ModifiedUnixMs { get; init; }

    public string Name => System.IO.Path.GetFileName(Path);
    public string SizeLabel => ByteSize.Format(Bytes);
}
