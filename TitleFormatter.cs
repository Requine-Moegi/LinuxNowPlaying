using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace LinuxNowPlaying;

public static class TitleFormatter
{
    // Honorific Plugin.MaxTitleLength. CustomTitle.IsValid rejects anything longer, and any control character.
    public const int HonorificMaxTitleLength = 32;

    public const string DefaultFormat = "♪ {title} - {artist}";

    public const string Ellipsis = "…";

    public readonly record struct Options(
        string Format,
        int MaxLength,
        bool IsPrefix,
        bool UseColor,
        Vector3 Color,
        bool UseGlow,
        Vector3 Glow,
        bool ShowOnlyWhilePlaying,
        bool KeepLastWhenHidden,
        string PlayerAllowlist);

    public enum ActionKind
    {
        Show,
        Clear,
        Keep,
    }

    public readonly record struct Decision(ActionKind Kind, string Text, string Json);

    public static Decision Decide(Options options, NowPlayingSnapshot? snapshot)
    {
        if (snapshot == null || !ShouldShow(options, snapshot))
        {
            return options.KeepLastWhenHidden
                ? new Decision(ActionKind.Keep, string.Empty, string.Empty)
                : new Decision(ActionKind.Clear, string.Empty, string.Empty);
        }

        var text = Truncate(ApplyFormat(options.Format, snapshot), options.MaxLength);
        if (text.Length == 0)
        {
            return options.KeepLastWhenHidden
                ? new Decision(ActionKind.Keep, string.Empty, string.Empty)
                : new Decision(ActionKind.Clear, string.Empty, string.Empty);
        }

        return new Decision(ActionKind.Show, text, BuildTitleJson(text, options));
    }

    public static bool PlayerAllowed(string? allowlist, string? player)
    {
        if (string.IsNullOrWhiteSpace(allowlist))
            return true;

        var name = (player ?? string.Empty).Trim();
        foreach (var part in allowlist.Split(','))
        {
            var entry = part.Trim();
            if (entry.Length == 0)
                continue;
            if (name.Equals(entry, StringComparison.OrdinalIgnoreCase))
                return true;

            var dot = name.IndexOf('.');
            if (dot > 0 && name[..dot].Equals(entry, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static string ApplyFormat(string? format, NowPlayingSnapshot snapshot)
    {
        if (string.IsNullOrEmpty(format))
            format = DefaultFormat;

        var sb = new StringBuilder(format.Length + 32);
        for (var i = 0; i < format.Length; i++)
        {
            if (format[i] == '{')
            {
                var end = format.IndexOf('}', i + 1);
                if (end > i)
                {
                    var key = format.Substring(i + 1, end - i - 1);
                    if (TryToken(key, snapshot, out var value))
                    {
                        sb.Append(value);
                        i = end;
                        continue;
                    }
                }
            }

            sb.Append(format[i]);
        }

        return sb.ToString();
    }

    public static string Truncate(string text, int maxLength)
    {
        var max = maxLength;
        if (max < 1)
            max = 1;
        if (max > HonorificMaxTitleLength)
            max = HonorificMaxTitleLength;

        var cleaned = StripControls(text);
        if (cleaned.Length <= max)
            return cleaned;
        if (max == 1)
            return Ellipsis;

        var cut = max - Ellipsis.Length;
        if (cut > 0 && cut <= cleaned.Length && char.IsHighSurrogate(cleaned[cut - 1]))
            cut--;
        if (cut < 1)
            return Ellipsis;
        return cleaned[..cut] + Ellipsis;
    }

    public static string BuildTitleJson(string title, Options options)
    {
        var sb = new StringBuilder(128);
        sb.Append("{\"Title\":");
        sb.Append(JsonSerializer.Serialize(title));
        sb.Append(",\"IsPrefix\":");
        sb.Append(options.IsPrefix ? "true" : "false");
        sb.Append(",\"IsOriginal\":false");
        if (options.UseColor)
            AppendVector(sb, "Color", options.Color);
        if (options.UseGlow)
            AppendVector(sb, "Glow", options.Glow);
        sb.Append('}');
        return sb.ToString();
    }

    private static bool ShouldShow(Options options, NowPlayingSnapshot snapshot)
    {
        if (!PlayerAllowed(options.PlayerAllowlist, snapshot.Player))
            return false;

        var status = snapshot.NormalizedStatus;
        if (status == "Playing")
            return true;
        if (status == "Paused" && !options.ShowOnlyWhilePlaying)
            return true;
        return false;
    }

    private static bool TryToken(string key, NowPlayingSnapshot snapshot, out string value)
    {
        switch (key)
        {
            case "title":
                value = snapshot.Title ?? string.Empty;
                return true;
            case "artist":
                value = snapshot.Artist ?? string.Empty;
                return true;
            case "album":
                value = snapshot.Album ?? string.Empty;
                return true;
            case "player":
                value = snapshot.Player ?? string.Empty;
                return true;
            default:
                value = string.Empty;
                return false;
        }
    }

    private static string StripControls(string text)
    {
        StringBuilder? sb = null;
        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsControl(text[i]))
                continue;
            sb ??= new StringBuilder(text.Length);
            sb.Append(text, 0, i);
            for (var j = i + 1; j < text.Length; j++)
            {
                if (!char.IsControl(text[j]))
                    sb.Append(text[j]);
            }

            return sb.ToString();
        }

        return text;
    }

    private static void AppendVector(StringBuilder sb, string name, Vector3 value)
    {
        sb.Append(",\"");
        sb.Append(name);
        sb.Append("\":{\"X\":");
        sb.Append(value.X.ToString("G9", CultureInfo.InvariantCulture));
        sb.Append(",\"Y\":");
        sb.Append(value.Y.ToString("G9", CultureInfo.InvariantCulture));
        sb.Append(",\"Z\":");
        sb.Append(value.Z.ToString("G9", CultureInfo.InvariantCulture));
        sb.Append('}');
    }
}
