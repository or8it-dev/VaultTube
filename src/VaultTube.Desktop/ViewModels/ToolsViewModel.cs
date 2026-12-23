using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>
/// The Tools section of Settings: what is installed, and one-click installs. yt-dlp, Deno and ffmpeg are
/// downloaded into VaultTube's own tools folder; mpv comes from the system's package manager.
/// </summary>
public partial class ToolsViewModel : ObservableObject
{
    private readonly ShellContext _ctx;
    private readonly Func<string> _embeddedStatus;
    private readonly SystemInstallPlan? _mpvPlan = SystemPackages.PlanForMpv();

    public ObservableCollection<string> Lines { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle))] private bool _isBusy;
    [ObservableProperty] private string _message = "";

    public bool IsIdle => !IsBusy;

    public bool CanInstallMpv => _mpvPlan is not null;

    public string MpvNote => _mpvPlan is null
        ? OperatingSystem.IsWindows()
            ? "On Windows, put libmpv-2.dll (and mpv.exe for Pop out) next to VaultTube or in its tools folder."
            : "Install mpv and libmpv with your package manager (Fedora: sudo dnf install mpv mpv-libs)."
        : $"Install mpv asks for your password and runs: {_mpvPlan.Display}";

    public string ToolsFolder => ToolLocator.UserToolsDirectory;

    /// <summary>Raised after tools were installed, so the version in the status bar can be refreshed.</summary>
    public event Action? ToolsChanged;

    public string PlayerLogFile => PlayerLog.FilePath;

    public ToolsViewModel(ShellContext ctx, Func<string> embeddedStatus)
    {
        _ctx = ctx;
        _embeddedStatus = embeddedStatus;
        Refresh();
    }

    /// <summary>True when yt-dlp, which everything depends on, can't be found.</summary>
    public bool YtDlpMissing => ToolLocator.Find("yt-dlp", _ctx.Settings.YtDlpPath) is null;

    [RelayCommand]
    private void Refresh()
    {
        ToolLocator.AddToolsToProcessPath();

        Lines.Clear();
        foreach (var status in ToolReport.Build(_ctx.Settings))
            Lines.Add(status.ToString());

        Lines.Add("Embedded player: " + _embeddedStatus());
    }

    /// <summary>Downloads whichever of yt-dlp, Deno and ffmpeg can't be found anywhere on this computer.</summary>
    [RelayCommand]
    private Task InstallMissingAsync() => InstallAsync(force: false);

    /// <summary>Downloads the latest yt-dlp, Deno and ffmpeg, replacing the copies VaultTube installed earlier.</summary>
    [RelayCommand]
    private Task ReinstallAllAsync() => InstallAsync(force: true);

    private async Task InstallAsync(bool force)
    {
        if (IsBusy) return;
        IsBusy = true;

        var progress = new Progress<string>(text => Message = text);
        var installer = new ToolInstaller(ToolInstaller.CreateHttpClient());
        var installed = new List<string>();

        try
        {
            foreach (var (tool, command) in new[]
                     {
                         (ManagedTool.YtDlp, "yt-dlp"),
                         (ManagedTool.Deno, "deno"),
                         (ManagedTool.Ffmpeg, "ffmpeg")
                     })
            {
                var plan = ToolCatalog.PlanFor(tool);
                if (plan is null)
                {
                    Message = $"There is no ready-made {command} download for this computer. Install it with your package manager.";
                    continue;
                }

                var found = ToolLocator.Describe(command, command == "yt-dlp" ? _ctx.Settings.YtDlpPath : null);
                var ours = found.Source == ToolSource.Downloaded;
                if (!force && found.Source != ToolSource.NotFound) continue;
                if (force && found.Source != ToolSource.NotFound && !ours) continue; // leave the system's copy alone

                Message = $"Getting {plan.DisplayName} ({plan.ApproximateSize})...";
                await installer.InstallAsync(plan, progress);
                installed.Add(plan.DisplayName);
                ToolLocator.AddToolsToProcessPath();
            }

            Message = installed.Count == 0
                ? "Nothing needed installing."
                : "Installed: " + string.Join(", ", installed) + ".";
        }
        catch (ToolInstallException ex)
        {
            Message = ex.Message;
        }
        catch (Exception ex)
        {
            Message = "Couldn't install the tools: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            Refresh();
            ToolsChanged?.Invoke();
        }
    }

    [RelayCommand]
    private async Task InstallMpvAsync()
    {
        if (IsBusy || _mpvPlan is null) return;
        IsBusy = true;
        Message = "Installing mpv. Enter your password in the window that appears...";

        try
        {
            var (success, output) = await SystemPackages.RunAsync(_mpvPlan);
            Message = success
                ? "mpv is installed. Restart VaultTube so the embedded player can use it."
                : "Installing mpv didn't work: " + output;
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }
}
