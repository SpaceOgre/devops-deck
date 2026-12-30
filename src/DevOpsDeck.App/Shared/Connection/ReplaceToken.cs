using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>What the dialog changes about how the person is signed in.</summary>
public enum SignInChange
{
    /// <summary>Another access token in place of the one there is.</summary>
    ReplaceToken,

    /// <summary>The Azure CLI in place of the access token, which is then removed.</summary>
    ToAzureCli,

    /// <summary>An access token in place of the Azure CLI.</summary>
    ToToken,
}

/// <summary>
/// The "Replace the token" dialog, which also changes the way to sign in, while it is open (<see cref="Current"/>); the window
/// draws it.
/// </summary>
public sealed partial class ReplaceTokenPrompt(
    ConnectionService connection, ActionPipeline actions, Func<Uri, Task<bool>> openLink, Func<string, Task> clearPictures,
    IReadOnlyList<IUnsentDraft> drafts, IAppLog log) : ObservableObject
{
    /// <summary>The dialog shown, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial ReplaceTokenViewModel? Current { get; private set; }

    public bool IsOpen => Current is not null;

    /// <summary>Opens the dialog for the current connection; true once the change was made, false when it was closed.</summary>
    public async Task<bool> AskAsync(SignInChange change = SignInChange.ReplaceToken)
    {
        if (IsOpen || connection.Primary is not { } current)
        {
            return false;
        }

        using var dialog = new ReplaceTokenViewModel(change, connection, current, actions, openLink, clearPictures, drafts, log);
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
/// Changing between a token and the Azure CLI goes the same way (<see cref="SignInChange"/>).
/// </summary>
public sealed partial class ReplaceTokenViewModel : ObservableObject, IDisposable
{
    private const string TokenChanged = "token changed";

    private readonly SignInChange _change;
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

    // The check on its way: a later one takes over.
    private CancellationTokenSource? _checking;

    // The Azure CLI's sign-in that was checked, until the connection has it.
    private AzureCliCredential? _checked;

    public ReplaceTokenViewModel(
        SignInChange change, ConnectionService connection, ActiveConnection current, ActionPipeline actions, Func<Uri, Task<bool>> openLink, Func<string, Task> clearPictures,
        IReadOnlyList<IUnsentDraft> drafts, IAppLog log)
    {
        _change = change;
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _clearPictures = clearPictures ?? throw new ArgumentNullException(nameof(clearPictures));
        _drafts = drafts ?? throw new ArgumentNullException(nameof(drafts));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Guide = new TokenGuide(() => _current.Organization, actions, openLink);
        Cli = new AzureCliWay(connection.AzureCli, actions, openLink, CheckAfterWindowAsync) { Organization = current.Organization.Name };
        Cli.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(PrimaryText));
            OnPropertyChanged(nameof(StillInUseNote));
        };
    }

    public string Title => _change switch
    {
        SignInChange.ReplaceToken => "Replace the token",
        SignInChange.ToAzureCli => "Sign in with the Azure CLI instead",
        SignInChange.ToToken => "Sign in with an access token instead",
    };

    /// <summary>Whether the new way is the Azure CLI, so there is no token to type.</summary>
    public bool UsesAzureCli => _change == SignInChange.ToAzureCli;

    public bool UsesToken => !UsesAzureCli;

    /// <summary>What the Azure CLI's half shows.</summary>
    public AzureCliWay Cli { get; }

    /// <summary>What to tick, and the link to the page where a token is made.</summary>
    public TokenGuide Guide { get; }

    /// <summary>Where the token is kept, and what goes and stays when the way changes.</summary>
    public string Consequence => _change switch
    {
        SignInChange.ReplaceToken => TokenGuide.KeptIn(_connection.SecretStoreDescription),
        SignInChange.ToAzureCli => $"Once it has worked, your access token is removed from {_connection.SecretStoreDescription}. {Stays} In Azure DevOps the token still exists: revoke it there if you no longer need it.",
        SignInChange.ToToken => $"{TokenGuide.KeptIn(_connection.SecretStoreDescription)} Once it has worked, the app no longer uses the Azure CLI, which stays signed in. {Stays}",
    };

    private const string Stays = "Your projects, teams, lists and drafts stay.";

    /// <summary>The new token as typed (masked in the view). Emptied once used, or when the dialog closes.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial string Token { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial bool IsChecking { get; private set; }

    /// <summary>Why the new sign-in cannot be used, or null. The old one is still in use.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>
    /// What to know before the new token is used, asking for a second press: it is another person's (whose, and what then
    /// happens), or it cannot see one of the other projects; null otherwise.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryText))]
    public partial string? Notice { get; private set; }

    public string PrimaryText => _change == SignInChange.ReplaceToken
        ? Notice is null ? "Check and replace" : "Replace it anyway"
        : Notice is not null ? "Change it anyway" : Cli.HasProblem ? "Check again" : "Check and change";

    private string StillInUse => _change == SignInChange.ToToken ? "The Azure CLI is still in use." : UsesAzureCli ? "Your access token is still in use." : "The old token is still in use.";

    /// <summary>Beside what is wrong with the Azure CLI: that nothing has changed yet; null while nothing is.</summary>
    public string? StillInUseNote => UsesAzureCli && Cli.HasProblem ? StillInUse : null;

    internal Task<bool> Completed => _completed.Task;

    /// <summary>Completes once the check started last has ended (tests, screenshots).</summary>
    public Task WhenIdleAsync() => CheckCommand.ExecutionTask ?? Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        if (_saving || _completed.Task.IsCompleted)
        {
            return;
        }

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
            _log.Info("connection", $"{(_change == SignInChange.ReplaceToken ? "Replace the token" : "Change the sign-in")}: {string.Concat(times.Select(t => $"{t}, "))}{ending}.");
        }
    }

    // The window in which the person signed in has closed. That says yes to nothing: what a notice asked is asked again.
    private Task CheckAfterWindowAsync()
    {
        (_confirmed, Notice) = (null, null);
        return CheckCommand.ExecuteAsync(null);
    }

    private async Task<string> CheckThenSaveAsync(string token, List<string> times)
    {
        _checking?.Cancel();
        using var checking = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        _checking = checking;
        var closed = checking.Token;
        IsChecking = true;
        try
        {
            if (await TransportAsync(token, closed) is not { } http)
            {
                return closed.IsCancellationRequested ? "cancelled" : "failed";
            }

            var core = new CoreClient(http);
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
                Error = $"{(UsesAzureCli ? "Your account in the Azure CLI" : "This token")} cannot see {_current.Project}. {StillInUse}";
                return "project not seen";
            }

            var name = me.DisplayName ?? me.UniqueName ?? "someone else";
            // By id; a connection saved without one goes by the name.
            var isOtherPerson = _current.UserId is { } before ? before != me.Id : _connection.SignedInAs is { } was && was != name;
            List<string> notice = [];
            if (isOtherPerson)
            {
                notice.Add((UsesAzureCli ? $"The Azure CLI is signed in as {name}" : $"This is {name}'s token")
                    + $", and you are signed in as {_connection.SignedInAs ?? "someone else"}. With it the app works as {name}: the stored lists are removed and read again, and pipeline runs you hid show again."
                    + (TypedHere() is { Any: true } typed ? $" Your {typed.Noun} {typed.Is} dropped ({typed.Unsent}); Cancel keeps {typed.It}." : string.Empty));
            }

            string[] unseen = [.. _connection.Projects.Where(p => p.Key != _current.Key && !Sees(p)).Select(p => p.Project)];
            if (unseen.Length > 0)
            {
                notice.Add($"{(UsesAzureCli ? "Your account in the Azure CLI" : "This token")} cannot see {WordText.Join(unseen)}. {(unseen.Length == 1 ? "Its" : "Their")} lists will not load until {(UsesAzureCli ? "it" : "a token")} can.");
            }

            if (notice.Count > 0)
            {
                _confirmed = (me.Id, name, isOtherPerson);
                Notice = string.Join(" ", notice);
                return "asked to confirm";
            }

            return await SaveAsync(token, me.Id, name, isOtherPerson: false, times);
        }
        catch (AdoApiException) when (closed.IsCancellationRequested)
        {
            return "cancelled";
        }
        catch (AdoApiException) when (Token.Trim() != token)
        {
            return TokenChanged;
        }
        catch (AdoApiException ex)
        {
            // The connection has its address already: there is none to check here.
            var why = ex.Kind == AdoErrorKind.NotFound
                ? $"{_current.Organization.Name} was not found: it may have been renamed or removed, or {(UsesAzureCli ? "your account" : "this token")} cannot see it."
                : ConnectionErrors.Describe(ex);
            Error = $"{why} {StillInUse}";
            return "failed";
        }
        catch (OperationCanceledException) when (closed.IsCancellationRequested)
        {
            // Closed while it was checked, or checked again since: nothing was replaced.
            return "cancelled";
        }
        finally
        {
            if (_checking == checking)
            {
                _checking = null;
                IsChecking = false;
            }
        }
    }

    // What the new way's requests go through, or null when the Azure CLI gave no token: then its half says why.
    private async Task<AdoHttp?> TransportAsync(string token, CancellationToken closed)
    {
        if (!UsesAzureCli)
        {
            return _connection.CreateHttp(_current.Organization, token);
        }

        DropChecked();
        switch (await _connection.AzureCli.TryAsync(_current.Organization, closed))
        {
            case AzureCliCredential credential when closed.IsCancellationRequested:
                credential.Dispose();
                return null;
            case AzureCliCredential credential:
                Cli.StopWaiting();
                Cli.Show(null);
                _checked = credential;
                return _connection.AzureCli.CreateHttp(_current.Organization, credential);
            case AzureCliProblem when closed.IsCancellationRequested:
                return null;
            case AzureCliProblem problem:
                Cli.Show(problem);
                return null;
            default:
                throw new UnreachableException();
        }
    }

    private void DropChecked()
    {
        _checked?.Dispose();
        _checked = null;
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
            Cli.StopWaiting();
            Close(false);
        }
    }

    public void Dispose()
    {
        Token = string.Empty;
        _confirmed = null;
        DropChecked();
        Cli.Dispose();
        _closed.Dispose();
    }

    partial void OnTokenChanged(string value)
    {
        Error = null;
        (_confirmed, Notice) = (null, null);
    }

    // What the person signed in now typed and did not send: never the next person's.
    private UnsentDrafts TypedHere() => UnsentDrafts.Of(_drafts.Where(d => d.IsPersonal));

    private bool CanCheck() => !IsChecking && (UsesAzureCli || !string.IsNullOrWhiteSpace(Token));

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
        var cli = _checked;
        _checked = null;
        string? left;
        try
        {
            left = await _connection.SaveAsync(
                _current.Organization, token, _current.Project, _current.ProjectId, _current.Team, _current.TeamId,
                name, userId, _current.Profile, _connection.ProfileDocument, azureCli: cli);
            if (isOtherPerson)
            {
                // Only now: a save that failed leaves them.
                TypedHere().Discard();
            }

            if (isOtherPerson && !await ClearListsAsync())
            {
                _actions.ReportFailure($"{Done} and you are signed in as {name}, but the stored lists could not be removed. Clear stored lists tries again.");
                Close(true);
                return "replaced, lists kept";
            }

            if (isOtherPerson)
            {
                // Who the picture of the signed-in user is read by comes with the next check.
                _ = _connection.VerifyAsync();
            }
        }
        catch (Exception ex) when (ex is SecretStoreException or IOException or UnauthorizedAccessException)
        {
            _saving = false;
            _checked = cli;
            Error = $"{(ex is SecretStoreException ? ex.Message : $"The change could not be saved: {ex.Message}")} {StillInUse}";
            return "not saved";
        }
        finally
        {
            times.Add($"save {Milliseconds(from)}");
        }

        if (left is not null)
        {
            _actions.ReportFailure(left);
        }
        else
        {
            _actions.ReportSuccess(isOtherPerson ? $"{Done}. You are signed in as {name}." : $"{Done}.");
        }

        Close(true);
        return "replaced";
    }

    private string Done => _change switch
    {
        SignInChange.ReplaceToken => "The token is replaced",
        SignInChange.ToAzureCli => "The app now uses the Azure CLI, and the access token is removed",
        SignInChange.ToToken => "The app now uses the access token",
    };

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
