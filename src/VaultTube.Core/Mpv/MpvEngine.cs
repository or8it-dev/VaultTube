using System.Globalization;
using System.Runtime.InteropServices;
using VaultTube.Core.Services;

namespace VaultTube.Core.Mpv;

public sealed class MpvException : Exception
{
    public MpvException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>What the embedded player is doing right now.</summary>
public readonly record struct MpvState(
    double PositionSeconds,
    double? DurationSeconds,
    bool Paused,
    double Volume,
    bool Buffering,
    bool Loaded);

/// <summary>One video to play: the page or stream URL, mpv options to apply first, and where to start.</summary>
public sealed record MpvLoad(
    string Url,
    IReadOnlyList<KeyValuePair<string, string>> Options,
    double? StartSeconds = null);

/// <summary>Looks up an OpenGL function by name (supplied by the host window's GL context).</summary>
public delegate IntPtr GlProcAddress(string name);

/// <summary>
/// A libmpv player that draws into a host-supplied OpenGL framebuffer. One instance lives for the whole app;
/// each video is a <see cref="LoadAsync"/> call. Thread rules: commands may come from any thread; the
/// render-context methods must be called on the thread that owns the GL context.
/// </summary>
public sealed class MpvEngine : IDisposable
{
    private const ulong ObservePosition = 1, ObserveDuration = 2, ObservePause = 3, ObserveVolume = 4, ObserveBuffering = 5;

    private readonly object _gate = new();
    private readonly Thread _eventThread;
    private IntPtr _handle;
    private volatile bool _disposed;

    private TaskCompletionSource<PlaybackResult>? _run;
    private volatile bool _stopRequested;

    private double _position;
    private double? _duration;
    private bool _paused;
    private double _volume = 100;
    private bool _buffering;
    private bool _loaded;
    private DateTime _lastRaised = DateTime.MinValue;
    private double _lastRaisedPosition = double.NaN;

    private IntPtr _renderContext;
    private LibMpv.GetProcAddressFn? _getProcDelegate;
    private LibMpv.UpdateFn? _updateDelegate;

    /// <summary>Raised on mpv's event thread when position, pause, volume or loading state changes (throttled).</summary>
    public event Action<MpvState>? StateChanged;

    /// <summary>Raised on mpv's event thread with each warning or error mpv prints (for the player log).</summary>
    public event Action<string>? LogMessage;

    private readonly Queue<string> _recentLog = new();

    /// <summary>The last few things mpv complained about, oldest first.</summary>
    public IReadOnlyList<string> RecentLog
    {
        get
        {
            lock (_recentLog)
                return _recentLog.ToList();
        }
    }

    /// <summary>Raised on an mpv thread when a new video frame should be drawn.</summary>
    public event Action? RenderUpdateRequested;

    public bool HasRenderContext => _renderContext != IntPtr.Zero;

    /// <summary>True when libmpv can be loaded on this computer.</summary>
    public static bool IsLibraryAvailable() => LibMpv.IsAvailable();

    public MpvState State
    {
        get
        {
            lock (_gate)
                return new MpvState(_position, _duration, _paused, _volume, _buffering, _loaded);
        }
    }

    /// <summary>
    /// Creates the player. Throws <see cref="MpvException"/> with a plain-language reason when libmpv is
    /// missing or can't start, so the caller can fall back to the mpv window.
    /// </summary>
    public MpvEngine(string? hwdec = "auto-copy", int volume = 100) : this(hwdec, volume, headless: false)
    {
    }

