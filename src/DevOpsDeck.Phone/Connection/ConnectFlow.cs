using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Connection;

public enum ConnectStep
{
    Address,
    Token,
    Ready,
}

/// <summary>What the person chooses with the token the phone has.</summary>
public enum ProjectChoice
{
    /// <summary>One more project, that the phone does not have.</summary>
    Add,

    /// <summary>Another team of one it has.</summary>
    Team,
}

/// <summary>
/// Connecting in three steps: the organisation's address, a token and what it gives, project and team. Also a new token
/// for the same connection (starts at the token) and one more project or another team (starts at the end, with the token the phone has).
/// The token is here between "Check it" and the end only, in memory; nothing of these steps is ever saved.
/// </summary>
public sealed class ConnectFlow : IDisposable
{
    private readonly PhoneApp _app;
    private readonly PhoneConnection? _before;
    private readonly ConnectStep _first;
    private AdoOrganization? _organisation;
    private string? _linkedProject;
    private string? _token;
    private TokenCheck? _check;
    private CancellationTokenSource? _running;

    private ConnectFlow(PhoneApp app, ConnectStep first, PhoneConnection? before)
    {
        _app = app;
        _before = before;
        _first = Step = first;
        if (before is not null)
        {
            Address = before.Organisation;
            _ = AdoOrganization.TryParse(before.Organisation, out _organisation, out _);
        }
    }

    public event Action? Changed;

    public ConnectStep Step { get; private set; }

    /// <summary>The organisation's address as it was typed, or read from a link.</summary>
    public string Address { get; private set; } = string.Empty;

    /// <summary>What is wrong with the address, or null.</summary>
    public string? AddressProblem { get; private set; }

    /// <summary>The organisation's name.</summary>
    public string? Organisation => _organisation?.Name;

    /// <summary>There is no connection yet.</summary>
    public bool IsFirst => _before is null;

    /// <summary>The token replaces one, so its settings stay.</summary>
    public bool IsNewToken => _before is not null && _first == ConnectStep.Token;

    /// <summary>With the token the phone has: what is chosen. Null while a token is given.</summary>
    public ProjectChoice? Choice { get; private init; }

    /// <summary>The projects to choose from: of what the token sees, those that can be shown when this is done.</summary>
    public IReadOnlyList<Choice> Offered
    {
        get
        {
            var all = Report?.Projects ?? [];
            var here = _app.Settings.Projects.Select(p => p.Connection.ProjectId).ToHashSet();
            return Choice switch
            {
                ProjectChoice.Add => [.. all.Where(p => !here.Contains(p.Id))],
                ProjectChoice.Team => [.. all.Where(p => p.Id == _before!.ProjectId)],

                // A new token: with no room for one more, one of those that are there.
                null => _before is null || here.Count < ProjectLimit.Most ? all : [.. all.Where(p => here.Contains(p.Id))],
            };
        }
    }

    /// <summary>Why the person is here when they did not ask to be, or what they must know first; else null.</summary>
    public string? Reason { get; private init; }

    /// <summary>Something is being asked of Azure DevOps.</summary>
    public bool IsChecking { get; private set; }

    /// <summary>Why the token cannot be used, or null.</summary>
    public Trouble? Trouble { get; private set; }

    /// <summary>What the token gives; null until it was checked.</summary>
    public TokenReport? Report { get; private set; }

    public bool CanFinish => !IsChecking && _token is not null && Report is { Project: not null, Team: not null };

    /// <summary>There is a step before this one, or a connection to go back to.</summary>
    public bool CanGoBack => Step > _first || _before is not null && Reason is null;

    /// <summary>The page of the organisation where tokens are made, for the browser.</summary>
    public Uri? TokenPage => TokenPageOf(_organisation);

    /// <summary>The same for an organisation as it is stored; null when there is none.</summary>
    internal static Uri? TokenPageOf(string? organisation) => AdoOrganization.TryParse(organisation, out var parsed, out _) ? TokenPageOf(parsed) : null;

