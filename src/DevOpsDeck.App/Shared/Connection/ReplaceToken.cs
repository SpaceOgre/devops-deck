using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>The "Replace the token" dialog while it is open (<see cref="Current"/>); the window draws it.</summary>
public sealed partial class ReplaceTokenPrompt(
    ConnectionService connection, ActionPipeline actions, Func<Uri, Task<bool>> openLink, Func<string, Task> clearPictures,
    IReadOnlyList<IUnsentDraft> drafts, IAppLog log) : ObservableObject
{
    /// <summary>The dialog shown, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial ReplaceTokenViewModel? Current { get; private set; }

    public bool IsOpen => Current is not null;

    /// <summary>Opens the dialog for the current connection; true once the token was replaced, false when it was closed.</summary>
    public async Task<bool> AskAsync()
    {
        if (IsOpen || connection.Primary is not { } current)
        {
            return false;
        }

        using var dialog = new ReplaceTokenViewModel(connection, current, actions, openLink, clearPictures, drafts, log);
        Current = dialog;
        try
        {
            return await dialog.Completed;
        }
        finally
        {
            Current = null;
        }
    }

    /// <summary>Closes the dialog without replacing anything (another connection).</summary>
    public void Close() => Current?.Cancel();
}

/// <summary>
/// Replaces the current organisation's token. The new one is checked first, by itself: Azure DevOps accepts it, and it
/// can see the first project. Only then is the old one overwritten. A token of another person, or one that cannot see
/// another of the projects, is said so and needs a second press; another person's stored lists, which are the first
/// person's, are then read again. Closed before that, nothing changed. The token is in its field only: never in a
/// message, a log or this class after it was used. The log gets one line for each press: times and how it ended.
/// </summary>
public sealed partial class ReplaceTokenViewModel : ObservableObject, IDisposable
{
    private const string TokenChanged = "token changed";

    private readonly ConnectionService _connection;
    private readonly ActiveConnection _current;
    private readonly ActionPipeline _actions;
    private readonly Func<string, Task> _clearPictures;
    private readonly IReadOnlyList<IUnsentDraft> _drafts;
    private readonly TaskCompletionSource<bool> _completed = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly IAppLog _log;

    // What the notice asked about: a second press saves the token of this person.
    private (Guid Id, string Name, bool IsOtherPerson)? _confirmed;
    private bool _saving;

