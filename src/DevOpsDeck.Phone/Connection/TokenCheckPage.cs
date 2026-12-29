using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Connection;

/// <summary>A part of the app on the screen.</summary>
public sealed record CheckLine(string Name, PartState State, string? Detail);

public enum WriteState
{
    Worked,
    Refused,
    NotTried,
}

/// <summary>A write on the screen, with what became of the last one with this token.</summary>
public sealed record WriteLine(string Name, WriteState State, string Under);

/// <summary>What stands in place of a result, or over an older one.</summary>
/// <param name="Lead">Bold words.</param>
/// <param name="Text">What it means.</param>
/// <param name="IsRefusal">The token is not accepted: a new one is offered.</param>
public sealed record CheckBanner(string Lead, string Text, bool IsRefusal);

/// <summary>
/// "Check the token": the check of a pasted token (<see cref="TokenCheck"/>), asked of the stored one. It runs at a tap, one at
/// a time, and stops when its screen is left. What it finds is kept without the token (<see cref="TokenNotes"/>), and then
/// the session is opened anew, so that whatever was refused is asked again.
/// </summary>
public sealed class TokenCheckPage
{
    // A part of a check that shows only while it does not work.
    private const string NamesPart = "Names of mentioned people";
    private const string ProjectsPart = "Projects and teams";

    // Every write the phone sends, by its line in PhoneWrites (what it is for), in the order shown, and what one refusal is about.
    private static readonly (string Line, string Name, string One)[] _writes =
    [
        ("a comment on a work item", "Comment on work items", "work item"),
        ("an image for a comment or a long text of a work item", "Add images to comments and texts of work items", "work item"),
        ("a comment on a pull request itself", "Comment on pull requests", "pull request"),
        ("the text of an own comment on a work item", "Edit your comments on work items", "comment"),
        ("the text of an own comment on a pull request", "Edit your comments on pull requests", "comment"),
        (PhoneWrites.LikeFor, "Like comments on pull requests", "comment"),
        (PhoneWrites.UnlikeFor, "Remove your likes", "comment"),
        (PhoneWrites.ReactFor, "React to comments on work items", "comment"),
        (PhoneWrites.UnreactFor, "Remove your reactions", "comment"),
        ("a work item's state, and nothing else of it", "Change the state of a work item", "item"),
        ("one long text of a work item that is Markdown already", "Edit the long texts of a work item", "item"),
        ("the answer to one approval that waits for the person", "Approve or reject deployments", "deployment"),
        (PhoneWrites.VoteFor, "Vote on pull requests", "pull request"),
        (PhoneWrites.SetAutoCompleteFor, "Set auto-complete on pull requests", "pull request"),
        (PhoneWrites.CancelAutoCompleteFor, "Cancel auto-complete", "pull request"),
        (PhoneWrites.PublishFor, "Publish your drafts", "pull request"),
        (PhoneWrites.DescriptionFor, "Edit the description of a pull request", "pull request"),
        (PhoneWrites.PullRequestImageFor, "Add images to comments and descriptions of pull requests", "pull request"),
        (PhoneWrites.CheckRunFor, "Check a deployment before it starts", "pipeline"),
        (PhoneWrites.RunFor, "Start deployments", "pipeline"),
        (PhoneWrites.RollBackFor, "Roll back a deployment", "pipeline"),
        (PhoneWrites.TagFor, "Tag the next version", "version"),
    ];

    private readonly PhoneApp _app;
    private CancellationTokenSource? _running;

    private CheckBanner? _failed;

    internal TokenCheckPage(PhoneApp app) => _app = app;

    public bool IsChecking => _running is not null;

    private KeptCheck? Kept => _app.Settings.Shown?.AboutToken?.Check;

    /// <summary>What the person must know before the rest, or null.</summary>
    public CheckBanner? Banner => IsChecking ? null : _failed ?? (Kept is { IsRefused: true } ? Refusal : null);

    /// <summary>The token is not accepted: it is what was last found, or what was found just now.</summary>
    public bool IsRefused => Banner is { IsRefusal: true };

    /// <summary>The result is from a check before this one, which could not tell anything.</summary>
    public bool IsLastCheck => _failed is { IsRefusal: false } && Kept is not null;

    /// <summary>The heading over the result; null when there is none to show.</summary>
    public string? Title => Kept is not { } kept || IsRefused ? null
        : IsLastCheck ? "The last check"
        : VerdictOf(kept) switch
        {
            Verdict.Missing => "Something is missing",
            Verdict.NotAllKnown => "Not all of it is known",
            Verdict.Works => "This token works",
        };

    private enum Verdict
    {
        Works,
        Missing,
        NotAllKnown,
    }