    private static Uri? TokenPageOf(AdoOrganization? organisation) => organisation is null ? null : new Uri(organisation.BaseUri, "_usersSettings/tokens");

    internal static ConnectFlow New(PhoneApp app, string? reason = null) => new(app, ConnectStep.Address, null) { Reason = reason };

    internal static ConnectFlow NewToken(PhoneApp app, PhoneConnection connection, string? reason = null) => new(app, ConnectStep.Token, connection) { Reason = reason };

    internal static ConnectFlow Another(PhoneApp app, PhoneConnection connection, string token, ProjectChoice choice)
    {
        var flow = new ConnectFlow(app, ConnectStep.Ready, connection) { Choice = choice };
        _ = flow.CheckAsync(token);
        return flow;
    }

    /// <summary>From the address, or any link of the organisation, to the token.</summary>
    public void UseAddress(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!AdoOrganization.TryParse(text, out var organisation, out var problem))
        {
            (Address, AddressProblem) = (text, problem);
        }
        else
        {
            _organisation = organisation;
            _linkedProject = ProjectIn(text, organisation);
            (Address, AddressProblem, Trouble) = (organisation.BaseUri.AbsoluteUri.TrimEnd('/'), null, null);
            Step = ConnectStep.Token;
        }

        Changed?.Invoke();
    }

    /// <summary>Asks Azure DevOps what <paramref name="token"/> gives, and goes on when it is accepted.</summary>
    public async Task CheckAsync(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (_organisation is null || IsChecking)
        {
            return;
        }

        var given = token.Trim();
        if (given.Length == 0)
        {
            Trouble = new Trouble(TroubleKind.TokenRefused, "Paste the token first.");
            Changed?.Invoke();
            return;
        }

        Forget();
        (IsChecking, Trouble) = (true, null);
        Changed?.Invoke();
        var check = new TokenCheck(_organisation, given, _app.Environment.Network(), _app.Environment.Time);
        var running = _running = new CancellationTokenSource();
        try
        {
            var report = await check.RunAsync(_before?.ProjectId.ToString("D") ?? _linkedProject, _before?.TeamId, _app.Environment.Time, running.Token);
            if (!running.IsCancellationRequested)
            {
                (_check, _token, Report, Step) = (check, given, report, ConnectStep.Ready);
                check = null;
                if (report.Project is { } known && !Offered.Contains(known))
                {
                    // The check asked about one the phone has: it is not one to choose.
                    Report = report with { Project = null, Teams = [], Team = null };
                }
            }
        }
        catch (TokenRefusedException ex)
        {
            Trouble = running.IsCancellationRequested ? null : ex.Trouble;
        }
        catch (OperationCanceledException)
        {
            // Went back, or away.
        }
#pragma warning disable CA1031 // Whatever happens is a line on the screen, never a button that does nothing.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Trouble = running.IsCancellationRequested ? null : Trouble.Of(ex, new ReadSubject("what this token gives", "Project and Team: Read"), _app.Environment.Time);
        }
        finally
        {
            check?.Dispose();
            if (ReferenceEquals(_running, running))
            {
                IsChecking = false;
            }

            Changed?.Invoke();
        }

        if (Choice == ProjectChoice.Add && Offered is [var only] && Report is { Project: null })
        {
            await ChooseAsync(only);
        }
    }

    /// <summary>Another project, and so its teams.</summary>
    public async Task ChooseAsync(Choice project)
    {
        if (Report is not { } report || _check is not { } check || IsChecking || project == report.Project)
        {
            return;
        }

        Report = report with { Project = project, Teams = [], Team = null };
        (IsChecking, Trouble) = (true, null);
        Changed?.Invoke();
        var running = _running = new CancellationTokenSource();
        try
        {
            var (teams, mine, refusal) = await check.TeamsAsync(project, running.Token);
            if (!running.IsCancellationRequested)
            {
                Report = Report with { Teams = teams, Team = mine };
                Trouble = refusal is null ? null : TeamsTrouble(refusal, project);
            }
        }
        catch (OperationCanceledException)
        {
            // Went back, or away.
        }
#pragma warning disable CA1031 // As above.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Trouble = running.IsCancellationRequested ? null : TeamsTrouble(ex, project);
        }

        if (ReferenceEquals(_running, running))
        {
            IsChecking = false;
            Changed?.Invoke();
        }
    }

    /// <summary>Asks once more what the token the phone has can be used for.</summary>
    public void Again()
    {
        if (Choice is { } choice && _before is not null)
        {
            _app.Choose(_before, choice);
        }
    }

    public void ChooseTeam(Choice team)
    {
        Report = Report is null ? null : Report with { Team = team };
        Changed?.Invoke();
    }

    /// <summary>Keeps the token and what was chosen, and opens the app.</summary>
    public async Task FinishAsync()
    {
        if (!CanFinish || Report is not { Project: { } project, Team: { } team } report)
        {
            return;
        }

        if (_app.Session is { } session && _before is not null && project.Id != session.Saved.ProjectId && Choice != ProjectChoice.Team && _app.Projects.WaitsFor(session) is { } write)
        {
            Trouble = new Trouble(TroubleKind.Other, PhoneProjects.WaitWords(write));
            Changed?.Invoke();
            return;
        }

        var connection = new PhoneConnection(_organisation!.BaseUri.AbsoluteUri, project.Name, project.Id, team.Name, team.Id, report.UserId, report.UserName);
        try
        {
            if (Choice == ProjectChoice.Team && project.Id != _app.Settings.Connection?.ProjectId)
            {
                _app.SaveBeside(connection);
            }
            else
            {
                await _app.SaveAsync(connection, _token!);
            }
        }
        catch (SecretStoreException ex)
        {
            Trouble = new Trouble(TroubleKind.Other, ex.Message);
            Changed?.Invoke();
        }
#pragma warning disable CA1031 // As above. Its words may name a file: only the app's own are shown.
        catch (Exception)
#pragma warning restore CA1031
        {
            Trouble = new Trouble(TroubleKind.Other, "The app could not keep this on the phone. Its storage may be full. Try again.");
            Changed?.Invoke();
        }
    }

    /// <summary>One step back, or out of here when this was the first.</summary>
    public void Back()
    {
        var step = Step;
        Forget();
        if (step > _first)
        {
            Step = step - 1;
            Trouble = null;
            Changed?.Invoke();
        }
        else if (CanGoBack)
        {
            _app.LeaveConnecting();
        }
    }

    public void Dispose() => Forget();

    private Trouble TeamsTrouble(Exception ex, Choice project) =>
        Trouble.Of(ex, new ReadSubject($"the teams of {project.Name}", "Project and Team: Read"), _app.Environment.Time);

    // The token and what it gave.
    private void Forget()
    {
        _running?.Cancel();
        _running = null;
        _check?.Dispose();
        (_check, _token, Report, IsChecking) = (null, null, null, false);
    }

    // The part after the organisation, unless it is one of Azure DevOps' own (_apis, _usersSettings).
    private static string? ProjectIn(string text, AdoOrganization organisation)
    {
        var link = text.Trim();
        return Uri.TryCreate(link.Contains("://", StringComparison.Ordinal) ? link : "https://" + link, UriKind.Absolute, out var uri)
            && uri.AbsolutePath.Length > organisation.BaseUri.AbsolutePath.Length
            && uri.AbsolutePath[organisation.BaseUri.AbsolutePath.Length..].Split('/')[0] is { Length: > 0 } first && !first.StartsWith('_')
                ? Uri.UnescapeDataString(first)
                : null;
    }
}
