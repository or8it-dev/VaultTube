using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>One row in the downloads list.</summary>
public partial class DownloadItemViewModel : ObservableObject
{
    private readonly DownloadsViewModel _owner;

    public DownloadJob Job { get; }
    public string Title => Job.Title;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private double _percent;
    [ObservableProperty] private bool _canCancel;
    [ObservableProperty] private bool _isFinished;

    public IRelayCommand CancelCommand { get; }
    public IRelayCommand RemoveCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }

    public DownloadItemViewModel(DownloadJob job, DownloadsViewModel owner)
    {
        Job = job;
        _owner = owner;

        CancelCommand = new RelayCommand(() => _owner.Cancel(this));
        RemoveCommand = new RelayCommand(() => _owner.Remove(this));
        OpenFolderCommand = new RelayCommand(() => _owner.OpenFolder());

        Refresh();
    }

    /// <summary>Copies the job's current state into the bound properties. Call on the UI thread.</summary>
    public void Refresh()
    {
        switch (Job.State)
        {
            case DownloadState.Queued:
                Status = "Waiting in queue";
                Detail = "";
                Percent = 0;
                break;

            case DownloadState.Running:
                Status = Job.Part > 1 ? $"Downloading (part {Job.Part})" : "Downloading";
                Detail = DisplayFormat.Join(
                    Job.Percent.ToString("0.0", CultureInfo.InvariantCulture) + "%",
                    Job.Speed,
                    Job.Eta is null ? null : "ETA " + Job.Eta);
                Percent = Job.Percent;
                break;

            case DownloadState.Completed:
                Status = "Done";
                Detail = Job.FilePath is null ? "" : Path.GetFileName(Job.FilePath);
                Percent = 100;
                break;

            case DownloadState.Failed:
                Status = "Failed";
                Detail = Job.Error ?? "";
                break;

            case DownloadState.Cancelled:
                Status = "Cancelled";
                Detail = "";
                break;
        }

        CanCancel = !Job.IsFinished;
        IsFinished = Job.IsFinished;
    }
}
