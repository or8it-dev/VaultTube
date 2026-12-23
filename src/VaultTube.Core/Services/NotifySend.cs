using System.Net;

namespace VaultTube.Core.Services;

/// <summary>Builds the notify-send command line for Linux desktop notifications.</summary>
public static class NotifySend
{
    /// <summary>The action ID that notify-send prints when the user clicks the "Watch" button.</summary>
    public const string WatchAction = "watch";

    public static IReadOnlyList<string> BuildArguments(string title, string body, bool withWatchAction)
    {
        var args = new List<string>
        {
            "--app-name=VaultTube",
            "--icon=video-x-generic",
            "--expire-time=10000"
        };

        if (withWatchAction)
        {
            // --wait keeps notify-send running until the notification closes, so it can report a click.
            args.Add("--wait");
            args.Add($"--action={WatchAction}=Watch");
        }

        // "--" ends option parsing, so a video title starting with "-" can't be read as a flag.
        args.Add("--");
        args.Add(Clean(title));

        // The body supports a little markup, so characters like < and & must be escaped.
        args.Add(WebUtility.HtmlEncode(Clean(body)));
        return args;
    }

    private static string Clean(string text) =>
        text.Replace('\r', ' ').Replace('\n', ' ').Trim();
}
