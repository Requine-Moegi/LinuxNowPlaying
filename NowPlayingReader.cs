namespace LinuxNowPlaying;

public sealed class NowPlayingReader
{
    private string? cachedOverride;
    private string? cachedPath;
    private DateTime cachedWriteUtc;
    private long cachedLength = -1;

    public bool Found { get; private set; }

    public string? ActivePath { get; private set; }

    public string? Error { get; private set; }

    public NowPlayingSnapshot? Snapshot { get; private set; }

    public IReadOnlyList<string> Candidates { get; private set; } = [];

    public int ParseCount { get; private set; }

    public void Poll(string? pathOverride)
    {
        var over = string.IsNullOrWhiteSpace(pathOverride) ? null : pathOverride.Trim();
        if (!string.Equals(over, this.cachedOverride, StringComparison.Ordinal))
        {
            this.cachedOverride = over;
            this.cachedPath = null;
            this.cachedLength = -1;
            this.cachedWriteUtc = default;
        }

        var candidates = NowPlayingPaths.Candidates(
            over,
            Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"),
            Environment.GetEnvironmentVariable("UID"));
        this.Candidates = candidates;

        var path = this.FindExisting(candidates);
        this.ActivePath = path ?? (candidates.Count > 0 ? candidates[0] : null);
        if (path == null)
        {
            this.Found = false;
            this.Snapshot = null;
            this.Error = null;
            this.cachedPath = null;
            this.cachedLength = -1;
            return;
        }

        this.Found = true;
        try
        {
            var writeUtc = File.GetLastWriteTimeUtc(path);
            var length = new FileInfo(path).Length;
            if (this.Snapshot != null
                && string.Equals(path, this.cachedPath, StringComparison.OrdinalIgnoreCase)
                && writeUtc == this.cachedWriteUtc
                && length == this.cachedLength)
            {
                return;
            }

            string text;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream))
            {
                text = reader.ReadToEnd();
            }

            this.cachedPath = path;
            this.cachedWriteUtc = writeUtc;
            this.cachedLength = length;
            this.ParseCount++;
            if (NowPlayingSnapshot.TryParse(text, out var snapshot, out var error))
            {
                this.Snapshot = snapshot;
                this.Error = null;
            }
            else
            {
                this.Error = error;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.Error = ex.Message;
        }
    }

    private string? FindExisting(IReadOnlyList<string> candidates)
    {
        if (this.cachedPath != null && FileExists(this.cachedPath))
            return this.cachedPath;

        this.cachedPath = null;
        foreach (var candidate in candidates)
        {
            if (FileExists(candidate))
                return candidate;
        }

        return null;
    }

    private static bool FileExists(string path)
    {
        try
        {
            return File.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
