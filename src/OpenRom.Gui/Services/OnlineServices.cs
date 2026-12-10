// OpenROM — Opt-in online features (GitHub update check, RetroAchievements hash lookup)
// C# port of the Flutter GUI by M5 Dev | GPL v3

using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace OpenRom.Gui.Services;

public sealed record UpdateCheckResult(
    bool HasUpdate = false,
    string? LatestVersion = null,
    string? ReleaseUrl = null,
    string Error = "");

public sealed record RaHashResult(
    string Hash,
    bool Found = false,
    string? GameTitle = null,
    int? AchievementCount = null,
    string? GamePageUrl = null,
    string Error = "");

public static class OnlineServices
{
    private const string RepoApi = "https://api.github.com/repos/anatagawa/OpenRom-csharp/releases/latest";
    private const string RaBaseUrl = "https://retroachievements.org/API";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("OpenROM");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>Checks GitHub releases for a newer version. Never throws.</summary>
    /// <param name="currentVersion">Like "3.7.0" (no "v" prefix).</param>
    public static async Task<UpdateCheckResult> CheckForUpdateAsync(string currentVersion)
    {
        try
        {
            using var response = await Http.GetAsync(RepoApi);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(Error: $"GitHub API returned {(int)response.StatusCode}");
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var tag = (GetString(doc.RootElement, "tag_name") ?? string.Empty).TrimStart('v');
            return new UpdateCheckResult(IsNewer(tag, currentVersion), tag, GetString(doc.RootElement, "html_url"));
        }
        catch (Exception e)
        {
            return new UpdateCheckResult(Error: e.Message);
        }
    }

    /// <summary>True if <paramref name="remote"/> is a higher semver than <paramref name="current"/>.</summary>
    public static bool IsNewer(string remote, string current)
    {
        static int[]? Parse(string version)
        {
            var parts = version.Split('.');
            var numbers = new int[3];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return null;
                if (i < 3) numbers[i] = n;
            }
            return numbers;
        }

        var r = Parse(remote);
        var c = Parse(current);
        if (r == null || c == null) return false;

        for (var i = 0; i < 3; i++)
        {
            if (r[i] != c[i]) return r[i] > c[i];
        }
        return false;
    }

    /// <summary>Looks a ROM up by MD5 on RetroAchievements. Never throws.</summary>
    public static async Task<RaHashResult> LookupRetroAchievementsAsync(string filePath, string username, string apiKey)
    {
        var hash = string.Empty;
        try
        {
            await using (var stream = File.OpenRead(filePath))
            {
                hash = Convert.ToHexStringLower(await MD5.HashDataAsync(stream));
            }

            var url = $"{RaBaseUrl}/API_GetGameInfoByMD5.php?z={Uri.EscapeDataString(username)}" +
                $"&y={Uri.EscapeDataString(apiKey)}&m={hash}";
            using var response = await Http.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                return new RaHashResult(hash, Error: $"RA API returned {(int)response.StatusCode}");
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            // RA returns 0 or null ID when the hash is not found
            var gameId = root.TryGetProperty("ID", out var id) && id.TryGetInt32(out var n) ? n : 0;
            if (gameId == 0) return new RaHashResult(hash);

            return new RaHashResult(
                hash,
                Found: true,
                GameTitle: GetString(root, "Title"),
                AchievementCount: root.TryGetProperty("NumAchievements", out var count) && count.TryGetInt32(out var c) ? c : null,
                GamePageUrl: $"https://retroachievements.org/game/{gameId}");
        }
        catch (Exception e)
        {
            return new RaHashResult(hash, Error: e.Message);
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
