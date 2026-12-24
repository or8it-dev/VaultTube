using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>Settings > Updates: looks for a newer release on GitHub and installs it the way this copy was installed.</summary>
public partial class UpdatesViewModel : ObservableObject
{
    private static readonly HttpClient Http = CreateHttp();

    private readonly ShellContext _ctx;
    private UpdateOffer? _offer;

    public InstallKind Kind { get; }

    public IReadOnlyList<UpdateChannelOption> ChannelOptions { get; }

    [ObservableProperty] private UpdateChannelOption _selectedChannel;

    partial void OnSelectedChannelChanged(UpdateChannelOption value)
    {
        _ctx.Settings.UpdateChannel = value.Id;
        _ctx.SaveSettings();
        _offer = null;
        UpdateAvailable = false;
        StatusText = Kind == InstallKind.Flatpak
            ? "Flatpak follows the branch you installed (stable or dev); see the README to switch."
            : "Channel changed. Press \"Check for updates\".";
    }
    public string CurrentVersionText { get; }
    public string InstallKindText { get; }

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private double _progress;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanInstall))] private bool _updateAvailable;
    [ObservableProperty] private bool _autoCheck;
    [ObservableProperty] private bool _autoInstall;
    [ObservableProperty] private string _repository = "";

    public bool CanInstall => UpdateAvailable && !IsBusy;

    public UpdatesViewModel(ShellContext ctx)
    {
        _ctx = ctx;
        _autoCheck = ctx.Settings.AutoCheckUpdates;
        _autoInstall = ctx.Settings.AutoInstallUpdates;
        _repository = ctx.Settings.UpdateRepository;

        Kind = InstallDetector.Detect(OperatingSystem.IsWindows(), AppContext.BaseDirectory, File.Exists, Environment.GetEnvironmentVariable);
        CurrentVersionText = "VaultTube " + AppInfo.Format(AppInfo.CurrentVersion);
        ChannelOptions =
        [
            new UpdateChannelOption("stable", "Production: tagged releases (recommended)"),
            new UpdateChannelOption("dev", "Development: a build of every commit (may be unstable)")
        ];
        _selectedChannel = ChannelOptions.First(o => o.Id == AppInfo.ChannelId(AppInfo.ParseChannel(ctx.Settings.UpdateChannel)));
        InstallKindText = Kind switch
        {
            InstallKind.Deb => "Installed from the .deb package",
            InstallKind.Rpm => "Installed from the .rpm package",
            InstallKind.AppImage => "Running as an AppImage",
            InstallKind.Flatpak => "Installed as a Flatpak (updates come through Flatpak)",
            InstallKind.WindowsInstaller => "Installed with the Windows installer",
            InstallKind.WindowsPortable => "Portable Windows build",
            _ => "Running from a build folder (updates are not installed automatically)"
        };

        CleanUpOldPortableCopy();
    }

    partial void OnAutoCheckChanged(bool value)
    {
        _ctx.Settings.AutoCheckUpdates = value;
        _ctx.SaveSettings();
    }

    partial void OnAutoInstallChanged(bool value)
    {
        _ctx.Settings.AutoInstallUpdates = value;
        _ctx.SaveSettings();
    }

    partial void OnRepositoryChanged(string value)
    {
        _ctx.Settings.UpdateRepository = value.Trim();
        _ctx.SaveSettings();
    }

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanInstall));

    /// <summary>Quiet check shortly after the app starts.</summary>
    public async Task AutoCheckAsync()
    {
        if (!_ctx.Settings.AutoCheckUpdates || Kind == InstallKind.Unknown) return;

        await Task.Delay(TimeSpan.FromSeconds(6));
        await CheckCoreAsync(quiet: true);

        if (_ctx.Settings.AutoInstallUpdates && UpdateAvailable)
            await InstallAsync();
    }

    [RelayCommand]
    private Task CheckAsync() => CheckCoreAsync(quiet: false);

    private async Task CheckCoreAsync(bool quiet)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (!quiet) StatusText = "Checking GitHub for a newer version...";
            var repo = string.IsNullOrWhiteSpace(_ctx.Settings.UpdateRepository) ? AppInfo.DefaultRepository : _ctx.Settings.UpdateRepository;
            var checker = new UpdateChecker(Http, repo);
            var channel = AppInfo.ParseChannel(_ctx.Settings.UpdateChannel);
            _offer = await checker.CheckAsync(AppInfo.CurrentVersion, Kind, channel);

            if (_offer is null)
            {
                UpdateAvailable = false;
                if (!quiet) StatusText = "You're up to date.";
                return;
            }

            var version = AppInfo.Format(_offer.Release.Version);
            if (Kind == InstallKind.Flatpak)
            {
                UpdateAvailable = false;
                StatusText = $"VaultTube {version} is available. {UpdateInstaller.FlatpakHint}";
            }
            else if (_offer.Asset is null)
            {
                UpdateAvailable = false;
                StatusText = $"VaultTube {version} is available, but this release has no file for how you installed it.";
            }
            else
            {
                UpdateAvailable = true;
                StatusText = $"VaultTube {version} is available.";
            }

            _ctx.SetStatus(StatusText + " (Settings > Updates)");
        }
        catch (Exception ex)
        {
            if (!quiet) StatusText = "Couldn't check for updates: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (_offer?.Asset is null || IsBusy) return;
        IsBusy = true;
        Progress = 0;
        try
        {
            var repo = string.IsNullOrWhiteSpace(_ctx.Settings.UpdateRepository) ? AppInfo.DefaultRepository : _ctx.Settings.UpdateRepository;
            var checker = new UpdateChecker(Http, repo);
            var progress = new System.Progress<double>(p => Progress = p);

            // Files that replace the running program are downloaded next to it, so the swap is a rename.
            var self = Kind switch
            {
                InstallKind.AppImage => Environment.GetEnvironmentVariable("APPIMAGE"),
                InstallKind.WindowsPortable => Environment.ProcessPath,
                _ => null
            };
            var directory = self is not null ? Path.GetDirectoryName(self)! : Path.Combine(Path.GetTempPath(), "vaulttube-update");

            StatusText = "Downloading...";
            var file = await checker.DownloadAsync(_offer, directory, progress);

            switch (Kind)
            {
                case InstallKind.AppImage:
                    File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                                               | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                                               | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                    File.Move(file, self!, overwrite: true);
                    RestartInto(self!);
                    break;

                case InstallKind.WindowsPortable:
                    var old = self + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(self!, old);          // a running .exe can be renamed on Windows
                    File.Move(file, self!);
                    RestartInto(self!);
                    break;

                default:
                    var command = UpdateInstaller.CommandFor(Kind, file, File.Exists("/usr/bin/dnf"));
                    if (command is null) { StatusText = "This install can't be updated automatically."; break; }
                    await RunInstallerAsync(command);
                    break;
            }
        }
        catch (Exception ex)
        {
            StatusText = "The update failed: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RunInstallerAsync(UpdateCommand command)
    {
        StatusText = command.Description + "...";
        var info = new ProcessStartInfo(command.Program) { UseShellExecute = false };
        foreach (var arg in command.Arguments) info.ArgumentList.Add(arg);

        using var process = Process.Start(info) ?? throw new InvalidOperationException("Couldn't start the installer.");

        if (OperatingSystem.IsWindows())
        {
            // The installer closes and restarts VaultTube itself; just step aside.
            Shutdown();
            return;
        }

        await process.WaitForExitAsync();
        StatusText = process.ExitCode == 0
            ? "Updated. Restart VaultTube to use the new version."
            : $"The package manager stopped with code {process.ExitCode}. Nothing was changed.";
    }

    private void RestartInto(string path)
    {
        StatusText = "Restarting...";
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = false });
        Shutdown();
    }

    private static void Shutdown()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }

    private static void CleanUpOldPortableCopy()
    {
        try
        {
            var self = Environment.ProcessPath;
            if (OperatingSystem.IsWindows() && self is not null && File.Exists(self + ".old"))
                File.Delete(self + ".old");
        }
        catch
        {
            // Still in use for a moment; the next start tries again.
        }
    }

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VaultTube-updater");
        return http;
    }
}

/// <summary>One choice in the update channel drop-down.</summary>
public sealed record UpdateChannelOption(string Id, string Label);
