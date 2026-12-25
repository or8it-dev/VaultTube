# VaultTube

A private, custom YouTube desktop client written in C# with Avalonia. It uses yt-dlp to find and resolve
videos and mpv to play them (4K, up to 60fps).

Status: **v0.19.0**. Search YouTube (or paste a link), browse results with thumbnails, open a video page,
pick a quality, and play it in mpv. Download videos, subscribe to channels without signing in, see a feed
of new uploads, and get desktop notifications.

## Requirements

- .NET SDK 10 (if you have an older SDK, change `TargetFramework` in `Directory.Build.props`)
- [mpv](https://mpv.io/) on your PATH (Fedora: `sudo dnf install mpv`)
- [yt-dlp](https://github.com/yt-dlp/yt-dlp) on your PATH
- A JavaScript runtime for yt-dlp, such as [Deno](https://deno.com/). Recent yt-dlp versions need one
  for full YouTube support.
- ffmpeg (needed for downloads that merge video and audio)
- `notify-send` for desktop notifications on Linux (Fedora: `sudo dnf install libnotify`)

You can also drop `yt-dlp` and `mpv` into `src/VaultTube.Desktop/tools/` for a portable setup.
Tool lookup order: path in `settings.json`, then `tools/`, then PATH.

## Run

```bash
dotnet restore
dotnet run --project src/VaultTube.Desktop
dotnet test
```

## Using it

- Type a search and press Enter. Click a result to open its video page.
- Pasting a link or an 11-character video ID opens that video directly. An all-lowercase 11-letter word
  such as "programming" is treated as a search, because real video IDs almost always mix in capitals,
  digits, "-" or "_".
- **Quality** lists each resolution and fps that exists for the video (for example `2160p60 Vp9`).
  "Best available" picks the highest resolution, then fps, then codec. Your choice carries over to the
  next video when the same resolution and fps exist.
- **Codec** restricts the list to one codec when the video offers it (useful on older GPUs).
- **Smoothness** adds synthetic frames: `Smooth` blends to your monitor's refresh rate; `Motion` is not
  implemented yet and behaves like `Smooth`. YouTube itself serves at most 60fps.
- Stream links are cached for 3 hours and re-resolved automatically when you press Play after that,
  because YouTube's stream URLs expire.
- **Update yt-dlp** runs `yt-dlp -U`. Installs from a package manager (dnf, pip) can't self-update;
  the message tells you so, and you update them the usual way.

### Themes (v0.19.0)

Settings > Appearance has 14 colour themes, dark and light, and the choice applies the moment you click it and
is remembered (`Theme` in settings.json): VaultTube Dark, VaultTube Light, Midnight, AMOLED Black, Nord, Dracula,
Solarized Dark, Solarized Light, Forest, Rose, Sunset, Ocean, Paper and Sky. The floating controls over the video
stay dark in every theme so they are readable on any picture. Every theme is checked by tests for readable text
(contrast ratios), so a new one can be added in `Services/Themes.cs` and it must pass before it ships.

**Pipeline fix:** the Flatpak job could fail at "Generating static deltas" (`Listing refs: opendir(refs/remotes)`)
because git does not keep empty folders, so the repository restored from `gh-pages` lacked ones ostree needs.
The workflow now recreates them.

### Dev and production channels (v0.18.0)

- **Every commit on `main` (or `master`) builds all packages and replaces the pre-release tagged `dev`.** Dev versions look like
  `0.18.0.123` (the version in `Directory.Build.props` plus the workflow run number), so they always rise and sort between releases.
- **Production** is unchanged: push a tag like `v0.18.0` and a normal release is made (the one GitHub calls "latest").
- **Settings > Updates > Update from** chooses the channel: *Production* (tagged releases) or *Development* (the `dev` build).
  Tick *Install updates automatically* to have the start-up check install what it finds (Linux packages still ask for your password).
- Moving from a dev build back to Production: the app only offers a release that is newer than your build, so you get the next tagged release.
- **Flatpak** has a branch per channel: stable `flatpak install --user https://or8it-dev.github.io/VaultTube/vaulttube.flatpakref`,
  dev `https://or8it-dev.github.io/VaultTube/vaulttube-dev.flatpakref`.

### Channel pages, packages and updates (v0.17.0)

- **Channel pages:** click a channel's avatar or name on a card, a row or the video page to open its profile: avatar, name,
  subscriber count, description, a Subscribe button and its latest videos (Load more goes to 100). Hide Shorts applies here too.
- **Releases build themselves.** Push a tag such as `v0.17.0` (`git tag v0.17.0 && git push --tags`) and
  `.github/workflows/release.yml` builds and attaches to a GitHub release:
  `vaulttube_<v>_amd64.deb`, `vaulttube-<v>-1.x86_64.rpm`, `VaultTube-<v>-x86_64.AppImage`,
  `VaultTube-<v>-win-x64-setup.exe` (installer), `VaultTube-<v>-win-x64-portable.exe`, `VaultTube-<v>-x86_64.flatpak`, and `SHA256SUMS`.
  Run the workflow by hand from the Actions tab to try the builds without releasing.
- **Updates:** Settings > Updates checks the GitHub releases (on start if you like) and installs the right file for how you
  installed: the .deb and .rpm through your package manager (asks for your password), the Windows installer silently, the
  AppImage and the portable .exe by replacing themselves. Downloads are checked against `SHA256SUMS`.
- **Flatpak updates** come from the repository the workflow publishes on GitHub Pages (branch `gh-pages`; enable Pages for that
  branch once). Add it once with
  `flatpak install --user https://or8it-dev.github.io/VaultTube/vaulttube.flatpakref`, then `flatpak update` (or your
  software center) picks up every release. The repository is unsigned.
- The release repository defaults to `or8it-dev/VaultTube` and can be changed in Settings > Updates. The repository (or at least its
  releases) must be **public**, otherwise the app and Flatpak can't download anything without signing in.

### Chapters, load more and more (v0.16.0)

- **Chapters:** videos with chapters list them in the three-line menu (click to jump) and show the current chapter's name under the title.
- **Load more results** button under the search results (up to 100).
- **Feed badge:** the Feed tab reads "Feed · 3 new" for videos published since you last opened it.
- **SponsorBlock categories:** choose which parts to skip (sponsors, self-promotion, reminders, intros, outros, previews, filler) in Settings > Playback.
- **File name template** for downloads in Settings > Downloads. Only a short list of yt-dlp fields and plain characters are accepted; anything else uses the default.

### Smooth motion and Hide Shorts (v0.15.0)

- Nothing snaps any more. Going to a video slides the video in while the grid fades into the compact list; the side panel,
  the top and bottom bars, the window margin, the pill and the fullscreen rail all glide with easing curves, and the
  seek bar thumb glides between the player's position reports. Overlays (Buffering, Paused, stats, the thumbnail cover)
  fade instead of popping.
- **Settings > Playback > Hide Shorts** removes Shorts from search results (by length and #shorts) and from the
  subscriptions feed (each recent feed video is checked against YouTube once), and refuses pasted Shorts links.
  It applies on the next search or feed refresh.

### Tools: no manual installs (v0.9.0)

**Settings > Tools** lists what VaultTube can find (yt-dlp, Deno, ffmpeg, libmpv, mpv) and fixes what is
missing in one click:

- **Install missing tools** downloads yt-dlp, Deno and ffmpeg (about 200 MB in total) from their official
  GitHub releases into `~/.local/share/VaultTube/tools` (Windows: `%LOCALAPPDATA%\VaultTube\tools`). Each
  download is checked against the checksum its project publishes, and the program is test-run before it
  replaces anything. Programs already on your computer are left alone.
- **Update all tools** downloads the newest copies of the ones VaultTube installed. The **Update yt-dlp**
  button in the status bar keeps working too (yt-dlp updates itself in place).
- **Install mpv** asks for your password (a normal system prompt) and runs your package manager once
  (Fedora: `pkexec dnf install -y mpv mpv-libs`). mpv and libmpv can't be copied into a folder like the
  others, because they depend on your system's video libraries.
- Nothing is lost when you rebuild or replace the app folder: the tools live in your user folder. You can
  also drop programs into a `tools` folder next to the app; that works too.
- On a first run without yt-dlp, VaultTube opens the Settings tab by itself.

### Embedded player (v0.8.0)

Videos now play inside the VaultTube window using libmpv, with pause, seek bar, +/-10 seconds, volume and
speed controls. Click the video to pause. Keyboard (when you aren't typing): Space pauses, Left/Right seek
5 seconds, Up/Down change the volume. Volume is remembered.

**Pop out** (next to Stop) moves what you're watching into a normal mpv window, from the same spot, for
fullscreen, mpv's own shortcuts and the Smooth/Motion frame smoothing. **Settings > Player** chooses
where Play opens videos (in the window, or always in a mpv window) and the look of the pop-out window:
"VaultTube style" shows the video title, uses larger on-screen text, a bigger cache and a sensible window
size; "Plain mpv" is mpv exactly as it ships.

Requirements: libmpv (Fedora: `sudo dnf install mpv-libs`, which `mpv` normally already pulls in). If it
is missing, or OpenGL drawing can't start, VaultTube says so and uses the mpv window instead.

If the embedded picture misbehaves, these `settings.json` values help:

| Problem | Setting |
| --- | --- |
| Picture is upside down | `"EmbeddedFlipY": false` |
| Black picture, stutter or high CPU | `"EmbeddedHwdec": "no"` (software decoding) or `"auto-safe"` |
| Anything else | `"PlayerMode": "ExternalWindow"` (or Settings > Player) |

**Browsing** looks like YouTube now: with no video open, Search and Feed fill the window as a grid of big
cards (thumbnail, duration badge, channel, views, age). Opening a video shrinks the lists to a side column;
**Back to browsing** returns to the grid.

**Theme.** Colors live in `App.axaml` (`VtBlue` #2e5799, `VtHighlight` #6684fa, greys #515152 / #3f4145 / #303236);
change them there.

**Look.** YouTube-style: filter-chip tabs, a wide search bar with the button attached, cards that lift on
hover, thumbnails that fade in, a NEW chip for uploads under 2 days old, a colored avatar per channel, and a
watch page with the channel row and a white Subscribe button. The control pill, rail and up-next panel fade
in and out. Icons come from the Flaticon UIcons fonts (`src/VaultTube.Desktop/Assets/Fonts`, glyph codes in
App.axaml as `GI...` resources).

**Credits.** Icons: [Flaticon UIcons](https://www.flaticon.com/uicons) by Flaticon (freepik-company/flaticon-uicons),
used under the Flaticon license, which requires crediting Flaticon. The license text is in
`Assets/Fonts/FLATICON-LICENSE.txt`. Keep this credit if you share the app.

**Video menu.** Under the video are the title, a Play button and a three-line menu button. The menu holds
quality, codec, smoothness, audio language, Stop, Pop out, Download, Subscribe, Watch later, playlists, the stats
switch and the description. The video takes all the remaining room.

**Auto-hide.** While a video plays, the control pill, the fullscreen rail and the "up next" side panel hide after
3 seconds without mouse or keyboard activity and come back when you move.

**Stats overlay.** Press `I` (or tick it in the menu) for resolution, fps, codecs and bitrates, decoder,
dropped frames and buffer.

**SponsorBlock.** Settings > Playback: skips sponsor, self-promotion and like/subscribe reminder segments in the
embedded player. Off by default; it sends only the first 4 characters of a hash of the video ID.

**Hardware decoding.** Settings > Player > Video decoder (Automatic, zero-copy, NVIDIA NVDEC, VAAPI, Software)
applies to the next video. The stats overlay (`I`) shows the active decoder; when it says software, the reasons
mpv reported are in `player.log`.

**Settings** are split into tabs: Tools, Player, Playback, Downloads, Subscriptions, Paths.

**Player layout.** Windowed: the video sits on the left with a floating control pill (-10s, play/pause, +10s,
seek bar, volume, speed, Pop out, Fullscreen) and the "up next" list on the right. Fullscreen (button, `F`, or
double-click the video; `Esc` leaves): only a side rail of buttons and a seek bar over the video. The rail does
not auto-hide yet.

**If the video opens in a separate mpv window instead of the VaultTube window**, VaultTube has fallen back
because the embedded player couldn't start. Open **Settings > Tools** and press *Check again*: the
"Embedded player" line says why (libmpv missing, OpenGL drawing failed, ...). The full details, including
what mpv itself complained about, are in `~/.config/VaultTube/player.log` (Windows: `%APPDATA%\VaultTube\player.log`).

Not in the embedded player yet: fullscreen (use Pop out) and Smooth/Motion frame smoothing.

### Audio language (v0.7.0)

Many videos now carry several audio tracks (auto-dubbed languages). Earlier versions picked the track with
the highest bitrate, which could be a dub in another language. Now VaultTube plays the track the uploader
published ("original") unless you choose otherwise:

- **Settings > Audio language** sets your default (Original, or a language such as English or Spanish).
- On a video that offers several languages, an **Audio language** list appears on its page. "Default"
  follows the setting; the other entries override it for that video.
- Downloads follow the default language too.

### Playlists and Watch later (v0.6.0)

On a video page, press **Watch later**, or pick a playlist and press **Add to playlist**. The **Playlists**
tab shows each list: click a video to open it, use Up/Down to reorder and Remove to take it out. Create,
rename and delete your own lists there (Watch later is built in and can't be renamed or deleted). Up to
50 playlists with 500 videos each. Stored in `playlists.json` next to `settings.json`; nothing goes to Google.

### History and resume (v0.5.0)

Every video you play is remembered in the **History** tab (newest first, click one to open it, "Clear
history" wipes it). VaultTube reads mpv's playback position, so playing a video again resumes where you
stopped. Positions under 15 seconds, or within 30 seconds of the end, count as "start over". The data is
in `history.json` next to `settings.json` and never leaves your computer.

### Settings tab (v0.4.0)

Codec, smoothness, highest quality, default download preset, thumbnail embedding, notifications, how often
subscriptions are checked, and the downloads folder and yt-dlp/mpv paths. Everything saves right away,
except the three paths, which have a **Save paths** button because they are checked first.

### Downloads (v0.3.0)

Open a video and press **Download**. Pick a preset first: Best, up to 1080p, up to 720p, Compatible MP4,
or Audio only. Jobs run one at a time in the **Downloads** tab, with progress, cancel, and an open-folder
button. Files go to `~/Videos/VaultTube` by default (`DownloadFolder` in settings).

### Subscriptions, feed and notifications (v0.3.0)

No Google sign-in is needed yet. Paste a channel URL or `@handle` in the **Subscriptions** tab, or press
the Subscribe button on a video page. The **Feed** tab shows recent uploads from your channels, polled
every `FeedPollMinutes`. The first poll of a new channel only records what already exists, so you do not
get a flood of notifications. New uploads after that raise a desktop notification (Linux only for now,
through `notify-send`).

To bring in your existing subscriptions, export them from Google Takeout (YouTube, "subscriptions") and
use **Import CSV** with `subscriptions.csv`. Subscriptions are stored in `subscriptions.json` next to
`settings.json`.

If YouTube's public feed can't be read for a channel (for example it answers 404), VaultTube falls back
to listing the channel with yt-dlp. Videos found that way have no upload date, so they appear in the
order YouTube lists them. If a channel still fails, the Feed tab now says why.

### Playback fixes in v0.3.0

Some streams returned `HTTP error 403 Forbidden` in mpv. Each YouTube client expects its own headers, so
VaultTube now sends the headers of the chosen stream, picks audio from the same client, and if mpv still
cannot load the stream it retries through mpv's own yt-dlp hook automatically.

If you see a `TaskCanceledException` from Tmds.DBus when closing the app, it is a harmless shutdown
race in the Linux integration; v0.3.0 swallows it during exit. Please report it if it still appears.

## Settings

Stored in `~/.config/VaultTube/settings.json` (Linux) or `%APPDATA%\VaultTube\settings.json` (Windows).

| Setting | Values | Notes |
| --- | --- | --- |
| `Codec` | `Auto`, `Av1`, `Vp9`, `H264` | `Auto` prefers VP9, then AV1, then H.264 |
| `Smoothness` | `Off`, `Smooth`, `Motion` | Default `Off` |
| `MaxHeight` | number or null | Caps video height, e.g. 1080 |
| `PlayerMode` | `Embedded`, `ExternalWindow` | Where Play shows the video |
| `PopOutStyle` | `VaultTube`, `Plain` | Look of the mpv window |
| `EmbeddedHwdec` / `EmbeddedFlipY` / `EmbeddedVolume` | text / true,false / 0-130 | Embedded player tuning (see above) |
| `AudioLanguage` | language code such as `en`, or null | Null plays the original track |
| `YtDlpPath` / `MpvPath` | path or null | Overrides tool lookup |
| `DownloadPreset` | `Best`, `Up1080`, `Up720`, `CompatibleMp4`, `AudioOnly` | Default preset for downloads |
| `DownloadFolder` | path or null | Default `~/Videos/VaultTube` |
| `EmbedThumbnail` | true/false | Embed the thumbnail in downloaded files |
| `NotificationsEnabled` | true/false | Desktop notifications for new uploads |
| `FeedPollMinutes` | number | How often subscriptions are checked |
| `Theme` | theme id, e.g. `vaulttube-dark`, `nord`, `paper` | Colour theme (Settings > Appearance) |

## Layout

```
src/VaultTube.Core      models and services (yt-dlp, format picking, cache, mpv launcher, settings)
src/VaultTube.Desktop   Avalonia app (MVVM)
tests/VaultTube.Tests   xUnit tests
```

## Roadmap

The full checklist lives in the Claude project doc `youtube-app-checklist.md`.
Next up: play inside the window with libmpv (OpenGL render API, so it works on Wayland), a Settings
page, Google sign-in, and Windows notifications.
