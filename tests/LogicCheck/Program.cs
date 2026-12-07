using System.Numerics;
using System.Text.Json;
using LinuxNowPlaying;

var failures = 0;

void Check(bool condition, string message)
{
    if (condition)
        return;
    failures++;
    Console.Error.WriteLine("FAIL: " + message);
}

var paths = NowPlayingPaths.Candidates(null, "/run/user/1000", "1000");
Check(paths[0] == @"Z:\run\user\1000\linux-nowplaying\nowplaying.json", "xdg path first");
Check(paths.Count(p => p.Contains(@"\1000\")) == 1, "uid 1000 not duplicated");
Check(paths.Contains(@"Z:\run\user\1010\linux-nowplaying\nowplaying.json"), "uid 1010");
Check(paths[^1] == @"Z:\tmp\linux-nowplaying\nowplaying.json", "tmp fallback last");

var uidFirst = NowPlayingPaths.Candidates(null, null, "1001");
Check(uidFirst[0] == @"Z:\run\user\1001\linux-nowplaying\nowplaying.json", "UID env before the scan");

var only = NowPlayingPaths.Candidates(@"Z:\custom\nowplaying.json", "/run/user/1000", "1000");
Check(only.Count == 1 && only[0] == @"Z:\custom\nowplaying.json", "override is the only path");

Check(
    NowPlayingPaths.WineJsonFromRuntimeDir(@"Z:/run/user/1000/") == @"Z:\run\user\1000\linux-nowplaying\nowplaying.json",
    "wine runtime dir");

var snap = new NowPlayingSnapshot
{
    Player = "spotify",
    Title = "Song",
    Artist = "Artist",
    Album = "Album",
    Status = "Playing",
    UpdatedUnixMs = 1,
};
var options = new TitleFormatter.Options(
    TitleFormatter.DefaultFormat, 32, false, false, Vector3.Zero, false, Vector3.Zero, true, false, "");
var shown = TitleFormatter.Decide(options, snap);
Check(shown.Kind == TitleFormatter.ActionKind.Show, "playing shows");
Check(shown.Text == "♪ Song", "default format");
Check(shown.Json.Contains("\"IsPrefix\":false", StringComparison.Ordinal), "suffix json");
Check(shown.Json.Contains("\"IsOriginal\":false", StringComparison.Ordinal), "not original");
Check(!shown.Json.Contains("\"Color\"", StringComparison.Ordinal), "no color by default");
Check(!shown.Json.Contains("\"Glow\"", StringComparison.Ordinal), "no glow by default");

var colored = options with { IsPrefix = true, UseColor = true, Color = new Vector3(0.25f, 0.5f, 1f), UseGlow = true, Glow = new Vector3(1f, 0f, 0f) };
var coloredDecision = TitleFormatter.Decide(colored, snap);
Check(coloredDecision.Json.Contains("\"IsPrefix\":true", StringComparison.Ordinal), "prefix json");
Check(coloredDecision.Json.Contains("\"X\":0.25", StringComparison.Ordinal), "color x uses a dot");
Check(coloredDecision.Json.Contains("\"Glow\"", StringComparison.Ordinal), "glow present");

using (var doc = JsonDocument.Parse(coloredDecision.Json))
{
    Check(doc.RootElement.GetProperty("Title").GetString() == "♪ Song", "title roundtrip");
    Check(doc.RootElement.GetProperty("Color").GetProperty("Y").GetDouble() == 0.5, "color y");
}

var longTitle = new string('a', 40);
var truncated = TitleFormatter.Truncate(longTitle, 32);
Check(truncated.Length == 32 && truncated.EndsWith('…'), "truncate to 32 with ellipsis");
Check(TitleFormatter.Truncate(longTitle, 100).Length == 32, "honorific cap");
Check(TitleFormatter.Truncate("a\nb\u0001c", 32) == "abc", "strip controls");

var longSnap = snap with { Title = longTitle };
var longShown = TitleFormatter.Decide(options, longSnap);
Check(longShown.Text == "♪ " + new string('a', 29) + "…", "default format truncates the title");
Check(longShown.Text.Length == 32, "default truncated length");

var customLong = TitleFormatter.Decide(options with { Format = "{title} - {artist}" }, longSnap);
Check(customLong.Text == new string('a', 22) + "… - Artist", "custom format keeps the artist and cuts the title");
Check(customLong.Text.Length == 32, "custom truncated length");

var quoted = snap with { Title = "say \"hi\"", Artist = "café" };
var quotedText = TitleFormatter.ApplyFormat("{title}|{artist}|{album}|{player}", quoted);
Check(quotedText == "say \"hi\"|café|Album|spotify", "tokens are single pass");
var quotedJson = TitleFormatter.BuildTitleJson(TitleFormatter.Truncate(quotedText, 32), options);
using (var doc = JsonDocument.Parse(quotedJson))
{
    Check(doc.RootElement.GetProperty("Title").GetString()!.Contains("say \"hi\"", StringComparison.Ordinal), "escaped quote");
}

Check(TitleFormatter.ApplyFormat("{title}", snap with { Title = "{artist}" }) == "{artist}", "values are not expanded");
Check(TitleFormatter.ApplyFormat("{Title}", snap) == "{Title}", "token case");

var paused = snap with { Status = "paused" };
Check(TitleFormatter.Decide(options, paused).Kind == TitleFormatter.ActionKind.Clear, "paused clears when only playing");
Check(TitleFormatter.Decide(options with { KeepLastWhenHidden = true }, paused).Kind == TitleFormatter.ActionKind.Keep, "paused can keep last");
Check(TitleFormatter.Decide(options with { ShowOnlyWhilePlaying = false }, paused).Kind == TitleFormatter.ActionKind.Show, "paused can show");
Check(TitleFormatter.Decide(options, snap with { Status = "Stopped" }).Kind == TitleFormatter.ActionKind.Clear, "stopped clears");
Check(TitleFormatter.Decide(options with { KeepLastWhenHidden = true }, null).Kind == TitleFormatter.ActionKind.Keep, "missing file keeps last");
Check(
    TitleFormatter.Decide(options with { PlayerAllowlist = "firefox, vlc" }, snap).Kind == TitleFormatter.ActionKind.Clear,
    "allowlist miss");
Check(
    TitleFormatter.Decide(options with { PlayerAllowlist = "spotify, firefox" }, snap with { Player = "Spotify" }).Kind == TitleFormatter.ActionKind.Show,
    "allowlist case");
Check(
    TitleFormatter.Decide(options with { PlayerAllowlist = "firefox" }, snap with { Player = "firefox.instance99" }).Kind == TitleFormatter.ActionKind.Show,
    "allowlist instance");

var dir = Directory.CreateTempSubdirectory("lnp-logic");
try
{
    var file = Path.Combine(dir.FullName, "nowplaying.json");
    var reader = new NowPlayingReader();
    reader.Poll(file);
    Check(!reader.Found && reader.ParseCount == 0, "missing file is not parsed");

    File.WriteAllText(file, """{"player":"mpv","title":"One","artist":"A","album":"B","status":"Playing","updatedUnixMs":10}""");
    reader.Poll(file);
    Check(reader.Found && reader.Snapshot?.Title == "One" && reader.ParseCount == 1, "first parse");
    reader.Poll(file);
    Check(reader.ParseCount == 1, "unchanged mtime is not parsed again");

    File.WriteAllText(file, """{"player":"mpv","title":"Two","artist":"A","album":"B","status":"Playing","updatedUnixMs":11}""");
    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
    reader.Poll(file);
    Check(reader.Snapshot?.Title == "Two" && reader.ParseCount == 2, "mtime change reparses");

    File.WriteAllText(file, "{not json");
    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(2));
    reader.Poll(file);
    Check(reader.Snapshot?.Title == "Two" && reader.Error != null, "bad json keeps the last snapshot");
}
finally
{
    dir.Delete(true);
}

if (!NowPlayingSnapshot.TryParse("""{"status":"Playing","title":"T","updatedUnixMs":5}""", out var partial, out var error))
    Check(false, "partial json: " + error);
else
    Check(partial!.NormalizedStatus == "Playing" && partial.Player == "" && partial.UpdatedUnixMs == 5, "partial json defaults");

if (failures != 0)
{
    Console.Error.WriteLine(failures + " failed");
    return 1;
}

Console.WriteLine("logic checks passed");
return 0;
