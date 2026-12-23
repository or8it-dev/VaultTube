using VaultTube.Core.Mpv;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>One line of the "which tools do I have" list.</summary>
public sealed record ToolStatus(string Name, bool Found, string Detail)
{
    public override string ToString() => (Found ? "OK    " : "Missing  ") + Name + (Detail.Length > 0 ? ": " + Detail : "");
}

public static class ToolReport
{
    public static IReadOnlyList<ToolStatus> Build(AppSettings settings)
    {
        var list = new List<ToolStatus>
        {
            FromInfo(ToolLocator.Describe("yt-dlp", settings.YtDlpPath), "needed for everything"),
            FromInfo(ToolLocator.Describe("deno"), "lets yt-dlp read YouTube's player scripts"),
            FromInfo(ToolLocator.Describe("ffmpeg"), "needed to merge downloads")
        };

        var libmpv = MpvEngine.IsLibraryAvailable();
        list.Add(new ToolStatus("libmpv (embedded player)", libmpv, libmpv ? "found" : "not found"));
        list.Add(FromInfo(ToolLocator.Describe("mpv", settings.MpvPath), "for Pop out and the mpv window"));
        return list;
    }

    private static ToolStatus FromInfo(ToolInfo info, string missingNote) =>
        info.Source == ToolSource.NotFound
            ? new ToolStatus(info.Name, false, missingNote)
            : new ToolStatus(info.Name, true, DescribeSource(info));

    private static string DescribeSource(ToolInfo info) => info.Source switch
    {
        ToolSource.Settings => "from your settings",
        ToolSource.Bundled => "bundled with VaultTube",
        ToolSource.Downloaded => "installed by VaultTube",
        _ => "installed on this computer"
    };
}