    // A part that is only optional and not in the token is no fault. One kept from an earlier check was not learned by this one.
    private static Verdict VerdictOf(KeptCheck kept) =>
        kept.Parts.Any(p => p.State == PartState.Missing) ? Verdict.Missing
        : kept.Parts.Any(p => p.State == PartState.Unknown || p.At != kept.At) ? Verdict.NotAllKnown
        : Verdict.Works;

    /// <summary>The line under the heading, or in place of a result.</summary>
    public string? Under
    {
        get
        {
            if (Kept is not { } kept)
            {
                return IsChecking ? "Asking Azure DevOps what the token gives" : _failed is null ? "Not checked yet" : null;
            }

            if (IsRefused)
            {
                return null;
            }

            var at = Trouble.Clock(kept.At, _app.Environment.Time);
            if (IsLastCheck)
            {
                return kept.IsRefused ? $"{at}. Azure DevOps did not accept the token then." : at;
            }

            var when = IsChecking ? "Checking again." : $"Checked {at}.";
            return kept.UserName is { } person ? $"It belongs to {person}. {when}" : when;
        }
    }

    public IReadOnlyList<CheckLine> Reads => Kept is not { } kept || IsRefused ? [] : [.. kept.Parts.Select(p => new CheckLine(p.Name, p.State, DetailOf(p, kept)))];

    /// <summary>The writes, under a result of its own: not under one that only says when the last check was.</summary>
    public IReadOnlyList<WriteLine> Writes => Title is null || IsLastCheck ? [] :
    [
        .. _writes.Where(w => (_app.Settings.Shown is { ChangePullRequests: true } || !PhoneWrites.NeedChangePullRequests.Contains(w.Line))
            && (!PhoneWrites.NeedStartDeployments.Contains(w.Line) || _app.Settings.Shown is { StartDeployments: true } && IsOfProfile(w.Line))).Select(Written),
    ];

    // What the team profile has nothing for is not named.
    private bool IsOfProfile(string line) => StartNeeds.Of(_app.Session) is var needs && (line == PhoneWrites.TagFor ? needs.Tags : needs.Deploys);

    /// <summary>Something is not in the token, needed or not, that can be ticked on the same one.</summary>
    public bool CanExtend => !IsChecking && Title is not null && !IsLastCheck && Kept!.Parts.Any(p => p.State is PartState.Missing or PartState.Without);

    /// <summary>The line of the row in Settings.</summary>
    public string Row => Kept is not { } kept ? "Not checked yet"
        : kept.IsRefused ? $"Not accepted. Checked {Trouble.Clock(kept.At, _app.Environment.Time)}"
        : $"Checked {Trouble.Clock(kept.At, _app.Environment.Time)}, " + VerdictOf(kept) switch
        {
            Verdict.Missing => "something is missing",
            Verdict.NotAllKnown => "not all of it is known",
            Verdict.Works => "all it needs works",
        };

    private static CheckBanner Refusal => new(
        "Azure DevOps does not accept this token", "It has expired, or it was revoked. What is on the phone is still there to read.", IsRefusal: true);

    /// <summary>Checks the stored token. Does nothing while one check is under way, or without a connection.</summary>
    public async Task CheckAsync()
    {
        if (IsChecking || _app.IsLocked || _app.Session is not { } session || _app.Settings.Connection is not { } saved
            || !AdoOrganization.TryParse(saved.Organisation, out var organisation, out _))
        {
            return;
        }

        var (token, problem, _) = _app.StoredToken(saved);
        if (token is null)
        {
            _failed = new("The token was not checked", problem, IsRefusal: false);
            _app.RaiseChanged();
            return;
        }

        var time = _app.Environment.Time;
        using var running = new CancellationTokenSource();
        (_running, _failed) = (running, null);
        _app.RaiseChanged();
        var accepted = false;
        try
        {
            using var check = new TokenCheck(organisation, token, _app.Environment.Network(), time);
            var report = await check.RunAsync(saved.ProjectId.ToString("D"), saved.TeamId, time, running.Token);
            if (IsStillWanted())
            {
                accepted = true;
                if (report.Projects.Count > 0 && report.Project?.Id != saved.ProjectId)
                {
                    // What it would read is of another project, so it says nothing about this one.
                    _failed = new("This token was not checked",
                        $"It does not see the project {saved.Project}. Choose another project in Settings, or ask for access.", IsRefusal: false);
                }
                else
                {
                    Keep(Result(report, time.GetUtcNow()));
                }
            }
        }
        catch (TokenRefusedException ex)
        {
            if (IsStillWanted())
            {
                if (ex.Trouble.Kind == TroubleKind.TokenRefused)
                {
                    Keep(new KeptCheck(time.GetUtcNow(), null, IsRefused: true, []));
                }
                else
                {
                    _failed = NotChecked(ex.Trouble, organisation.Name);
                }
            }
        }
        catch (OperationCanceledException) when (running.IsCancellationRequested)
        {
            // The screen was left.
        }
#pragma warning disable CA1031 // Whatever happens is a line on the screen, never a button that does nothing.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (IsStillWanted())
            {
                _failed = NotChecked(Trouble.Of(ex, new ReadSubject("what this token gives", "Project and Team: Read"), time), organisation.Name);
            }
        }
        finally
        {
            if (ReferenceEquals(_running, running))
            {
                _running = null;
                _app.RaiseChanged();
            }
        }

