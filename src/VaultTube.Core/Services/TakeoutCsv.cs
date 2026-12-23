using System.Text;

namespace VaultTube.Core.Services;

/// <summary>
/// Reads the subscriptions.csv from Google Takeout (YouTube and YouTube Music, then "subscriptions").
/// Columns: Channel ID, Channel URL, Channel title.
/// </summary>
public static class TakeoutCsv
{
    public static IReadOnlyList<(string ChannelId, string Name)> Parse(string csv)
    {
        var result = new List<(string ChannelId, string Name)>();
        var seen = new HashSet<string>();

        foreach (var line in csv.Split('\n'))
        {
            var fields = SplitLine(line.TrimEnd('\r'));
            if (fields.Count == 0) continue;

            var id = fields[0].Trim().TrimStart('\uFEFF');
            if (!YouTubeIds.IsChannelId(id) || !seen.Add(id)) continue; // also skips the header row

            var name = fields.Count > 2 ? fields[2].Trim() : "";
            result.Add((id, name.Length == 0 ? id : name));
        }

        return result;
    }

    /// <summary>Splits one CSV line, honouring "quoted, fields" and "" escapes.</summary>
    internal static List<string> SplitLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];

            if (inQuotes)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    inQuotes = false;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }
}
