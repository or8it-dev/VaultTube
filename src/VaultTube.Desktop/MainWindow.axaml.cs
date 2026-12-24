using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using VaultTube.Desktop.ViewModels;

namespace VaultTube.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // A slider handles its own pointer events, so these are listened for even when it has handled them.
        // There are two seek bars: the one in the floating pill and the one in the fullscreen view.
        foreach (var name in new[] { "SeekSlider", "FullSeekSlider" })
        {
            if (this.FindControl<Slider>(name) is not { } seek) continue;
            seek.AddHandler(PointerPressedEvent, OnSeekPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            seek.AddHandler(PointerReleasedEvent, OnSeekReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
            seek.AddHandler(PointerCaptureLostEvent, OnSeekCaptureLost, RoutingStrategies.Tunnel, handledEventsToo: true);
        }
    }

    private Avalonia.Threading.DispatcherTimer? _idleTimer;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // Any mouse or keyboard activity brings the pill, rail and side panel back; stillness hides them.
        AddHandler(PointerMovedEvent, (_, _) => Poke(), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => Poke(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, (_, _) => Poke(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => Poke(), RoutingStrategies.Tunnel, handledEventsToo: true);

        if (this.FindControl<Grid>("MainArea") is { } mainArea)
        {
            mainArea.SizeChanged += (_, args) => (DataContext as MainViewModel)?.SetAvailableWidth(args.NewSize.Width);
            (DataContext as MainViewModel)?.SetAvailableWidth(mainArea.Bounds.Width);
        }

        _idleTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _idleTimer.Tick += (_, _) => (DataContext as MainViewModel)?.TickIdle();
        _idleTimer.Start();
    }

    /// <summary>The avatar or channel name on a card or row was clicked: open that channel's page.</summary>
    private void OnChannelClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ResultItemViewModel item } && DataContext is MainViewModel vm)
            vm.OpenChannel(item.Result.ChannelId, item.Channel);
        e.Handled = true;
    }

    private void Poke() => (DataContext as MainViewModel)?.Poke();

    private void OnSeekPressed(object? sender, PointerPressedEventArgs e) =>
        (DataContext as MainViewModel)?.Player.BeginSeek();

    private void OnSeekReleased(object? sender, PointerReleasedEventArgs e) =>
        (DataContext as MainViewModel)?.Player.EndSeek();

    private void OnSeekCaptureLost(object? sender, PointerCaptureLostEventArgs e) =>
        (DataContext as MainViewModel)?.Player.EndSeek();

    /// <summary>Clicking the video pauses or resumes it (and gives the video the keyboard shortcuts).</summary>
    private void OnVideoPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainViewModel { Player.IsActive: true } viewModel) return;

        (sender as Control)?.Focus();
        viewModel.Player.TogglePauseCommand.Execute(null);

        // A double-click is a fullscreen toggle: undo the pause the first click of it caused.
        if (e.ClickCount == 2)
        {
            viewModel.Player.TogglePauseCommand.Execute(null);
            viewModel.ToggleFullscreen();
        }
        e.Handled = true;
    }

    /// <summary>
    /// Space pauses, Left/Right seek 5 seconds, Up/Down change the volume. They apply only while a video is
    /// playing and the keyboard isn't busy with a text box, list, tab or drop-down.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || DataContext is not MainViewModel viewModel) return;

        if (e.Key == Key.Escape && viewModel.IsFullscreen)
        {
            viewModel.ExitFullscreen();
            e.Handled = true;
            return;
        }

        if (!viewModel.Player.IsActive) return;
        if (e.Source is TextBox or ComboBox or ListBoxItem or TabItem or Slider or Button) return;

        switch (e.Key)
        {
            case Key.Space: viewModel.Player.TogglePauseCommand.Execute(null); break;
            case Key.Left: viewModel.Player.Nudge(-5); break;
            case Key.Right: viewModel.Player.Nudge(5); break;
            case Key.Up: viewModel.Player.NudgeVolume(5); break;
            case Key.Down: viewModel.Player.NudgeVolume(-5); break;
            case Key.F: viewModel.ToggleFullscreen(); break;
            case Key.I: viewModel.Player.ToggleStatsCommand.Execute(null); break;
            default: return;
        }

        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        _idleTimer?.Stop();
        Program.MarkExiting();
        (DataContext as MainViewModel)?.Shutdown();
        base.OnClosed(e);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainViewModel viewModel)
        {
            viewModel.SearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnAddChannelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainViewModel viewModel)
        {
            viewModel.Subscriptions.AddCommand.Execute(null);
            e.Handled = true;
        }
    }

    private async void OnImportClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel) return;

        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import subscriptions (subscriptions.csv from Google Takeout)",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("CSV files") { Patterns = ["*.csv"] },
                    FilePickerFileTypes.All
                ]
            });

            if (files.Count == 0) return;

            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream);

            // A subscriptions export is small; the cap just stops a wrong file from eating memory.
            var buffer = new char[2_000_000];
            var count = await reader.ReadBlockAsync(buffer, 0, buffer.Length);

            viewModel.Subscriptions.ImportCsv(new string(buffer, 0, count));
        }
        catch (Exception ex)
        {
            viewModel.Status = "Couldn't import that file: " + ex.Message;
        }
    }
}
