using System.Text.Json;
using System.Text.Json.Serialization;

namespace LinuxNowPlaying;

public sealed record NowPlayingSnapshot
{
    public string Player { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Artist { get; set; } = string.Empty;

    public string Album { get; set; } = string.Empty;

    public string Status { get; set; } = "Stopped";

    public long UpdatedUnixMs { get; set; }

    [JsonIgnore]
    public string NormalizedStatus => this.Status.Trim().ToLowerInvariant() switch
    {
        "playing" => "Playing",
        "paused" => "Paused",
        _ => "Stopped",
    };

    public static bool TryParse(string json, out NowPlayingSnapshot? snapshot, out string? error)
    {
        snapshot = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Empty file.";
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<NowPlayingSnapshot>(json, JsonOptions);
            if (parsed == null)
            {
                error = "Empty JSON.";
                return false;
            }

            parsed.Player ??= string.Empty;
            parsed.Title ??= string.Empty;
            parsed.Artist ??= string.Empty;
            parsed.Album ??= string.Empty;
            parsed.Status ??= string.Empty;
            snapshot = parsed;
            return true;
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}
