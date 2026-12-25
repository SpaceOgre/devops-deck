using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DevOpsDeck.Phone.Fixtures;

/// <summary>
/// The votes that were given in the invented organisation, the auto-complete that was set or cancelled, the drafts that were published, and the descriptions: each is answered as Azure DevOps
/// answers one, and is there when the pull request is read again. It also says of every pull request which commit it is at, and plays what they can meet
/// (<see cref="Pretend"/>). In memory, and gone with the app.
/// </summary>
internal sealed class InventedPullRequests(Func<int, CancellationToken, Task<JsonObject?>> find, Func<Pretend> pretends)
{
    // Whom the invented token belongs to, and who made !4830.
    private const string Me = "5a3c1e00-0000-4000-8000-000000000001";
    private const string Noor = "5a3c1e00-0000-4000-8000-000000000011";
    private const string MinimumReviewers = "fa4e907d-c16b-4a4c-9dfa-4906e5d171dd";
    private const int Theirs = 4830;
    private const int Own = 4821;
    private const int OwnDraft = 4802;

    // The last push of !4821 in the folder, which its files are of.
    private const string OwnCommit = "5000000000000000000000000000000000004821";

    // A list gives no more of a description.
    private const int ListLimit = 400;

    private readonly Lock _gate = new();
    private readonly Dictionary<int, int> _votes = [];
    private readonly Dictionary<string, int> _reads = [];

    // What auto-complete was set with; null is cancelled.
    private readonly Dictionary<int, JsonObject?> _autoCompletes = [];

    private readonly HashSet<int> _published = [];

    // What was saved, or what somebody else made of it.
    private readonly Dictionary<int, string> _descriptions = [];
    private readonly HashSet<int> _overtaken = [];

    /// <summary>A vote on a pull request.</summary>
    internal static bool IsVote(HttpRequestMessage request) => request.Method == HttpMethod.Put && request.RequestUri!.Segments is [.., "reviewers/", _];

    internal async Task<HttpResponseMessage> TakeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var segments = request.RequestUri!.Segments;
        var vote = (int)JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!["vote"]!;
        lock (_gate)
        {
            _votes[int.Parse(segments[^3].TrimEnd('/'), CultureInfo.InvariantCulture)] = vote;
        }

