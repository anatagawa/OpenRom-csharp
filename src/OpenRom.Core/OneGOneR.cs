// OpenROM — Universal ROM Compression Suite
// C# port of the Dart core by M5 Dev | GPL v3

using System.Globalization;
using System.Text.RegularExpressions;

namespace OpenRom.Core;

public sealed class OneGOneRFileResult
{
    public required string OriginalPath { get; init; }
    public required string FileName { get; init; }
    public required string CleanTitle { get; init; }
    public required bool IsWinner { get; init; }
    public string? DestinationPath { get; init; }
    public required string Reason { get; init; }

    public Dictionary<string, object?> ToJson() => new()
    {
        ["original_path"] = OriginalPath,
        ["filename"] = FileName,
        ["clean_title"] = CleanTitle,
        ["is_winner"] = IsWinner,
        ["destination_path"] = DestinationPath,
        ["reason"] = Reason,
    };
}

public sealed class OneGOneRSummary
{
    public required int TotalFiles { get; init; }
    public required int KeptCount { get; init; }
    public required int MovedCount { get; init; }
    public required IReadOnlyList<OneGOneRFileResult> Results { get; init; }

    public Dictionary<string, object?> ToJson() => new()
    {
        ["total_files"] = TotalFiles,
        ["kept_count"] = KeptCount,
        ["moved_count"] = MovedCount,
        ["results"] = Results.Select(r => r.ToJson()).ToList(),
    };
}

/// <summary>"One Game, One ROM": keeps the best regional/revision dump of each title.</summary>
public static partial class OneGOneR
{
    public static readonly IReadOnlyList<string> DefaultRegionPriority = ["USA", "Europe", "Japan"];

