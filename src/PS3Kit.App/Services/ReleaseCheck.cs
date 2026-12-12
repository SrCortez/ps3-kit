using System.Net.Http;
using System.Text.Json;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Services;

/// <summary>The newest webMAN MOD the author published, and the page where it is.</summary>
public sealed record WebManRelease(WebManVersion Version, string PageUrl);

public interface IReleaseCheck
{
    /// <summary>Null when there is no internet, the answer is not understood or the time ran out. Never throws.</summary>
    Task<WebManRelease?> LatestWebManAsync(CancellationToken ct);
}

/// <summary>
/// The only thing the program asks of the internet: the author's list of versions on GitHub. Nothing of the user goes in the
/// request, and nothing is downloaded: the program only says there is a newer version and opens the author's page.
/// </summary>
public sealed class GitHubReleaseCheck(HttpClient http) : IReleaseCheck
{
    public const string ApiUrl = "https://api.github.com/repos/aldostools/webMAN-MOD/releases/latest";
    public const string ReleasesPage = "https://github.com/aldostools/webMAN-MOD/releases";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    public async Task<WebManRelease?> LatestWebManAsync(CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Limit);
            using var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            request.Headers.UserAgent.ParseAdd("PS3Kit");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, cts.Token);
            if (!response.IsSuccessStatusCode) return null;
            return Parse(await response.Content.ReadAsStringAsync(cts.Token));
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            if (ct.IsCancellationRequested) throw;
            return null;
        }
    }

    /// <summary>The version is in the name of the publication ("webMAN MOD 1.47.50g"); the tag alone misses the letter.</summary>
    internal static WebManRelease? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) return null;
            var version = WebManVersion.Find(Text(root, "name")) ?? WebManVersion.Find(Text(root, "tag_name"));
            if (version is null) return null;
            // The link is only used when it is the author's own page; anything else falls back to the list of versions.
            var page = Text(root, "html_url");
            return new WebManRelease(version, page is not null && page.StartsWith(ReleasesPage + "/", StringComparison.Ordinal) ? page : ReleasesPage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
