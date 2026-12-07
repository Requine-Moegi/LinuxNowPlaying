using System.Diagnostics;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LinuxNowPlaying.Windows;

namespace LinuxNowPlaying;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/linuxnowplaying";
    private const string CommandAlias = "/lnp";
    private const int ReapplyPolls = 15;

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly Stopwatch pollWatch = Stopwatch.StartNew();
    private readonly NowPlayingReader reader = new();
    private readonly HonorificIpc honorific;
    private readonly SettingsWindow settingsWindow;
    private readonly WindowSystem windowSystem;

    private int forcePolls;
    private bool blockTitle;
    private bool disposed;
    private string? appliedSignature;
    private string? lastShownJson;
    private string? loggedPath;
    private bool loggedMissing;
    private string? loggedHonorific;
    private volatile bool honorificReadyPulse;
    private volatile bool honorificDisposedPulse;

    public Plugin()
    {
        this.Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        var max = this.Configuration.MaxLength;
        if (max < 1 || max > TitleFormatter.HonorificMaxTitleLength)
        {
            this.Configuration.MaxLength = Math.Clamp(max, 1, TitleFormatter.HonorificMaxTitleLength);
            this.Configuration.Save();
        }

        this.honorific = new HonorificIpc(PluginInterface, this.OnHonorificReady, this.OnHonorificDisposing);
        this.windowSystem = new WindowSystem("LinuxNowPlaying");
        this.settingsWindow = new SettingsWindow(this);
        this.windowSystem.AddWindow(this.settingsWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Open Linux Now Playing settings.",
        });
        CommandManager.AddHandler(CommandAlias, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Open Linux Now Playing settings.",
        });

        PluginInterface.UiBuilder.Draw += this.windowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi += this.ToggleSettings;
        PluginInterface.UiBuilder.OpenMainUi += this.ToggleSettings;
        ClientState.Login += this.OnLogin;
        ClientState.Logout += this.OnLogout;
        ClientState.TerritoryChanged += this.OnTerritoryChanged;
        Framework.Update += this.OnFrameworkUpdate;

        this.honorific.Probe();
        Log.Information($"Linux Now Playing loaded. Honorific: {this.honorific.StatusText}");
    }

    public Configuration Configuration { get; }

    public NowPlayingReader Reader => this.reader;

    public HonorificIpc Honorific => this.honorific;

    public string? LastShownJson => this.lastShownJson;

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.blockTitle = true;
        Framework.Update -= this.OnFrameworkUpdate;
        ClientState.TerritoryChanged -= this.OnTerritoryChanged;
        ClientState.Logout -= this.OnLogout;
        ClientState.Login -= this.OnLogin;
        PluginInterface.UiBuilder.OpenMainUi -= this.ToggleSettings;
        PluginInterface.UiBuilder.OpenConfigUi -= this.ToggleSettings;
        PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;

        this.SendClear(force: true);
        this.honorific.Dispose();
        this.windowSystem.RemoveAllWindows();
        CommandManager.RemoveHandler(CommandName);
        CommandManager.RemoveHandler(CommandAlias);
    }

    public void ApplyNow()
    {
        this.appliedSignature = null;
        this.Apply();
    }

    private void OnCommand(string command, string args)
    {
        this.settingsWindow.Toggle();
    }

    private void ToggleSettings()
    {
        this.settingsWindow.Toggle();
    }

    private void OnLogin()
    {
        this.blockTitle = false;
        this.forcePolls = ReapplyPolls;
        this.appliedSignature = null;
    }

    private void OnLogout(int type, int code)
    {
        _ = type;
        _ = code;
        this.blockTitle = true;
        this.forcePolls = 0;
        this.lastShownJson = null;
        this.SendClear(force: true);
    }

    private void OnTerritoryChanged(uint territoryType)
    {
        _ = territoryType;
        this.forcePolls = ReapplyPolls;
        this.appliedSignature = null;
    }

    private void OnHonorificReady()
    {
        this.honorificReadyPulse = true;
    }

    private void OnHonorificDisposing()
    {
        this.honorificDisposedPulse = true;
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        _ = framework;
        if (this.disposed)
            return;

        if (this.honorificDisposedPulse)
        {
            this.honorificDisposedPulse = false;
            this.honorific.MarkUnavailable();
            this.appliedSignature = null;
        }

        var readyPulse = this.honorificReadyPulse;
        if (readyPulse)
        {
            this.honorificReadyPulse = false;
            this.appliedSignature = null;
            this.forcePolls = ReapplyPolls;
        }

        if (!readyPulse && this.pollWatch.ElapsedMilliseconds < 1000)
            return;

        this.pollWatch.Restart();
        this.Apply();
    }

    private void Apply()
    {
        if (this.disposed)
            return;

        try
        {
            this.reader.Poll(this.Configuration.PathOverride);
            this.NoteFileStatus();
            this.honorific.Probe();
            this.NoteHonorificStatus();
            var force = this.forcePolls > 0;
            this.PushTitle(force);
            if (this.forcePolls > 0)
                this.forcePolls--;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Now-playing update failed.");
        }
    }

    private void NoteFileStatus()
    {
        if (this.reader.Found)
        {
            this.loggedMissing = false;
            if (this.loggedPath == this.reader.ActivePath)
                return;
            this.loggedPath = this.reader.ActivePath;
            Log.Information($"Now-playing file: {this.reader.ActivePath}");
            return;
        }

        if (this.loggedMissing)
            return;
        this.loggedMissing = true;
        this.loggedPath = null;
        Log.Information("Now-playing file not found.");
    }

    private void NoteHonorificStatus()
    {
        if (this.loggedHonorific == this.honorific.StatusText)
            return;
        this.loggedHonorific = this.honorific.StatusText;
        Log.Information($"Honorific: {this.honorific.StatusText}");
    }

    private void PushTitle(bool force)
    {
        if (!this.Configuration.Enabled || this.blockTitle || !ClientState.IsLoggedIn)
        {
            this.lastShownJson = null;
            this.SendClear(force);
            return;
        }

        var decision = TitleFormatter.Decide(this.Configuration.ToOptions(), this.reader.Snapshot);
        switch (decision.Kind)
        {
            case TitleFormatter.ActionKind.Show:
                this.lastShownJson = decision.Json;
                this.SendSet(decision.Json, force);
                break;
            case TitleFormatter.ActionKind.Keep:
                if (force && this.lastShownJson != null)
                    this.SendSet(this.lastShownJson, force: true);
                break;
            default:
                this.lastShownJson = null;
                this.SendClear(force);
                break;
        }
    }

    private void SendSet(string json, bool force)
    {
        var signature = "set:" + json;
        if (!force && signature == this.appliedSignature)
            return;
        if (!this.honorific.TrySetTitle(json))
            return;
        this.appliedSignature = signature;
    }

    private void SendClear(bool force)
    {
        const string signature = "clear";
        if (!force && signature == this.appliedSignature)
            return;
        if (!this.honorific.TryClearTitle())
            return;
        this.appliedSignature = signature;
    }
}