    /// <summary>Tests use headless mode: no video or audio output, so no window or GL context is needed.</summary>
    internal MpvEngine(string? hwdec, int volume, bool headless)
    {
        if (!LibMpv.IsAvailable())
            throw new MpvException(OperatingSystem.IsWindows()
                ? "libmpv-2.dll wasn't found next to VaultTube."
                : "libmpv wasn't found. Install it (Fedora: sudo dnf install mpv-libs).");

        LibMpv.ForceCNumericLocale();

        _handle = LibMpv.mpv_create();
        if (_handle == IntPtr.Zero)
            throw new MpvException("libmpv couldn't create a player.");

        try
        {
            Option("vo", headless ? "null" : "libmpv");
            if (headless) Option("ao", "null");
            Option("idle", "yes");
            Option("keep-open", "no");
            Option("input-default-bindings", "no");
            Option("input-vo-keyboard", "no");
            Option("osc", "no");
            Option("terminal", "no");
            Option("audio-client-name", "VaultTube");
            Option("ytdl", "yes"); // the page-URL fallback needs mpv's yt-dlp hook, which is only loaded at startup
            Option("cache", "yes");
            Option("demuxer-max-bytes", "400MiB");
            Option("demuxer-readahead-secs", "60");

            Option("hwdec-codecs", "all");
            if (IsDecoderName(hwdec))
                Option("hwdec", hwdec!);

            var result = LibMpv.mpv_initialize(_handle);
            if (result < 0)
                throw new MpvException("libmpv couldn't start: " + LibMpv.ErrorText(result));

            _volume = Math.Clamp(volume, 0, 130);
            LibMpv.mpv_set_property_string(_handle, "volume", _volume.ToString("0", CultureInfo.InvariantCulture));

            LibMpv.mpv_request_log_messages(_handle, "v"); // warnings are kept; "v" lines are only used for hardware-decoding hints
            LibMpv.mpv_observe_property(_handle, ObservePosition, "time-pos", LibMpv.FormatDouble);
            LibMpv.mpv_observe_property(_handle, ObserveDuration, "duration", LibMpv.FormatDouble);
            LibMpv.mpv_observe_property(_handle, ObservePause, "pause", LibMpv.FormatFlag);
            LibMpv.mpv_observe_property(_handle, ObserveVolume, "volume", LibMpv.FormatDouble);
            LibMpv.mpv_observe_property(_handle, ObserveBuffering, "paused-for-cache", LibMpv.FormatFlag);
        }
        catch
        {
            LibMpv.mpv_terminate_destroy(_handle);
            _handle = IntPtr.Zero;
            throw;
        }

        _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "VaultTube mpv events" };
        _eventThread.Start();
    }

    // ---------------------------------------------------------------- playing

    /// <summary>
    /// Plays a video and completes when it ends, is stopped or fails to load. Any video already playing is
    /// stopped first. A failed load (such as HTTP 403) reports <see cref="PlaybackOutcome.LoadFailed"/>.
    /// </summary>
    public async Task<PlaybackResult> LoadAsync(MpvLoad load, CancellationToken ct = default)
    {
        await StopAndWaitAsync();
        ThrowIfDisposed();

        var run = new TaskCompletionSource<PlaybackResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _run = run;
            _stopRequested = false;
            _position = 0;
            _duration = null;
            _loaded = false;
            _lastRaisedPosition = double.NaN;
        }

        Interlocked.Exchange(ref _hwLines, 0);
        ResetPerVideoOptions();
        foreach (var option in load.Options)
            ApplyOption(option.Key, option.Value);

        LibMpv.mpv_set_property_string(_handle, "start",
            load.StartSeconds is > 0 and < 10_000_000
                ? load.StartSeconds.Value.ToString("0.###", CultureInfo.InvariantCulture)
                : "none");
        LibMpv.mpv_set_property_string(_handle, "pause", "no");

        var error = LibMpv.Command(_handle, "loadfile", load.Url, "replace");
        if (error < 0)
        {
            Complete(new PlaybackResult(PlaybackOutcome.LoadFailed, error));
        }