    // Parenthesized ( ... ) and bracketed [ ... ] tags
    [GeneratedRegex(@"[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex TagRegex();

    // Rev X, Revision X
    [GeneratedRegex(@"\b(?:rev|revision)[\s\._]*([0-9a-z]+)\b")]
    private static partial Regex RevisionRegex();

    // v1.1, v1.2, v2.0
    [GeneratedRegex(@"\bv(\d+)(?:\.(\d+))?\b")]
    private static partial Regex VersionRegex();

    public static string ExtractCleanTitle(string filename)
    {
        var title = Path.GetFileNameWithoutExtension(filename);
        return TagRegex().Replace(title, string.Empty).Trim();
    }

    private static int GetRegionRank(string filename, IReadOnlyList<string> regionPriority)
    {
        var tags = TagRegex().Matches(filename.ToLowerInvariant()).Select(m => m.Value).ToList();

        for (var i = 0; i < regionPriority.Count; i++)
        {
            var region = regionPriority[i].Trim().ToLowerInvariant();
            if (region.Length == 0) continue;

            if (tags.Any(tag => TagMatchesRegion(tag, region)))
            {
                return i;
            }
        }
        return 9999;
    }

    private static bool TagMatchesRegion(string tagContent, string region) => region switch
    {
        "usa" or "us" =>
            tagContent.Contains("usa") || tagContent.Contains("us,") ||
            tagContent.Contains("us)") || tagContent.Contains("america"),
        "europe" or "eur" or "eu" =>
            tagContent.Contains("europe") || tagContent.Contains("eur") ||
            tagContent.Contains("eu,") || tagContent.Contains("eu)"),
        "japan" or "jpn" or "jp" =>
            tagContent.Contains("japan") || tagContent.Contains("jpn") ||
            tagContent.Contains("jp,") || tagContent.Contains("jp)"),
        _ => tagContent.Contains(region),
    };

    private static int GetRevisionLevel(string filename)
    {
        var nameLower = filename.ToLowerInvariant();

        var revMatch = RevisionRegex().Match(nameLower);
        if (revMatch.Success)
        {
            var val = revMatch.Groups[1].Value;
            if (int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) return parsed;
            return val switch
            {
                "b" => 2,
                "c" => 3,
                _ => 1,
            };
        }

        var vMatch = VersionRegex().Match(nameLower);
        if (vMatch.Success)
        {
            var major = int.TryParse(vMatch.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var ma) ? ma : 1;
            var minor = vMatch.Groups[2].Success &&
                int.TryParse(vMatch.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var mi) ? mi : 0;
            return major * 10 + minor;
        }

        return 0;
    }

    private static int GetDumpScore(string filename)
    {
        var score = 0;
        if (filename.Contains("[!]")) score += 10;
        if (filename.Contains("[b") || filename.Contains("[h")) score -= 10;
        return score;
    }

    public static OneGOneRSummary Filter(
        string folderPath,
        IReadOnlyList<string>? regionPriority = null,
        bool dryRun = false,
        bool moveDuplicates = true)
    {
        regionPriority ??= DefaultRegionPriority;

        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException($"Folder does not exist: {folderPath}");
        }

        var files = Directory.EnumerateFiles(folderPath)
            .Where(f => !Path.GetFileName(f).StartsWith('.'))
            .ToList();

        // Titles in first-seen order
        var clusterOrder = new List<string>();
        var clusters = new Dictionary<string, List<string>>();

        foreach (var file in files)
        {
            var clean = ExtractCleanTitle(Path.GetFileName(file));
            if (clean.Length == 0) continue;
            if (!clusters.TryGetValue(clean, out var list))
            {
                clusters[clean] = list = [];
                clusterOrder.Add(clean);
            }
            list.Add(file);
        }

        var results = new List<OneGOneRFileResult>();
        var keptCount = 0;
        var movedCount = 0;
        var dupDir = Path.Combine(folderPath, "_duplicates");

        foreach (var cleanTitle in clusterOrder)
        {
            var fileList = clusters[cleanTitle];

            // Sort candidates so the top candidate is index 0
            fileList.Sort((a, b) =>
            {
                var fnameA = Path.GetFileName(a);
                var fnameB = Path.GetFileName(b);

                // 1. Region rank (lower index is better)
                var rankA = GetRegionRank(fnameA, regionPriority);
                var rankB = GetRegionRank(fnameB, regionPriority);
                if (rankA != rankB) return rankA.CompareTo(rankB);

                // 2. Revision level (higher is better)
                var revA = GetRevisionLevel(fnameA);
                var revB = GetRevisionLevel(fnameB);
                if (revA != revB) return revB.CompareTo(revA);

                // 3. Dump score
                var dumpA = GetDumpScore(fnameA);
                var dumpB = GetDumpScore(fnameB);
                if (dumpA != dumpB) return dumpB.CompareTo(dumpA);

                // Tie breaker: alphabetical
                return string.CompareOrdinal(fnameA, fnameB);
            });

            var winner = fileList[0];
            var winnerName = Path.GetFileName(winner);

            results.Add(new OneGOneRFileResult
            {
                OriginalPath = winner,
                FileName = winnerName,
                CleanTitle = cleanTitle,
                IsWinner = true,
                Reason = "Preferred regional/revision version",
            });
            keptCount++;

            foreach (var dup in fileList.Skip(1))
            {
                var dupName = Path.GetFileName(dup);
                var destPath = Path.Combine(dupDir, dupName);

                if (!dryRun && moveDuplicates)
                {
                    Directory.CreateDirectory(dupDir);
                    File.Move(dup, destPath, overwrite: true);
                }

                results.Add(new OneGOneRFileResult
                {
                    OriginalPath = dup,
                    FileName = dupName,
                    CleanTitle = cleanTitle,
                    IsWinner = false,
                    DestinationPath = destPath,
                    Reason = $"Duplicate of {winnerName}",
                });
                movedCount++;
            }
        }

        return new OneGOneRSummary
        {
            TotalFiles = files.Count,
            KeptCount = keptCount,
            MovedCount = movedCount,
            Results = results,
        };
    }
}
