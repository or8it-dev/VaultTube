using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>One row in the chapters list: a title, its start time and a command that jumps there.</summary>
public sealed class ChapterItem
{
    public ChapterItem(VideoChapter chapter, Action<double> seek)
    {
        Title = chapter.Title;
        StartText = DisplayFormat.Duration(chapter.StartSeconds);
        SeekCommand = new RelayCommand(() => seek(chapter.StartSeconds));
    }

    public string Title { get; }
    public string StartText { get; }
    public ICommand SeekCommand { get; }
}
