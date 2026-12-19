# VaultTube

A private, custom YouTube desktop client written in C# with Avalonia. It uses yt-dlp to resolve streams
and mpv to play them (4K, up to 60fps).

Status: **v0.1.0**, Phase 0 (setup) and Phase 1 (pipeline). Paste a link, load it, and play it in mpv.

## Requirements

- .NET SDK 10 (if you have an older SDK, change `TargetFramework` in `Directory.Build.props`)
- [mpv](https://mpv.io/) on your PATH (Fedora: `sudo dnf install mpv`)
- [yt-dlp](https://github.com/yt-dlp/yt-dlp) on your PATH (keep it up to date: `yt-dlp -U`)
- A JavaScript runtime for yt-dlp, such as [Deno](https://deno.com/). Recent yt-dlp versions need one
  for full YouTube support.
- ffmpeg (needed later for downloads)

You can also drop `yt-dlp` and `mpv` into `src/VaultTube.Desktop/tools/` for a portable setup.
Tool lookup order: path in `settings.json`, then `tools/`, then PATH.

## Run

```bash
dotnet restore
dotnet run --project src/VaultTube.Desktop
dotnet test
```

## Settings

Stored in `~/.config/VaultTube/settings.json` (Linux) or `%APPDATA%\VaultTube\settings.json` (Windows).

| Setting | Values | Notes |
| --- | --- | --- |
| `Codec` | `Auto`, `Av1`, `Vp9`, `H264` | `Auto` prefers VP9, then AV1, then H.264 |
| `Smoothness` | `Off`, `Smooth`, `Motion` | YouTube serves at most 60fps; the other modes add synthetic frames. `Motion` is not implemented yet and behaves like `Smooth` |
| `MaxHeight` | number or null | Caps video height, e.g. 1080 |
| `YtDlpPath` / `MpvPath` | path or null | Overrides tool lookup |

## Layout

```
src/VaultTube.Core      models and services (yt-dlp, format picking, mpv launcher, settings)
src/VaultTube.Desktop   Avalonia app (MVVM)
tests/VaultTube.Tests   xUnit tests
```

## Roadmap

The full checklist lives in the Claude project doc `youtube-app-checklist.md`.
Next up: embed libmpv in the window (Phase 2), then Google sign-in and notifications (Phase 3).