        using var registration = ct.Register(Stop);
        return await run.Task;
    }

    public void Stop()
    {
        if (_disposed || _handle == IntPtr.Zero) return;
        _stopRequested = true;
        LibMpv.Command(_handle, "stop");
    }

    public void SetPaused(bool paused) => SetProperty("pause", paused ? "yes" : "no");

    public void TogglePause() => SetPaused(!State.Paused);

    public void SetVolume(double volume) =>
        SetProperty("volume", Math.Clamp(volume, 0, 130).ToString("0", CultureInfo.InvariantCulture));

    public void SetSpeed(double speed) =>
        SetProperty("speed", Math.Clamp(speed, 0.25, 4).ToString("0.##", CultureInfo.InvariantCulture));

    public void SeekTo(double seconds)
    {
        if (_disposed || _handle == IntPtr.Zero) return;
        LibMpv.Command(_handle, "seek", Math.Max(0, seconds).ToString("0.###", CultureInfo.InvariantCulture), "absolute");
    }

    public void SeekBy(double seconds)
    {
        if (_disposed || _handle == IntPtr.Zero) return;
        LibMpv.Command(_handle, "seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), "relative");
    }

    private async Task StopAndWaitAsync()
    {
        Task<PlaybackResult>? previous;
        lock (_gate) previous = _run?.Task;
        if (previous is null) return;

        Stop();
        await Task.WhenAny(previous, Task.Delay(TimeSpan.FromSeconds(3)));

        // If mpv never confirmed, release the old waiter so it isn't left hanging.
        Complete(new PlaybackResult(PlaybackOutcome.Stopped, 0));
    }

    private void ResetPerVideoOptions()
    {
        // Lists keep what earlier videos added, so they are emptied first.
        foreach (var list in new[] { "http-header-fields", "audio-files", "script-opts" })
            LibMpv.Command(_handle, "change-list", list, "clr", "");

        LibMpv.mpv_set_property_string(_handle, "user-agent", "libmpv");
        LibMpv.mpv_set_property_string(_handle, "ytdl", "no");
        LibMpv.mpv_set_property_string(_handle, "ytdl-format", "bestvideo*+bestaudio/best");
    }

    /// <summary>Applies one option. Names ending in "-append" add an item to a list option.</summary>
    private void ApplyOption(string name, string value)
    {
        if (!IsSafeValue(name)) return;

        if (name.EndsWith("-append", StringComparison.Ordinal))
        {
            LibMpv.Command(_handle, "change-list", name[..^"-append".Length], "append", value);
            return;
        }

        LibMpv.mpv_set_property_string(_handle, name, value);
    }

    /// <summary>Changes the hardware decoder for the next video (for example "auto-copy", "nvdec-copy", "vaapi-copy", "no").</summary>
    public void SetHardwareDecoder(string? value)
    {
        if (!IsDecoderName(value)) return;
        SetProperty("hwdec", value!);
    }

    /// <summary>Reads any mpv property as text (null when it isn't available). Used by the stats overlay.</summary>
    public string? GetProperty(string name)
    {
        if (_disposed || _handle == IntPtr.Zero) return null;
        var pointer = LibMpv.mpv_get_property_string(_handle, name);
        if (pointer == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(pointer); }
        finally { LibMpv.mpv_free(pointer); }
    }

    private void SetProperty(string name, string value)
    {
        if (_disposed || _handle == IntPtr.Zero) return;
        LibMpv.mpv_set_property_string(_handle, name, value);
    }

    private void Option(string name, string value)
    {
        var result = LibMpv.mpv_set_option_string(_handle, name, value);
        if (result < 0 && name == "vo")
            throw new MpvException("libmpv has no render API support: " + LibMpv.ErrorText(result));
        // Other options may simply not exist in an older libmpv; the defaults are fine then.
    }

    /// <summary>mpv decoder names are lower-case words joined by dashes or commas ("auto-copy", "nvdec-copy", "vaapi,no").</summary>
    private static bool IsDecoderName(string? text) =>
        text is { Length: > 0 and < 100 } && text.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or ',' or '_');

    private static bool IsSafeValue(string text) =>
        text.Length is > 0 and < 200 && text.All(c => !char.IsControl(c));

    private void Complete(PlaybackResult result)
    {
        TaskCompletionSource<PlaybackResult>? run;
        lock (_gate)
        {
            run = _run;
            _run = null;
            _loaded = false;
        }

        run?.TrySetResult(result);
        RaiseState(force: true);
    }

    // ---------------------------------------------------------------- events

    private void EventLoop()
    {
        while (!_disposed)
        {
            IntPtr pointer;
            try
            {
                pointer = LibMpv.mpv_wait_event(_handle, 0.25);
            }
            catch (Exception)
            {
                return;
            }

            if (pointer == IntPtr.Zero) continue;
            var ev = Marshal.PtrToStructure<LibMpv.Event>(pointer);

            switch (ev.EventId)
            {
                case LibMpv.EventNone:
                    break;

                case LibMpv.EventShutdown:
                    return;

                case LibMpv.EventLogMessage:
                    HandleLog(ev);
                    break;

                case LibMpv.EventFileLoaded:
                    lock (_gate) _loaded = true;
                    RaiseState(force: true);
                    break;

                case LibMpv.EventEndFile:
                    HandleEndFile(ev);
                    break;

                case LibMpv.EventPropertyChange:
                    HandleProperty(ev);
                    break;
            }
        }
    }

    private void HandleLog(LibMpv.Event ev)
    {
        if (ev.Data == IntPtr.Zero) return;

        var message = Marshal.PtrToStructure<LibMpv.LogMessageData>(ev.Data);
        var level = Marshal.PtrToStringUTF8(message.Level) ?? "";
        var prefix = Marshal.PtrToStringUTF8(message.Prefix) ?? "";
        var text = (Marshal.PtrToStringUTF8(message.Text) ?? "").TrimEnd('\r', '\n');
        if (text.Length == 0) return;

        var line = $"[{level}] {prefix}: {text}";

        if (level is "fatal" or "error" or "warn")
        {
            lock (_recentLog)
            {
                _recentLog.Enqueue(line);
                while (_recentLog.Count > 40) _recentLog.Dequeue();
            }
        }
        else if (!IsHardwareDecodingLine(level, prefix, text) || Interlocked.Increment(ref _hwLines) > 80)
        {
            return; // verbose chatter we don't want
        }

        try
        {
            LogMessage?.Invoke(line);
        }
        catch (Exception)
        {
            // A listener's mistake must not kill the event thread.
        }
    }

    private int _hwLines;

    private static readonly System.Text.RegularExpressions.Regex HardwareLine = new(
        "hwdec|hardware|vaapi|nvdec|cuda|cuvid|vdpau|libva|software decod|Using .*decod|decoder",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Keeps only the info/verbose lines that say how video decoding was set up (why hardware decoding did or didn't start).</summary>
    private static bool IsHardwareDecodingLine(string level, string prefix, string text) =>
        level is "info" or "v" && prefix is "vd" or "ffmpeg" or "cplayer" or "vo" or "libmpv_render" or "hwdec" or "global"
        && HardwareLine.IsMatch(text);

    private void HandleEndFile(LibMpv.Event ev)
    {
        if (ev.Data == IntPtr.Zero) return;
        var end = Marshal.PtrToStructure<LibMpv.EndFileData>(ev.Data);

        // A redirect means mpv's yt-dlp hook swapped a page URL for the real streams; playback continues.
        if (end.Reason == LibMpv.EndRedirect) return;

        var result = end.Reason switch
        {
            LibMpv.EndEof => new PlaybackResult(PlaybackOutcome.Finished, 0),
            LibMpv.EndStop or LibMpv.EndQuit => new PlaybackResult(PlaybackOutcome.Stopped, 0),
            LibMpv.EndError => new PlaybackResult(PlaybackOutcome.LoadFailed, end.Error),
            _ => new PlaybackResult(PlaybackOutcome.Failed, end.Error)
        };

        if (_stopRequested && result.Outcome != PlaybackOutcome.Finished)
            result = new PlaybackResult(PlaybackOutcome.Stopped, 0);

        Complete(result);
    }

    private void HandleProperty(LibMpv.Event ev)
    {
        if (ev.Data == IntPtr.Zero) return;
        var property = Marshal.PtrToStructure<LibMpv.EventProperty>(ev.Data);

        double? number = null;
        bool? flag = null;
        if (property.Data != IntPtr.Zero)
        {
            if (property.Format == LibMpv.FormatDouble)
            {
                var bits = Marshal.ReadInt64(property.Data);
                number = BitConverter.Int64BitsToDouble(bits);
            }
            else if (property.Format == LibMpv.FormatFlag)
            {
                flag = Marshal.ReadInt32(property.Data) != 0;
            }
        }

        lock (_gate)
        {
            switch (ev.ReplyUserdata)
            {
                case ObservePosition:
                    if (number is { } p && !double.IsNaN(p)) _position = p;
                    break;
                case ObserveDuration:
                    _duration = number is > 0 ? number : null;
                    break;
                case ObservePause:
                    if (flag is { } paused) _paused = paused;
                    break;
                case ObserveVolume:
                    if (number is { } v && !double.IsNaN(v)) _volume = v;
                    break;
                case ObserveBuffering:
                    if (flag is { } buffering) _buffering = buffering;
                    break;
            }
        }

        RaiseState(force: ev.ReplyUserdata != ObservePosition);
    }

    private void RaiseState(bool force)
    {
        MpvState state;
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            var moved = double.IsNaN(_lastRaisedPosition) || Math.Abs(_position - _lastRaisedPosition) >= 0.25;
            if (!force && (!moved || now - _lastRaised < TimeSpan.FromMilliseconds(200))) return;

            _lastRaised = now;
            _lastRaisedPosition = _position;
            state = new MpvState(_position, _duration, _paused, _volume, _buffering, _loaded);
        }

        try
        {
            StateChanged?.Invoke(state);
        }
        catch (Exception)
        {
            // A listener's mistake must not kill the event thread.
        }
    }

    // ---------------------------------------------------------------- drawing (call on the GL thread)

    /// <summary>Makes mpv draw into OpenGL. Call with the GL context current.</summary>
    public void CreateRenderContext(GlProcAddress getProcAddress)
    {
        ThrowIfDisposed();
        if (_renderContext != IntPtr.Zero) return;

        _getProcDelegate = (_, name) => getProcAddress(name);
        var init = new LibMpv.OpenGlInitParams
        {
            GetProcAddress = Marshal.GetFunctionPointerForDelegate(_getProcDelegate),
            GetProcAddressCtx = IntPtr.Zero
        };

        var api = Marshal.StringToCoTaskMemUTF8("opengl");
        var initPointer = Marshal.AllocHGlobal(Marshal.SizeOf<LibMpv.OpenGlInitParams>());
        var parameters = Marshal.AllocHGlobal(Marshal.SizeOf<LibMpv.RenderParam>() * 3);
        try
        {
            Marshal.StructureToPtr(init, initPointer, false);
            WriteParams(parameters,
                (LibMpv.RenderApiType, api),
                (LibMpv.RenderOpenGlInitParams, initPointer));

            var result = LibMpv.mpv_render_context_create(out var context, _handle, parameters);
            if (result < 0)
                throw new MpvException("libmpv couldn't set up OpenGL drawing: " + LibMpv.ErrorText(result));

            _renderContext = context;
        }
        finally
        {
            Marshal.FreeCoTaskMem(api);
            Marshal.FreeHGlobal(initPointer);
            Marshal.FreeHGlobal(parameters);
        }

        _updateDelegate = _ => RenderUpdateRequested?.Invoke();
        LibMpv.mpv_render_context_set_update_callback(_renderContext, _updateDelegate, IntPtr.Zero);
    }

    /// <summary>Draws the current frame into the given framebuffer. Call with the GL context current.</summary>
    public void Render(int framebuffer, int width, int height, bool flipY)
    {
        if (_renderContext == IntPtr.Zero || width <= 0 || height <= 0) return;

        LibMpv.mpv_render_context_update(_renderContext);

        var fbo = Marshal.AllocHGlobal(Marshal.SizeOf<LibMpv.OpenGlFbo>());
        var flip = Marshal.AllocHGlobal(sizeof(int));
        var parameters = Marshal.AllocHGlobal(Marshal.SizeOf<LibMpv.RenderParam>() * 3);
        try
        {
            Marshal.StructureToPtr(new LibMpv.OpenGlFbo { Fbo = framebuffer, W = width, H = height, InternalFormat = 0 }, fbo, false);
            Marshal.WriteInt32(flip, flipY ? 1 : 0);
            WriteParams(parameters, (LibMpv.RenderOpenGlFbo, fbo), (LibMpv.RenderFlipY, flip));
            LibMpv.mpv_render_context_render(_renderContext, parameters);
        }
        finally
        {
            Marshal.FreeHGlobal(fbo);
            Marshal.FreeHGlobal(flip);
            Marshal.FreeHGlobal(parameters);
        }
    }

    /// <summary>Releases the drawing resources. Call with the GL context current.</summary>
    public void FreeRenderContext()
    {
        if (_renderContext == IntPtr.Zero) return;

        var context = _renderContext;
        _renderContext = IntPtr.Zero;
        LibMpv.mpv_render_context_set_update_callback(context, null, IntPtr.Zero);
        LibMpv.mpv_render_context_free(context);
    }

    private static void WriteParams(IntPtr memory, params (int Type, IntPtr Data)[] items)
    {
        var size = Marshal.SizeOf<LibMpv.RenderParam>();
        for (var i = 0; i < items.Length; i++)
            Marshal.StructureToPtr(new LibMpv.RenderParam { Type = items[i].Type, Data = items[i].Data }, memory + i * size, false);

        // The list ends with an "invalid" (type 0) entry.
        Marshal.StructureToPtr(new LibMpv.RenderParam { Type = 0, Data = IntPtr.Zero }, memory + items.Length * size, false);
    }

    // ---------------------------------------------------------------- cleanup

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(MpvEngine));
    }

    /// <summary>
    /// Stops playback and the event thread. The player itself is destroyed only when no OpenGL drawing
    /// context is still attached (that must be freed on the GL thread); otherwise the process exit cleans up.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;

        Stop();
        _disposed = true;

        if (_handle == IntPtr.Zero) return;
        try
        {
            LibMpv.mpv_wakeup(_handle);
            _eventThread.Join(TimeSpan.FromSeconds(1));
        }
        catch (Exception)
        {
            // Shutting down anyway.
        }

        Complete(new PlaybackResult(PlaybackOutcome.Stopped, 0));

        if (_renderContext == IntPtr.Zero && !_eventThread.IsAlive)
        {
            LibMpv.mpv_terminate_destroy(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