        if (accepted && !running.IsCancellationRequested)
        {
            await _app.AskAgainAsync(session, token);
        }

        bool IsStillWanted() => !running.IsCancellationRequested && ReferenceEquals(_app.Session, session);
    }

    /// <summary>Stops a check that is under way, and forgets what this visit said: the screen is left, or the token is another.</summary>
    internal void Leave()
    {
        Stop();
        _failed = null;
    }

    /// <summary>A check runs only while its screen is on top: under another one, a new session would end what is asked there.</summary>
    internal void FollowStack()
    {
        if (!_app.Navigation.Stack.Any(s => s is TokenCheckScreen))
        {
            Leave();
        }
        else if (_app.Navigation.Top is not TokenCheckScreen)
        {
            Stop();
        }
    }

    private void Stop()
    {
        _running?.Cancel();
        _running = null;
    }

    private void Keep(KeptCheck check) => _app.Set(s => s.WithShown(p => p with { AboutToken = (p.AboutToken ?? new()) with { Check = check } }));

    // What this check could not tell keeps what an earlier one found.
    private KeptCheck Result(TokenReport report, DateTimeOffset at)
    {
        var before = Kept is { IsRefused: false } last ? last.Parts : [];
        List<KeptPart> parts = [];
        foreach (var part in report.Parts)
        {
            var known = before.FirstOrDefault(p => p.Name == part.Name && p.State != PartState.Unknown);
            if (part.State == PartState.Unknown && known is not null)
            {
                parts.Add(known);
            }
            else if (part.State != PartState.Unknown || part.Name != NamesPart || before.Count == 0)
            {
                parts.Add(new(part.Name, part.State, at, part.Detail));
            }
        }

        // Without the projects the rest is not read at all.
        if (report.Parts.Any(p => p is { Name: ProjectsPart, State: PartState.Unknown }))
        {
            parts.AddRange(before.Where(b => !parts.Exists(p => p.Name == b.Name)));
        }

        return new(at, report.UserName, IsRefused: false, parts);
    }

    private string? DetailOf(KeptPart part, KeptCheck check) => part.At == check.At || IsLastCheck
        ? part.Detail
        : string.Join(' ', new[] { part.Detail, $"Not known now. This is from {Trouble.Clock(part.At, _app.Environment.Time)}." }.OfType<string>());

    private WriteLine Written((string Line, string Name, string One) write)
    {
        var last = _app.Settings.Shown?.AboutToken?.Writes.FirstOrDefault(w => w.Line == write.Line);
        if (last is null)
        {
            return new(write.Name, WriteState.NotTried, "Not tried with this token");
        }

        var day = TimeZoneInfo.ConvertTime(last.At, _app.Environment.Time.LocalTimeZone).ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
        return last.Worked ? new(write.Name, WriteState.Worked, $"Worked {day}") : new(write.Name, WriteState.Refused, $"Refused {day}, for one {write.One}");
    }

    private static CheckBanner NotChecked(Trouble trouble, string organisation) => trouble.Kind switch
    {
        TroubleKind.NoNetwork => new("No network", "The token was not checked, so nothing is known about it now. It stays on the phone.", IsRefusal: false),
        TroubleKind.AskedToWait => new("The token was not checked", trouble.Text, IsRefusal: false),
        TroubleKind.CannotBeRead => new("The token was not checked",
            $"Azure DevOps cannot show the organisation {organisation}: it is gone, or this account may not see it.", IsRefusal: false),
        TroubleKind.TokenRefused or TroubleKind.MissingScope or TroubleKind.Other => new("The token was not checked", $"{trouble.Text} It stays on the phone.", IsRefusal: false),
    };

    internal static IEnumerable<string> WriteLines => _writes.Select(w => w.Line);

    /// <summary>A write went through, or was refused. Any other end says nothing about the token.</summary>
    internal void Note(PhoneWrite write, SendOutcome outcome)
    {
        bool? worked = outcome switch
        {
            SendOutcome.Sent => true,
            SendOutcome.Refused => false,
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.TokenRefused or SendOutcome.MayHaveBeenSent => null,
        };
        if (worked is { } took)
        {
            var kept = new KeptWrite(write.Request.For, _app.Environment.Time.GetUtcNow(), took);
            _app.Set(s => s.WithShown(p => p with
            {
                AboutToken = (p.AboutToken ?? new()) with { Writes = [.. (p.AboutToken?.Writes ?? []).Where(w => w.Line != kept.Line), kept] },
            }));
        }
    }
}
