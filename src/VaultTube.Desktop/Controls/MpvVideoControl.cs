using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using VaultTube.Core.Mpv;
using VaultTube.Desktop.ViewModels;

namespace VaultTube.Desktop.Controls;

/// <summary>
/// Shows the embedded player's video. Avalonia gives this control an OpenGL framebuffer; libmpv draws each
/// frame into it. The drawing context is created on the first frame (the GL context is current inside the
/// render call) and lives as long as the window, so it is not freed separately.
/// </summary>
public sealed class MpvVideoControl : OpenGlControlBase
{
    public static readonly StyledProperty<PlayerViewModel?> HostProperty =
        AvaloniaProperty.Register<MpvVideoControl, PlayerViewModel?>(nameof(Host));

    private MpvEngine? _engine;
    private int _frameQueued;

    public PlayerViewModel? Host
    {
        get => GetValue(HostProperty);
        set => SetValue(HostProperty, value);
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        var host = Host;
        var engine = host?.Engine;
        if (host is null || engine is null || host.RenderFailed) return;

        if (!ReferenceEquals(_engine, engine))
        {
            if (_engine is not null) _engine.RenderUpdateRequested -= OnFrameReady;
            _engine = engine;
            engine.RenderUpdateRequested += OnFrameReady;
        }

        if (!engine.HasRenderContext)
        {
            try
            {
                engine.CreateRenderContext(name => gl.GetProcAddress(name));
                host.ReportRenderStarted();
            }
            catch (Exception ex)
            {
                host.ReportRenderFailure(ex.Message);
                return;
            }
        }

        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var width = (int)Math.Ceiling(Bounds.Width * scale);
        var height = (int)Math.Ceiling(Bounds.Height * scale);

        engine.Render(fb, width, height, host.FlipY);
    }

    /// <summary>mpv has a new frame (on one of its threads): ask for a redraw on the UI thread, once at a time.</summary>
    private void OnFrameReady()
    {
        if (Interlocked.Exchange(ref _frameQueued, 1) != 0) return;

        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _frameQueued, 0);
            RequestNextFrameRendering();
        }, DispatcherPriority.Render);
    }
}
