using System.Text.RegularExpressions;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.GitTags;

/// <summary>What the tags of orders-api started, and tags added to its list, for the dialogs that create a tag.</summary>
internal static partial class RunsOfTags
{
    /// <summary>The reason of a tag without any run.</summary>
    public const string None = "no run";

    private const string MainTip = "5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2";

    // Commits of tags that the fixtures do not have: main's newest, which the added tags are on, and v2.6.8's.
    private static readonly string[] _commits = [MainTip, "6c08f6c7a9b0d1e2435e6f708192a3b4c5d60f68"];

    /// <param name="fixtures">What answers the dialog.</param>
    /// <param name="reasonOf">The reason of a tag's one run, <see cref="None"/> for no run, or empty for a run without a reason.</param>
    /// <param name="added">Tags on main's newest commit, listed with the fixtures' own.</param>
    public static void Are(DefaultFixtures fixtures, Func<string, string> reasonOf, params string[] added)
    {
        fixtures.Capture.MapBody = (uri, body) => added.Length > 0 && uri.Contains("/repositories/orders-api/refs?filter=tags%2F&", StringComparison.Ordinal)
            ? body.Replace("\"value\": [", "\"value\": [" + string.Concat(added.Select(t => $$"""{"name":"refs/tags/{{t}}","objectId":"{{MainTip}}"},""")), StringComparison.Ordinal)
            : body;
        fixtures.Capture.AtOnce = uri =>
        {
            if (_commits.FirstOrDefault(id => uri.Contains($"/repositories/orders-api/commits/{id}?", StringComparison.Ordinal)) is { } commit)
            {
                return $$$"""{"commitId":"{{{commit}}}","comment":"One","committer":{"name":"Alex Example","date":"2026-12-10T06:00:00Z"}}""";
            }

            if (TagOfQuery().Match(uri) is not { Success: true } match)
            {
                return null;
            }

            var tag = match.Groups[1].Value;
            var reason = reasonOf(tag);
            if (reason == None)
            {
                return """{"count":0,"value":[]}""";
            }

            var said = reason.Length == 0 ? string.Empty : $"\"reason\":\"{reason}\",";
            return $$"""{"count":1,"value":[{"id":9001,"definition":{"id":999,"name":"lint"},{{said}}"status":"completed","result":"succeeded","sourceBranch":"refs/tags/{{tag}}"}]}""";
        };
    }

    [GeneratedRegex("branchName=refs%2Ftags%2F([^&]+)")]
    private static partial Regex TagOfQuery();
}
