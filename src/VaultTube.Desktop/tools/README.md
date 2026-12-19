# Bundled tools

VaultTube looks for `yt-dlp` and `mpv` in this order:

1. The path set in `settings.json` (`YtDlpPath` / `MpvPath`)
2. A `tools/` folder next to the built app (this folder is copied to the output)
3. Your system `PATH`

You can drop `yt-dlp` (or `yt-dlp.exe`) and `mpv` here for a portable setup.
Binaries in this folder are ignored by git.