    public ReplaceTokenViewModel(
        ConnectionService connection, ActiveConnection current, ActionPipeline actions, Func<Uri, Task<bool>> openLink, Func<string, Task> clearPictures,
        IReadOnlyList<IUnsentDraft> drafts, IAppLog log)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _clearPictures = clearPictures ?? throw new ArgumentNullException(nameof(clearPictures));
        _drafts = drafts ?? throw new ArgumentNullException(nameof(drafts));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Guide = new TokenGuide(() => _current.Organization, actions, openLink);
    }

    /// <summary>What to tick, and the link to the page where a token is made.</summary>
    public TokenGuide Guide { get; }

    /// <summary>Where the token is kept.</summary>
    public string Consequence => TokenGuide.KeptIn(_connection.SecretStoreDescription);

    /// <summary>The new token as typed (masked in the view). Emptied once used, or when the dialog closes.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial string Token { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial bool IsChecking { get; private set; }

    /// <summary>Why the new token cannot be used, or null. The old one is still in use.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>
    /// What to know before the new token is used, asking for a second press: it is another person's (whose, and what then
    /// happens), or it cannot see one of the other projects; null otherwise.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryText))]
    public partial string? Notice { get; private set; }

    public string PrimaryText => Notice is null ? "Check and replace" : "Replace it anyway";

    internal Task<bool> Completed => _completed.Task;

    /// <summary>Completes once the check started last has ended (tests, screenshots).</summary>
    public Task WhenIdleAsync() => CheckCommand.ExecutionTask ?? Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        var token = Token.Trim();
        Error = null;

        // What the log says of this press: the times and a fixed word, never a name, an address or the token.
        List<string> times = [];
        var ending = "failed";
        try
        {
            ending = _confirmed is { } confirmed
                ? await SaveAsync(token, confirmed.Id, confirmed.Name, confirmed.IsOtherPerson, times)
                : await CheckThenSaveAsync(token, times);
        }
        finally
        {
            _log.Info("connection", $"Replace the token: {string.Concat(times.Select(t => $"{t}, "))}{ending}.");
        }
    }

    private async Task<string> CheckThenSaveAsync(string token, List<string> times)
    {
        var closed = _closed.Token;
        IsChecking = true;
        try
        {
            var core = new CoreClient(_connection.CreateHttp(_current.Organization, token));
            var (me, projects) = await AskBothAsync(core, times, closed);
            if (closed.IsCancellationRequested)
            {
                return "cancelled";
            }

            // Changed while it was asked about: what was answered says nothing of what is in the box now.
            if (Token.Trim() != token)
            {
                return TokenChanged;
            }

            bool Sees(ActiveConnection project) =>
                projects.Any(p => project.ProjectId == Guid.Empty ? p.Name == project.Project : p.Id == project.ProjectId);

            if (!Sees(_current))
            {
                Error = $"This token cannot see {_current.Project}. The old token is still in use.";
                return "project not seen";
            }

            var name = me.DisplayName ?? me.UniqueName ?? "someone else";
            // By id; a connection saved without one goes by the name.
            var isOtherPerson = _current.UserId is { } before ? before != me.Id : _connection.SignedInAs is { } was && was != name;
            List<string> notice = [];
            if (isOtherPerson)
            {
                notice.Add($"This is {name}'s token, and you are signed in as {_connection.SignedInAs ?? "someone else"}. "
                    + $"With it the app works as {name}: the stored lists are removed and read again, and pipeline runs you hid show again."
                    + (TypedHere() is { Any: true } typed ? $" Your {typed.Noun} {typed.Is} dropped ({typed.Unsent}); Cancel keeps {typed.It}." : string.Empty));
            }

            string[] unseen = [.. _connection.Projects.Where(p => p.Key != _current.Key && !Sees(p)).Select(p => p.Project)];
            if (unseen.Length > 0)
            {
                notice.Add($"This token cannot see {WordText.Join(unseen)}. {(unseen.Length == 1 ? "Its" : "Their")} lists will not load until a token can.");
            }

            if (notice.Count > 0)
            {
                _confirmed = (me.Id, name, isOtherPerson);
                Notice = string.Join(" ", notice);
                return "asked to confirm";
            }

            return await SaveAsync(token, me.Id, name, isOtherPerson: false, times);
        }
        catch (AdoApiException) when (Token.Trim() != token)
        {
            return TokenChanged;
        }
        catch (AdoApiException ex)
        {
            Error = $"{ConnectionErrors.Describe(ex)} The old token is still in use.";
            return "failed";
        }
        catch (OperationCanceledException) when (closed.IsCancellationRequested)
        {
            // Closed while it was checked: nothing was replaced.
            return "cancelled";
        }
        finally
        {
            IsChecking = false;
        }
    }

    // Both at once. The one that fails stops the other, and both have ended on return. Of two failures the first
    // request's is told (a task that failed comes before one that was stopped).
    private static async Task<(ConnectionIdentity Me, IReadOnlyList<ConnectOption> Projects)> AskBothAsync(
        CoreClient core, List<string> times, CancellationToken closed)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(closed);

        async Task<T> TimedAsync<T>(Func<CancellationToken, Task<T>> ask, Action<string> took)
        {
            var from = Stopwatch.GetTimestamp();
            var how = string.Empty;
            try
            {
                return await ask(stop.Token);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                how = " (stopped)";
                throw;
            }
            catch
            {
                how = " (failed)";
                await stop.CancelAsync();
                throw;
            }
            finally
            {
                took(Milliseconds(from) + how);
            }
        }

        var (whoTook, listTook) = (string.Empty, string.Empty);
        var who = TimedAsync(core.GetConnectionDataAsync, t => whoTook = t);
        var list = TimedAsync(stopped => ConnectionSwitcher.ListProjectsAsync(core, stopped), t => listTook = t);
        try
        {
            await Task.WhenAll(who, list);
        }
        finally
        {
            times.Add($"connectionData {whoTook}");
            times.Add($"projects {listTook}");
        }

        return ((await who).AuthenticatedUser, await list);
    }

    private static string Milliseconds(long from) =>
        string.Create(CultureInfo.InvariantCulture, $"{(long)Stopwatch.GetElapsedTime(from).TotalMilliseconds} ms");

    [RelayCommand]
    public void Cancel()
    {
        if (!_saving)
        {
            _closed.Cancel();
            Close(false);
        }
    }

    public void Dispose()
    {
        Token = string.Empty;
        _confirmed = null;
        _closed.Dispose();
    }

    partial void OnTokenChanged(string value)
    {
        Error = null;
        (_confirmed, Notice) = (null, null);
    }

    // What the person signed in now typed and did not send: never the next person's.
    private UnsentDrafts TypedHere() => UnsentDrafts.Of(_drafts.Where(d => d.IsPersonal));

    private bool CanCheck() => !IsChecking && !string.IsNullOrWhiteSpace(Token);

    // How it ended, as the log's word.
    private async Task<string> SaveAsync(string token, Guid userId, string name, bool isOtherPerson, List<string> times)
    {
        if (!ReferenceEquals(_current, _connection.Primary))
        {
            Cancel();
            return "cancelled";
        }

        // From here it is replaced: the window closes the dialog when the connection changes, which must not count as Cancel.
        _saving = true;
        var from = Stopwatch.GetTimestamp();
        try
        {
            await _connection.SaveAsync(
                _current.Organization, token, _current.Project, _current.ProjectId, _current.Team, _current.TeamId,
                name, userId, _current.Profile, _connection.ProfileDocument);
            if (isOtherPerson)
            {
                // Only now: a save that failed leaves them.
                TypedHere().Discard();
            }

            if (isOtherPerson && !await ClearListsAsync())
            {
                _actions.ReportFailure($"The token is replaced and you are signed in as {name}, but the stored lists could not be removed. Clear stored lists tries again.");
                Close(true);
                return "replaced, lists kept";
            }

            if (isOtherPerson)
            {
                // Who the picture of the signed-in user is read by comes with the next check.
                _ = _connection.VerifyAsync();
            }
        }
        catch (SecretStoreException ex)
        {
            _saving = false;
            Error = ex.Message;
            return "not saved";
        }
        finally
        {
            times.Add($"save {Milliseconds(from)}");
        }

        _actions.ReportSuccess(isOtherPerson ? $"The token is replaced. You are signed in as {name}." : "The token is replaced.");
        Close(true);
        return "replaced";
    }

    private async Task<bool> ClearListsAsync()
    {
        try
        {
            await _connection.ClearCachedDataAsync(_clearPictures);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The token is saved: the dialog must not stay as if it were not.
            return false;
        }
    }

    private void Close(bool replaced)
    {
        Token = string.Empty;
        if (replaced)
        {
            // What the new token can do, once, by itself.
            _connection.TokenAccess.StartCheck();
        }

        _completed.TrySetResult(replaced);
    }
}

