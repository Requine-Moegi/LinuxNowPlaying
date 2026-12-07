using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace LinuxNowPlaying;

public static class TitleFormatter
{
    // Honorific Plugin.MaxTitleLength. CustomTitle.IsValid rejects anything longer, and any control character.
    public const int HonorificMaxTitleLength = 32;

    public const string DefaultFormat = "♪ {title}";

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

        var text = FormatTitle(options.Format, snapshot, options.MaxLength);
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

    // The length cap is the whole string Honorific will accept. Characters are removed from {title}, and … is added there.
    public static string FormatTitle(string? format, NowPlayingSnapshot snapshot, int maxLength)
    {
        var max = ClampLength(maxLength);
        var cleaned = snapshot with
        {
            Title = StripControls(snapshot.Title ?? string.Empty),
            Artist = StripControls(snapshot.Artist ?? string.Empty),
            Album = StripControls(snapshot.Album ?? string.Empty),
            Player = StripControls(snapshot.Player ?? string.Empty),
        };

        var full = ApplyFormat(format, cleaned);
        if (full.Length <= max)
            return full;

        if (string.IsNullOrEmpty(format))
            format = DefaultFormat;
        if (!format.Contains("{title}", StringComparison.Ordinal))
            return Truncate(full, max);

        var title = cleaned.Title ?? string.Empty;
        var withoutTitle = ApplyFormat(format, cleaned with { Title = string.Empty });
        if (withoutTitle.Length > max || title.Length == 0)
            return Truncate(withoutTitle, max);

        var best = withoutTitle;
        var low = 0;
        var high = title.Length - 1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            var candidate = ApplyFormat(format, cleaned with { Title = TitlePiece(title, mid) });
            if (candidate.Length <= max)
            {
                best = candidate;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return best;
    }

    public static string Truncate(string text, int maxLength)
    {
        var max = ClampLength(maxLength);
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

    private static int ClampLength(int maxLength)
    {
        if (maxLength < 1)
            return 1;
        if (maxLength > HonorificMaxTitleLength)
            return HonorificMaxTitleLength;
        return maxLength;
    }

    // keep is how many title characters to retain before the ellipsis. Zero keeps only the ellipsis.
    private static string TitlePiece(string title, int keep)
    {
        if (keep >= title.Length)
            return title;
        if (keep > 0 && char.IsHighSurrogate(title[keep - 1]))
            keep--;
        if (keep <= 0)
            return Ellipsis;
        return title[..keep] + Ellipsis;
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
