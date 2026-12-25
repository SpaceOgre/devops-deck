using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace DevOpsDeck.App.Shell.Fixtures;

/// <summary>
/// Another person's save, which arrives right before the first save of that page: what a page changed meanwhile looks like.
/// </summary>
/// <param name="Path">The page.</param>
/// <param name="File">The JSON file with <c>content</c>, the text it has then, and <c>commits</c>, what its last change is answered with.</param>
public sealed record FixtureWikiChange(string Path, string File);

/// <summary>
/// The wikis of the invented Azure DevOps as they are written in: the files say what they start with, and what is saved is there
/// until the app is closed. A page's version is its text's; a save must name the one the page has, and a page that is there is
/// never made again. An upload is kept and given back.
/// </summary>
internal sealed class FixtureWiki
{
    private const string Pages = "/pages";
    private const string Attachments = "/attachments";
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Wiki, string Branch, string Path), string> _texts = [];
    private readonly List<(string Wiki, string Branch, string Path)> _made = [];
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _commits = new(StringComparer.Ordinal);
    private readonly HashSet<string> _arrived = [];

    /// <summary>The saves of others that are to come.</summary>
    public IReadOnlyList<FixtureWikiChange> Meanwhile { get; init; } = [];

    /// <summary>The set's folder.</summary>
    public required string Folder { get; init; }

    /// <summary>Whether <paramref name="path"/> is a wiki's pages, by their path.</summary>
    public static bool IsPages(string path) => WikiOf(path, Pages) is not null;

    /// <summary>A page's or a level's answer, with what was saved since.</summary>
    /// <param name="path">The request's path.</param>
    /// <param name="query">Its query.</param>
    /// <param name="status">What the files answer it with.</param>
    /// <param name="text">The answer.</param>
    public HttpResponseMessage Read(string path, IReadOnlyDictionary<string, string> query, HttpStatusCode status, string text)
    {
        lock (_gate)
        {
            var key = KeyOf(path, query);
            var saved = _texts.GetValueOrDefault(key);
            if (status != HttpStatusCode.OK && saved is null)
            {
                return FixtureHandler.Json(status, text);
            }

            var page = status == HttpStatusCode.OK ? JsonNode.Parse(text)!.AsObject() : NewPage(key.Path);
            if (saved is not null)
            {
                page["content"] = saved;
            }

            AddMade(page, key);
            var answer = FixtureHandler.Json(HttpStatusCode.OK, page.ToJsonString());
            if ((string?)page["content"] is { } content)
            {
                answer.Headers.TryAddWithoutValidation("ETag", VersionOf(content));
            }

            return answer;
        }
    }

    /// <summary>A save or an upload; null: neither.</summary>
    /// <param name="path">The request's path.</param>
    /// <param name="query">Its query.</param>
    /// <param name="version">The version it names, or null.</param>
    /// <param name="body">Its body.</param>
    /// <param name="before">The page as the files have it, or null when they have none.</param>
    public HttpResponseMessage? Write(string path, IReadOnlyDictionary<string, string> query, string? version, string body, string? before)
    {
        lock (_gate)
        {
            if (WikiOf(path, Attachments) is not null && query.TryGetValue("name", out var name))
            {
                var file = $"/.attachments/{name}";
                _files[file] = Convert.FromBase64String(body);
                return FixtureHandler.Json(HttpStatusCode.Created, new JsonObject { ["name"] = name, ["path"] = file }.ToJsonString());
            }

            if (!IsPages(path))
            {
                return null;
            }

            var key = KeyOf(path, query);
            if (Meanwhile.FirstOrDefault(m => m.Path == key.Path) is { } other && _arrived.Add(key.Path))
            {
                var change = JsonNode.Parse(File.ReadAllText(System.IO.Path.Combine(Folder, other.File)))!.AsObject();
                _texts[key] = (string)change["content"]!;
                _commits[(string)change["file"]!] = change["commits"]!.ToJsonString();
            }

            var now = _texts.GetValueOrDefault(key) ?? (before is null ? null : (string?)JsonNode.Parse(before)!["content"]);
            if (now is null ? version is not null : version != VersionOf(now))
            {
                return FixtureHandler.Json(
                    now is null ? HttpStatusCode.NotFound : HttpStatusCode.PreconditionFailed,
                    new JsonObject { ["message"] = "The page is not the one that was named.", ["typeKey"] = now is null ? "WikiPageNotFoundException" : "WikiPageHasConflictsException" }.ToJsonString());
            }

            var text = (string)JsonNode.Parse(body)!["content"]!;
            _texts[key] = text;
            if (now is null)
            {
                _made.Add(key);
            }

            var page = NewPage(key.Path);
            page["content"] = text;
            var answer = FixtureHandler.Json(now is null ? HttpStatusCode.Created : HttpStatusCode.OK, page.ToJsonString());
            answer.Headers.TryAddWithoutValidation("ETag", VersionOf(text));
            return answer;
        }
    }

    /// <summary>A file uploaded before, by its path in the repository.</summary>
    public byte[]? Uploaded(IReadOnlyDictionary<string, string> query)
    {
        lock (_gate)
        {
            return query.TryGetValue("path", out var path) && path.IndexOf("/.attachments/", StringComparison.Ordinal) is >= 0 and var at ? _files.GetValueOrDefault(path[at..]) : null;
        }
    }

    /// <summary>Who changed a page last, once somebody did meanwhile.</summary>
    public string? LastChange(IReadOnlyDictionary<string, string> query)
    {
        lock (_gate)
        {
            return query.TryGetValue("searchCriteria.itemPath", out var file) ? _commits.GetValueOrDefault(file) : null;
        }
    }

    private void AddMade(JsonObject page, (string Wiki, string Branch, string Path) key)
    {
        foreach (var made in _made.Where(m => m.Wiki == key.Wiki && m.Branch == key.Branch).Select(m => m.Path))
        {
            var parent = made.LastIndexOf('/') is > 0 and var slash ? made[..slash] : "/";
            if (Find(page, parent) is not { } above || (above["subPages"] is null && above != page))
            {
                continue;
            }

            above["isParentPage"] = true;
            if (above["subPages"] is not JsonArray below)
            {
                above["subPages"] = below = [];
            }

            if (below.All(p => (string?)p!["path"] != made))
            {
                var shown = NewPage(made);
                shown["order"] = below.Count;
                below.Add((JsonNode)shown);
            }
        }
    }

    private static JsonObject? Find(JsonObject page, string path) =>
        (string?)page["path"] == path ? page : page["subPages"] is JsonArray below ? below.Select(p => Find(p!.AsObject(), path)).FirstOrDefault(p => p is not null) : null;

    private static JsonObject NewPage(string path) => new() { ["path"] = path, ["order"] = 0, ["gitItemPath"] = $"{path.Replace(' ', '-')}.md", ["subPages"] = new JsonArray() };

    private static (string Wiki, string Branch, string Path) KeyOf(string path, IReadOnlyDictionary<string, string> query) =>
        (WikiOf(path, Pages)!, query.GetValueOrDefault("versionDescriptor.version") ?? string.Empty, query.GetValueOrDefault("path") ?? "/");

    private static string? WikiOf(string path, string end)
    {
        const string Wikis = "/_apis/wiki/wikis/";
        return path.IndexOf(Wikis, StringComparison.OrdinalIgnoreCase) is >= 0 and var at && path.EndsWith(end, StringComparison.OrdinalIgnoreCase)
            ? path[(at + Wikis.Length)..^end.Length]
            : null;
    }

#pragma warning disable CA5350 // A version, as git names one, and nothing that must be safe.
    private static string VersionOf(string content) => $"\"{Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(content)))}\"";
#pragma warning restore CA5350
}
