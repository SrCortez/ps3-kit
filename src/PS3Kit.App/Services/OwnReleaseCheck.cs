using System.Net.Http;
using System.Text.Json;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Services;

/// <summary>The newest PS3 Kit published, and the page that tells how to update.</summary>
public sealed record OwnRelease(WebManVersion Version, string PageUrl);

public interface IOwnReleaseCheck
{
    /// <summary>Null when there is no internet, the answer is not understood or the time ran out.</summary>
    Task<OwnRelease?> LatestAsync(CancellationToken ct);
}

/// <summary>
/// Asks GitHub for PS3 Kit's own list of versions. Nothing of the user goes in the request and nothing is downloaded: the
/// program only says there is a newer version and opens the "Atualizar" page of its own site (what changed, how to update,
/// the download), never GitHub. The list is read, not "latest": test versions are published as pre-releases, which "latest"
/// leaves out.
/// </summary>
public sealed class GitHubOwnReleaseCheck(HttpClient http) : IOwnReleaseCheck
{
    public const string ApiUrl = "https://api.github.com/repos/SrCortez/ps3-kit/releases?per_page=10";
    /// <summary>Where the notice sends the person: the update page of the program's site.</summary>
    public const string UpdatePage = "https://ps3kit.pages.dev/atualizar/";
    /// <summary>The same page in English, for a program shown in English.</summary>
    public const string UpdatePageEn = "https://ps3kit.pages.dev/en/update/";
    /// <summary>The same page in Spanish, for a program shown in Spanish.</summary>
    public const string UpdatePageEs = "https://ps3kit.pages.dev/es/actualizar/";

    /// <summary>The update page in the language of the interface.</summary>
    public static string UpdatePageFor(string language) =>
        language == Language.Portuguese ? UpdatePage : language == Language.Spanish ? UpdatePageEs : UpdatePageEn;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(8);

    public async Task<OwnRelease?> LatestAsync(CancellationToken ct)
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

    /// <summary>The highest version of the list, whatever the order GitHub gives; drafts and unreadable lines are skipped.</summary>
    internal static OwnRelease? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            OwnRelease? best = null;
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object) continue;
                if (r.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
                // "v0.3.0": the "v" is glued to the number, so it goes before the search.
                var version = WebManVersion.Find(Text(r, "tag_name")?.TrimStart('v', 'V'));
                if (version is null || best is not null && version.CompareTo(best.Version) <= 0) continue;
                // The page is always ours: nothing GitHub answers decides where the browser goes.
                best = new OwnRelease(version, UpdatePage);
            }
            return best;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement r, string name) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
