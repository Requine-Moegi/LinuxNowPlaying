namespace LinuxNowPlaying;

public static class NowPlayingPaths
{
    public const string FileName = "nowplaying.json";

    public static IReadOnlyList<string> Candidates(string? pathOverride, string? xdgRuntimeDir, string? uidEnv)
    {
        if (!string.IsNullOrWhiteSpace(pathOverride))
            return [pathOverride.Trim()];

        var list = new List<string>();
        var fromRuntime = WineJsonFromRuntimeDir(xdgRuntimeDir);
        if (fromRuntime != null)
            list.Add(fromRuntime);

        if (int.TryParse(uidEnv, out var uid) && uid >= 0)
            AddUid(list, uid);

        for (var id = 1000; id <= 1010; id++)
            AddUid(list, id);

        AddDistinct(list, @"Z:\tmp\linux-nowplaying\nowplaying.json");
        return list;
    }

    public static string? WineJsonFromRuntimeDir(string? runtimeDir)
    {
        if (string.IsNullOrWhiteSpace(runtimeDir))
            return null;

        var dir = runtimeDir.Trim().Replace('/', '\\').TrimEnd('\\');
        if (dir.EndsWith(FileName, StringComparison.OrdinalIgnoreCase))
        {
            if (dir.StartsWith("Z:", StringComparison.OrdinalIgnoreCase))
                return dir;
            if (dir.StartsWith('\\'))
                return "Z:" + dir;
            return null;
        }

        const string suffix = @"\linux-nowplaying\nowplaying.json";
        if (dir.StartsWith("Z:", StringComparison.OrdinalIgnoreCase))
            return dir + suffix;
        if (dir.StartsWith('\\'))
            return "Z:" + dir + suffix;
        return null;
    }

    private static void AddUid(List<string> list, int uid)
    {
        AddDistinct(list, $@"Z:\run\user\{uid}\linux-nowplaying\nowplaying.json");
    }

    private static void AddDistinct(List<string> list, string path)
    {
        if (!list.Contains(path, StringComparer.OrdinalIgnoreCase))
            list.Add(path);
    }
}