        var reviewer = Reviewer(vote);
        reviewer["id"] = segments[^1];
        return Json(request, reviewer);
    }

    /// <summary>Auto-complete is set or cancelled on a pull request, it is published, or its description is changed.</summary>
    internal static bool IsChange(HttpRequestMessage request) => request.Method == HttpMethod.Patch && request.RequestUri!.Segments is [.., "pullRequests/", _];

    internal async Task<HttpResponseMessage> ChangeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var id = int.Parse(request.RequestUri!.Segments[^1], CultureInfo.InvariantCulture);
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
        if (await find(id, cancellationToken) is not { } pr)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
        }

        lock (_gate)
        {
            if (body["description"] is { } description)
            {
                _descriptions[id] = (string)description!;
            }
            else if (body["isDraft"] is not null)
            {
                _published.Add(id);
            }
            else
            {
                _autoCompletes[id] = (string?)body["autoCompleteSetBy"]!["id"] == Me ? body["completionOptions"]!.DeepClone().AsObject() : null;
            }

            Follow(pr, isMoved: false);
        }

        return Json(request, pr);
    }

    /// <summary>The answer to a read, with the votes, the auto-complete and the descriptions since the app started.</summary>
    internal async Task<HttpResponseMessage> WithChangesAsync(HttpRequestMessage request, HttpResponseMessage answer, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var isPolicies = path.EndsWith("/_apis/policy/evaluations", StringComparison.OrdinalIgnoreCase);
        var isPullRequests = path.Contains("/_apis/git/pullrequests", StringComparison.OrdinalIgnoreCase);
        var isPushes = path.EndsWith($"/{Own}/iterations", StringComparison.OrdinalIgnoreCase);
        if (request.Method != HttpMethod.Get || !answer.IsSuccessStatusCode || !(isPolicies || isPullRequests || isPushes))
        {
            return answer;
        }

        var read = JsonNode.Parse(await answer.Content.ReadAsStringAsync(cancellationToken), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip })!;
        lock (_gate)
        {
            if (isPolicies)
            {
                var id = int.Parse(Uri.UnescapeDataString(request.RequestUri.Query).Split("CodeReviewId/")[1].Split('/')[1].Split('&')[0], CultureInfo.InvariantCulture);
                if (pretends() == Pretend.PoliciesFailLater && Reads(path + id) > 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.Forbidden) { RequestMessage = request };
                }

                Follow(read["value"]!.AsArray(), id);
            }
            else if (isPushes)
            {
                foreach (var push in read["value"]!.AsArray().Where(_ => pretends() == Pretend.IPushedLast))
                {
                    push!["author"] = Person(Me, "Alex Example");
                }
            }
            else if (read["value"] is JsonArray all)
            {
                foreach (var pr in all.OfType<JsonObject>())
                {
                    Follow(pr, isMoved: false);
                    if ((string?)pr["description"] is { Length: > ListLimit } whole)
                    {
                        pr["description"] = whole[..ListLimit];
                    }
                }
            }
            else
            {
                Overtake(read.AsObject(), path);
                Follow(read.AsObject(), pretends() == Pretend.PushedMeanwhile && Reads(path) > 1);
            }
        }

        return Json(request, read);
    }

    // Its page reads it, then its opening for a change, and then the save.
    private void Overtake(JsonObject pr, string path)
    {
        var id = (int)pr["pullRequestId"]!;
        if (pretends() == Pretend.CommentOvertaken && Reads(path) > 2 && _overtaken.Add(id))
        {
            _descriptions[id] = $"{_descriptions.GetValueOrDefault(id) ?? (string?)pr["description"]}\n\nThe retry limit is settled: **five**.".Trim();
        }
    }

    private int Reads(string what) => _reads[what] = _reads.GetValueOrDefault(what) + 1;

    // Under _gate.
    private void Follow(JsonObject pr, bool isMoved)
    {
        var id = (int)pr["pullRequestId"]!;
        if (isMoved || pr["lastMergeSourceCommit"] is null)
        {
            pr["lastMergeSourceCommit"] = new JsonObject { ["commitId"] = id == Own && !isMoved ? OwnCommit : (isMoved ? "d" : "c") + id.ToString("D39", CultureInfo.InvariantCulture) };
        }

        var merges = pretends() == Pretend.VoteMerges && id == Theirs;
        if (merges)
        {
            pr["autoCompleteSetBy"] = Person(Noor, "Noor Sample");
        }

        if (_descriptions.TryGetValue(id, out var description))
        {
            pr["description"] = description;
        }

        if (_published.Contains(id))
        {
            pr["isDraft"] = false;
        }

        FollowAutoComplete(pr, id);
        if (!_votes.TryGetValue(id, out var vote))
        {
            return;
        }

        var reviewers = pr["reviewers"] as JsonArray ?? [];
        if (reviewers.OfType<JsonObject>().FirstOrDefault(r => (string?)r["id"] == Me) is { } mine)
        {
            mine["vote"] = vote;
        }
        else
        {
            reviewers.Add((JsonNode)Reviewer(vote));
        }

        pr["reviewers"] = reviewers.Parent is null ? reviewers : reviewers.DeepClone();
        if (merges && vote > 0)
        {
            pr["status"] = "completed";
        }
    }

    // Under _gate.
    private void FollowAutoComplete(JsonObject pr, int id)
    {
        var isNotSet = id == Own && pretends() is (Pretend.NoAutoComplete or Pretend.NothingOpen);
        if (id == Own && pretends() == Pretend.NothingOpen)
        {
            foreach (var reviewer in pr["reviewers"]!.AsArray().Where(r => (bool?)r!["isRequired"] == true))
            {
                reviewer!["vote"] = 10;
            }
        }

        if (_autoCompletes.TryGetValue(id, out var options))
        {
            pr.Remove("autoCompleteSetBy");
            if (options is not null)
            {
                pr["autoCompleteSetBy"] = Person(Me, "Alex Example");
                pr["completionOptions"] = options.DeepClone();
                if (id == Own && pretends() == Pretend.NothingOpen)
                {
                    pr["status"] = "completed";
                }
            }
        }
        else if (isNotSet)
        {
            pr.Remove("autoCompleteSetBy");
        }
        else if (id == OwnDraft && pretends() == Pretend.DraftHasAutoComplete)
        {
            pr["autoCompleteSetBy"] = Person(Me, "Alex Example");
        }
    }

    // Under _gate.
    private void Follow(JsonArray evaluations, int id)
    {
        if (id == Own && pretends() == Pretend.NothingOpen)
        {
            foreach (var policy in evaluations)
            {
                policy!["status"] = "approved";
            }
        }

        if (evaluations.OfType<JsonObject>().FirstOrDefault(e => (string?)e["configuration"]!["type"]!["id"] == MinimumReviewers) is not { } minimum)
        {
            return;
        }

        var pretend = pretends();
        var settings = pretend == Pretend.VoteMerges && id == Theirs ? Settings(needed: 1, creatorCounts: false, blocksLastPusher: false)
            : pretend is Pretend.OwnVoteCounts or Pretend.IPushedLast && id == Own ? Settings(needed: 2, creatorCounts: true, blocksLastPusher: pretend == Pretend.IPushedLast)
            : null;
        if (settings is not null)
        {
            minimum["configuration"]!["settings"] = settings;
        }

        if (pretends() == Pretend.VoteMerges && id == Theirs)
        {
            // Nothing else holds it.
            foreach (var other in evaluations.Where(e => e != minimum))
            {
                other!["status"] = "approved";
            }
        }

        if (id == Theirs && _votes.GetValueOrDefault(id) > 0)
        {
            minimum["status"] = "approved";
        }
    }

    private static JsonObject Settings(int needed, bool creatorCounts, bool blocksLastPusher) => new()
    {
        ["minimumApproverCount"] = needed,
        ["creatorVoteCounts"] = creatorCounts,
        ["blockLastPusherVote"] = blocksLastPusher,
        ["requireVoteOnEachIteration"] = false,
    };

    private static JsonObject Person(string id, string name) => new() { ["id"] = id, ["displayName"] = name };

    private static JsonObject Reviewer(int vote)
    {
        var reviewer = Person(Me, "Alex Example");
        reviewer["uniqueName"] = "alex.example@example.test";
        reviewer["vote"] = vote;
        return reviewer;
    }

    private static HttpResponseMessage Json(HttpRequestMessage request, JsonNode body) =>
        new(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
