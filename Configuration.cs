using System.Numerics;
using Dalamud.Configuration;

namespace LinuxNowPlaying;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool Enabled { get; set; } = true;

    public string Format { get; set; } = TitleFormatter.DefaultFormat;

    public int MaxLength { get; set; } = TitleFormatter.HonorificMaxTitleLength;

    public bool IsPrefix { get; set; }

    public bool UseColor { get; set; }

    public float ColorR { get; set; } = 1f;

    public float ColorG { get; set; } = 1f;

    public float ColorB { get; set; } = 1f;

    public bool UseGlow { get; set; }

    public float GlowR { get; set; } = 1f;

    public float GlowG { get; set; } = 1f;

    public float GlowB { get; set; } = 1f;

    public bool ShowOnlyWhilePlaying { get; set; } = true;

    public bool KeepLastWhenHidden { get; set; }

    public string PlayerAllowlist { get; set; } = string.Empty;

    public string PathOverride { get; set; } = string.Empty;

    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }

    public TitleFormatter.Options ToOptions()
    {
        var max = this.MaxLength;
        if (max < 1)
            max = 1;
        if (max > TitleFormatter.HonorificMaxTitleLength)
            max = TitleFormatter.HonorificMaxTitleLength;

        return new TitleFormatter.Options(
            string.IsNullOrEmpty(this.Format) ? TitleFormatter.DefaultFormat : this.Format,
            max,
            this.IsPrefix,
            this.UseColor,
            new Vector3(this.ColorR, this.ColorG, this.ColorB),
            this.UseGlow,
            new Vector3(this.GlowR, this.GlowG, this.GlowB),
            this.ShowOnlyWhilePlaying,
            this.KeepLastWhenHidden,
            this.PlayerAllowlist ?? string.Empty);
    }
}