/// <summary>What a token needs, for the places that ask for one: the scopes to tick, the optional ones on demand, and the page to make it on.</summary>
public sealed partial class TokenGuide(Func<AdoOrganization?> organization, ActionPipeline actions, Func<Uri, Task<bool>> openLink) : ObservableObject
{
    /// <summary>What a token is, and where it is kept.</summary>
    public static string KeptIn(string store) => $"It lets the app work as you. It is kept in {store}, never in a file.";

    public IReadOnlyList<TokenScope> Needed { get; } = [.. TokenScopes.All.Where(s => !s.IsOptional)];

    public IReadOnlyList<TokenScope> Optional { get; } = [.. TokenScopes.All.Where(s => s.IsOptional)];

    public string OptionalText => ShowsOptional ? "Hide the optional ones" : $"{Optional.Count} more are optional: what they give you";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OptionalText))]
    public partial bool ShowsOptional { get; private set; }

    [RelayCommand]
    public void ToggleOptional() => ShowsOptional = !ShowsOptional;

    /// <summary>The user's own tokens page, opened only by this press.</summary>
    [RelayCommand]
    private async Task CreateInBrowserAsync()
    {
        if (organization() is { } its)
        {
            await actions.RunAsync(OpenTokensPage.Create(its, openLink));
        }
    }
}
