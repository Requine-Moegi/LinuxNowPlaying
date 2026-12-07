using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace LinuxNowPlaying.Windows;

public sealed class SettingsWindow : Window, IDisposable
{
    private readonly Plugin plugin;

    public SettingsWindow(Plugin plugin)
        : base("Linux Now Playing###LinuxNowPlayingSettings")
    {
        this.plugin = plugin;
        this.Size = new Vector2(520, 640);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 360),
            MaximumSize = new Vector2(900, 1200),
        };
    }

    public void Dispose()
    {
    }

    public override void Draw()
    {
        var config = this.plugin.Configuration;
        var enabled = config.Enabled;
        if (ImGui.Checkbox("Enable", ref enabled))
        {
            config.Enabled = enabled;
            config.Save();
            this.plugin.ApplyNow();
        }

        ImGui.Separator();
        this.DrawHelperStatus();
        ImGui.Separator();
        this.DrawHonorificStatus();
        ImGui.Separator();
        this.DrawTitleSettings(config);
        ImGui.Separator();
        this.DrawPreview(config);
    }

    private void DrawHelperStatus()
    {
        var reader = this.plugin.Reader;
        ImGui.TextUnformatted(reader.Found ? "Helper file: found" : "Helper file: not found");
        if (!string.IsNullOrEmpty(reader.ActivePath))
            Wrapped(reader.ActivePath);
        if (!string.IsNullOrEmpty(reader.Error))
            Wrapped("Read error: " + reader.Error);

        var snapshot = reader.Snapshot;
        if (snapshot == null)
        {
            ImGui.Text("Current track: none");
        }
        else
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var age = now - snapshot.UpdatedUnixMs;
            if (age < 0)
                age = 0;
            Wrapped(
                $"Current track: {Display(snapshot.Title)} — {Display(snapshot.Artist)} ({Display(snapshot.Player)}, {snapshot.NormalizedStatus})");
            ImGui.TextUnformatted("Last update: " + FormatAge(age));
            if (snapshot.NormalizedStatus == "Playing" && age > 30_000)
            {
                ImGui.TextColored(
                    new Vector4(1f, 0.45f, 0.35f, 1f),
                    "Stale: status is Playing but the file has not updated for more than 30 s.");
            }
        }

        if (reader.Candidates.Count > 0 && ImGui.TreeNode("Paths checked"))
        {
            foreach (var path in reader.Candidates)
                Wrapped(path);
            ImGui.TreePop();
        }
    }

    private void DrawHonorificStatus()
    {
        var honorific = this.plugin.Honorific;
        Wrapped("Honorific: " + honorific.StatusText);
        if (!honorific.IsReady)
            Wrapped("Honorific is not available. The title is left unchanged.");
    }

    private void DrawTitleSettings(Configuration config)
    {
        var format = config.Format ?? TitleFormatter.DefaultFormat;
        ImGui.Text("Format");
        if (ImGui.InputText("##format", ref format, 200))
        {
            config.Format = format;
            config.Save();
        }

        ImGui.TextDisabled("Default: ♪ {title}. Tokens: {title} {artist} {album} {player}");

        var length = config.MaxLength;
        if (length < 1)
            length = 1;
        if (length > TitleFormatter.HonorificMaxTitleLength)
            length = TitleFormatter.HonorificMaxTitleLength;
        if (ImGui.SliderInt("Max length", ref length, 1, TitleFormatter.HonorificMaxTitleLength))
        {
            config.MaxLength = length;
            config.Save();
        }

        ImGui.TextDisabled($"The song title is shortened with … so the whole title stays within this length. Honorific's limit is {TitleFormatter.HonorificMaxTitleLength}.");

        var prefix = config.IsPrefix;
        if (ImGui.RadioButton("Suffix", !prefix))
        {
            config.IsPrefix = false;
            config.Save();
        }

        ImGui.SameLine();
        if (ImGui.RadioButton("Prefix", prefix))
        {
            config.IsPrefix = true;
            config.Save();
        }

        var useColor = config.UseColor;
        if (ImGui.Checkbox("Color", ref useColor))
        {
            config.UseColor = useColor;
            config.Save();
        }

        if (useColor)
        {
            var color = new Vector3(config.ColorR, config.ColorG, config.ColorB);
            if (ImGui.ColorEdit3("Title color", ref color))
            {
                config.ColorR = color.X;
                config.ColorG = color.Y;
                config.ColorB = color.Z;
                config.Save();
            }
        }

        var useGlow = config.UseGlow;
        if (ImGui.Checkbox("Glow", ref useGlow))
        {
            config.UseGlow = useGlow;
            config.Save();
        }

        if (useGlow)
        {
            var glow = new Vector3(config.GlowR, config.GlowG, config.GlowB);
            if (ImGui.ColorEdit3("Title glow", ref glow))
            {
                config.GlowR = glow.X;
                config.GlowG = glow.Y;
                config.GlowB = glow.Z;
                config.Save();
            }
        }

        var onlyPlaying = config.ShowOnlyWhilePlaying;
        if (ImGui.Checkbox("Show only while Playing", ref onlyPlaying))
        {
            config.ShowOnlyWhilePlaying = onlyPlaying;
            config.Save();
        }

        var behavior = config.KeepLastWhenHidden ? 1 : 0;
        string[] behaviors = ["Clear title", "Keep last title"];
        if (ImGui.Combo("When not shown", ref behavior, behaviors, behaviors.Length))
        {
            config.KeepLastWhenHidden = behavior == 1;
            config.Save();
        }

        ImGui.TextDisabled("Applies to Paused when \"show only while Playing\" is on, and to Stopped.");

        var allow = config.PlayerAllowlist ?? string.Empty;
        ImGui.Text("Player allowlist");
        if (ImGui.InputText("##allowlist", ref allow, 300))
        {
            config.PlayerAllowlist = allow;
            config.Save();
        }

        ImGui.TextDisabled("Comma-separated playerctl names, for example spotify, firefox. Empty allows any.");

        var path = config.PathOverride ?? string.Empty;
        ImGui.Text("Path override");
        if (ImGui.InputText("##path", ref path, 500))
        {
            config.PathOverride = path;
            config.Save();
        }

        ImGui.TextDisabled(@"Wine path to nowplaying.json. Empty tries Z:\run\user\<uid> then Z:\tmp.");
    }

    private void DrawPreview(Configuration config)
    {
        ImGui.Text("Preview");
        if (!config.Enabled)
        {
            ImGui.TextUnformatted("(title cleared, plugin disabled)");
            return;
        }

        var decision = TitleFormatter.Decide(config.ToOptions(), this.plugin.Reader.Snapshot);
        switch (decision.Kind)
        {
            case TitleFormatter.ActionKind.Show:
                var place = config.IsPrefix ? "Prefix" : "Suffix";
                Wrapped(place + ": " + decision.Text);
                if (config.UseColor || config.UseGlow)
                {
                    ImGui.TextDisabled(
                        (config.UseColor ? "color on" : "color off") + ", " + (config.UseGlow ? "glow on" : "glow off"));
                }

                break;
            case TitleFormatter.ActionKind.Keep:
                ImGui.TextUnformatted("(keeping last title)");
                break;
            default:
                ImGui.TextUnformatted("(title cleared)");
                break;
        }
    }

    private static void Wrapped(string text)
    {
        var wrap = ImGui.GetCursorPos().X + ImGui.GetContentRegionAvail().X;
        ImGui.PushTextWrapPos(wrap);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    private static string Display(string? value)
    {
        return string.IsNullOrEmpty(value) ? "(empty)" : value;
    }

    private static string FormatAge(long ageMs)
    {
        if (ageMs < 10_000)
            return $"{ageMs / 1000.0:0.0} s ago";
        if (ageMs < 120_000)
            return $"{ageMs / 1000} s ago";
        return $"{ageMs / 60_000} min ago";
    }
}
