# Linux Now Playing

Dalamud plugin that reads the track playing on the Linux host and sets it as the local player's title through the [Honorific](https://github.com/Caraxi/Honorific) plugin.

FFXIV is running under Wine (XIVLauncher / xlcore). Wine cannot see the host D-Bus session, so a small host helper writes now-playing JSON and the plugin reads that file through Wine's `Z:` drive.

## Requirements

- Dalamud API 15
- The Honorific plugin
- `playerctl` on the host:

```
sudo dnf install playerctl
```

## Helper

From a checkout of this repo:

```
./helper/install.sh
```

That copies `helper/linux-nowplaying.sh` to `~/.local/bin/linux-nowplaying.sh`, installs `helper/linux-nowplaying.service` as a systemd user unit, and enables it.

The script runs `playerctl --follow --format ... metadata` (the format includes player, status, title, artist, and album) and `playerctl --follow --format '{{status}}' status`. It restarts playerctl if that process exits. If no player is available it writes status `Stopped`.

JSON is written atomically (temp file, then rename) to `$XDG_RUNTIME_DIR/linux-nowplaying/nowplaying.json`. If `XDG_RUNTIME_DIR` is unset or not a directory, the file is `/tmp/linux-nowplaying/nowplaying.json`.

Fields: `player`, `title`, `artist`, `album`, `status` (`Playing`, `Paused`, or `Stopped`), `updatedUnixMs`.

The user unit is `WantedBy=default.target`, so it starts with the user session. It sets `DBUS_SESSION_BUS_ADDRESS=unix:path=%t/bus` so `playerctl` can see the session bus. Stop it with `systemctl --user stop linux-nowplaying.service`.

## Plugin

`/linuxnowplaying` and `/lnp` open the settings window. The plugin installer's Main and Config buttons open the same window.

The plugin polls about once a second. It parses the file again only when the modification time or length changes. Default search order, unless a path override is set:

1. `XDG_RUNTIME_DIR` (when that variable is visible inside Wine), as `Z:` plus that path
2. `Z:\run\user\<uid>\linux-nowplaying\nowplaying.json` for `UID` when that variable is set, then for uids 1000 through 1010
3. `Z:\tmp\linux-nowplaying\nowplaying.json`

Default title format is `♪ {title}`. The format string is still configurable. Tokens are `{title}`, `{artist}`, `{album}`, and `{player}`. The length setting defaults to 32. Honorific's `Plugin.MaxTitleLength` is 32, and `CustomTitle.IsValid` rejects a longer string and any control character, so the setting cannot go above 32. When the result is longer than that, the song title is shortened and `…` is added to the title. The rest of the format stays. Control characters are removed.

Color and glow are off by default. When enabled they are sent as Honorific `TitleData` `Color` and `Glow` (`{"X","Y","Z"}` vectors). Prefix or suffix is `TitleData.IsPrefix`.

"Show only while Playing" is on by default. Paused and Stopped then count as hidden. "When not shown" is either "Clear title" (default, calls `Honorific.ClearCharacterTitle`) or "Keep last title". The title is also cleared when the plugin is disabled, on logout, and when the plugin is disposed. It is applied again when Honorific sends `Honorific.Ready`, on login, on zone change, and when the formatted text changes. IPC is not called again while the payload is unchanged, except for a short retry after login, zone change, and Honorific becoming ready (Honorific drops IPC titles when the character object goes away).

An optional player allowlist is a comma-separated list of playerctl names (`spotify, firefox`). Empty allows any player. `firefox` also matches `firefox.instance123`.

If Honorific is not installed, or its API major version is not 3, the settings window says so and the plugin does not call IPC.

## Who can see the title

Honorific draws titles by rewriting nameplates in the local client (`AfterNameplateUpdate`). It does not send them over the network. When the local player's title changes it emits `Honorific.LocalCharacterTitleChanged` so another plugin can forward the JSON. Another person sees this title only if their client also runs Honorific, which is what applies the nameplate. Honorific's own issue tracker (issue 10) describes friends' custom titles showing up through Mare Synchronos; that sync plugin, or another one that subscribes to the same IPC, has to carry the title. This plugin does not talk to Mare.

Checked against Honorific master, IPC major 3 minor 2 (`IpcProvider.cs`).

## Build

```
dotnet build -c Release
```

DalamudPackager writes `LinuxNowPlaying.json` and `latest.zip` under the Release output directory. The project targets `net10.0-windows` with Dalamud.NET.Sdk 15.0.0 (Dalamud API 15).
