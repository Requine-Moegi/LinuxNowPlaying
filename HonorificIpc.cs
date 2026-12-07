using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace LinuxNowPlaying;

// Honorific IpcProvider (Caraxi/Honorific master, API major 3 minor 2):
//   Honorific.ApiVersion() -> (uint major, uint minor)
//   Honorific.SetCharacterTitle(int objectIndex, string titleDataJson)
//   Honorific.ClearCharacterTitle(int objectIndex)
//   Honorific.Ready() / Honorific.Disposing()  (no arguments)
// TitleData JSON fields used here: Title, IsPrefix, IsOriginal, Color {X,Y,Z}, Glow {X,Y,Z}.
public sealed class HonorificIpc : IDisposable
{
    public const uint SupportedMajorVersion = 3;
    public const int LocalPlayerObjectIndex = 0;

    private readonly ICallGateSubscriber<(uint, uint)> apiVersion;
    private readonly ICallGateSubscriber<int, string, object> setTitle;
    private readonly ICallGateSubscriber<int, object> clearTitle;
    private readonly ICallGateSubscriber<object> ready;
    private readonly ICallGateSubscriber<object> disposing;
    private readonly Action readyHandler;
    private readonly Action disposingHandler;
    private bool subscribed;

    public HonorificIpc(IDalamudPluginInterface pluginInterface, Action onReady, Action onDisposing)
    {
        this.readyHandler = onReady;
        this.disposingHandler = onDisposing;
        this.apiVersion = pluginInterface.GetIpcSubscriber<(uint, uint)>("Honorific.ApiVersion");
        this.setTitle = pluginInterface.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle");
        this.clearTitle = pluginInterface.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle");
        this.ready = pluginInterface.GetIpcSubscriber<object>("Honorific.Ready");
        this.disposing = pluginInterface.GetIpcSubscriber<object>("Honorific.Disposing");
        this.StatusText = "Not found";

        try
        {
            this.ready.Subscribe(this.readyHandler);
            this.disposing.Subscribe(this.disposingHandler);
            this.subscribed = true;
        }
        catch (Exception ex)
        {
            this.StatusText = "IPC subscribe failed: " + ex.Message;
        }
    }

    public bool IsReady { get; private set; }

    public uint? Major { get; private set; }

    public uint? Minor { get; private set; }

    public string StatusText { get; private set; }

    public void Probe()
    {
        try
        {
            if (!this.apiVersion.HasFunction)
            {
                this.MarkUnavailable();
                return;
            }

            var (major, minor) = this.apiVersion.InvokeFunc();
            this.Major = major;
            this.Minor = minor;
            if (major != SupportedMajorVersion)
            {
                this.IsReady = false;
                this.StatusText = $"Incompatible API {major}.{minor} (need major {SupportedMajorVersion})";
                return;
            }

            if (!this.setTitle.HasAction || !this.clearTitle.HasAction)
            {
                this.IsReady = false;
                this.StatusText = $"Detected {major}.{minor}, title calls missing";
                return;
            }

            this.IsReady = true;
            this.StatusText = $"Detected {major}.{minor}";
        }
        catch (Exception)
        {
            this.MarkUnavailable();
        }
    }

    public void MarkUnavailable()
    {
        this.IsReady = false;
        this.Major = null;
        this.Minor = null;
        this.StatusText = "Not found";
    }

    public bool TrySetTitle(string titleJson)
    {
        if (!this.IsReady || string.IsNullOrEmpty(titleJson))
            return false;

        try
        {
            this.setTitle.InvokeAction(LocalPlayerObjectIndex, titleJson);
            return true;
        }
        catch (Exception)
        {
            this.IsReady = false;
            this.StatusText = "Not found";
            return false;
        }
    }

    public bool TryClearTitle()
    {
        if (!this.IsReady)
            return false;

        try
        {
            this.clearTitle.InvokeAction(LocalPlayerObjectIndex);
            return true;
        }
        catch (Exception)
        {
            this.IsReady = false;
            this.StatusText = "Not found";
            return false;
        }
    }

    public void Dispose()
    {
        if (!this.subscribed)
            return;

        this.subscribed = false;
        try
        {
            this.ready.Unsubscribe(this.readyHandler);
        }
        catch (Exception)
        {
            // Honorific may already be gone.
        }

        try
        {
            this.disposing.Unsubscribe(this.disposingHandler);
        }
        catch (Exception)
        {
            // Honorific may already be gone.
        }
    }
}
