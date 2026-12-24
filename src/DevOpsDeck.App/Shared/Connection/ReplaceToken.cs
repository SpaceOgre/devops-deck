using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>The "Replace the token" dialog while it is open (<see cref="Current"/>); the window draws it.</summary>
public sealed partial class ReplaceTokenPrompt(
    ConnectionService connection, ActionPipeline actions, Func<Uri, Task<bool>> openLink, Func<string, Task> clearPictures,
    IReadOnlyList<IUnsentDraft> drafts) : ObservableObject
{
    /// <summary>The dialog shown, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial ReplaceTokenViewModel? Current { get; private set; }

    public bool IsOpen => Current is not null;

    /// <summary>Opens the dialog for the current connection; true once the token was replaced, false when it was closed.</summary>
    public async Task<bool> AskAsync()
    {
        if (IsOpen || connection.Current is not { } current)
        {
            return false;
        }

        using var dialog = new ReplaceTokenViewModel(connection, current, actions, openLink, clearPictures, drafts);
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
/// can see the current project. Only then is the old one overwritten. A token of another person is said so and needs a
/// second press; the stored lists, which are the first person's, are then read again. Closed before that, nothing
/// changed. The token is in its field only: never in a message, a log or this class after it was used.
/// </summary>
public sealed partial class ReplaceTokenViewModel : ObservableObject, IDisposable
{
    private readonly ConnectionService _connection;
    private readonly ActiveConnection _current;
    private readonly ActionPipeline _actions;
    private readonly Func<string, Task> _clearPictures;
    private readonly IReadOnlyList<IUnsentDraft> _drafts;
    private readonly TaskCompletionSource<bool> _completed = new();
    private readonly CancellationTokenSource _closed = new();
    private (Guid Id, string Name)? _otherPerson;
    private bool _saving;

    public ReplaceTokenViewModel(
        ConnectionService connection, ActiveConnection current, ActionPipeline actions, Func<Uri, Task<bool>> openLink, Func<string, Task> clearPictures,
        IReadOnlyList<IUnsentDraft> drafts)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _clearPictures = clearPictures ?? throw new ArgumentNullException(nameof(clearPictures));
        _drafts = drafts ?? throw new ArgumentNullException(nameof(drafts));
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

    /// <summary>The new token is another person's: whose, and what then happens; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryText))]
    public partial string? OtherPerson { get; private set; }

    public string PrimaryText => OtherPerson is null ? "Check and replace" : "Replace it anyway";

    internal Task<bool> Completed => _completed.Task;

    /// <summary>Completes once the check started last has ended (tests, screenshots).</summary>
    public Task WhenIdleAsync() => CheckCommand.ExecutionTask ?? Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        var token = Token.Trim();
        Error = null;
        if (_otherPerson is { } other)
        {
            await SaveAsync(token, other.Id, other.Name, isOtherPerson: true);
            return;
        }

        var closed = _closed.Token;
        IsChecking = true;
        try
        {
            var core = new CoreClient(_connection.CreateHttp(_current.Organization, token));
            var me = (await core.GetConnectionDataAsync(closed)).AuthenticatedUser;
            var projects = await ConnectionSwitcher.ListProjectsAsync(core, closed);
            if (closed.IsCancellationRequested)
            {
                return;
            }

            if (!projects.Any(p => _current.ProjectId == Guid.Empty ? p.Name == _current.Project : p.Id == _current.ProjectId))
            {
                Error = $"This token cannot see {_current.Project}. The old token is still in use.";
                return;
            }

            var name = me.DisplayName ?? me.UniqueName ?? "someone else";
            // By id; a connection saved without one goes by the name.
            if (_current.UserId is { } before ? before != me.Id : _connection.SignedInAs is { } was && was != name)
            {
                _otherPerson = (me.Id, name);
                OtherPerson = $"This is {name}'s token, and you are signed in as {_connection.SignedInAs ?? "someone else"}. "
                    + $"With it the app works as {name}: the stored lists are removed and read again, and pipeline runs you hid show again."
                    + (TypedHere() is { Any: true } typed ? $" Your {typed.Noun} {typed.Is} dropped ({typed.Unsent}); Cancel keeps {typed.It}." : string.Empty);
                return;
            }

            await SaveAsync(token, me.Id, name, isOtherPerson: false);
        }
        catch (AdoApiException ex)
        {
            Error = $"{ConnectionErrors.Describe(ex)} The old token is still in use.";
        }
        catch (OperationCanceledException) when (closed.IsCancellationRequested)
        {
            // Closed while it was checked: nothing was replaced.
        }
        finally
        {
            IsChecking = false;
        }
    }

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
        _otherPerson = null;
        _closed.Dispose();
    }

    partial void OnTokenChanged(string value)
    {
        Error = null;
        (_otherPerson, OtherPerson) = (null, null);
    }

    // What the person signed in now typed and did not send: never the next person's.
    private UnsentDrafts TypedHere() => UnsentDrafts.Of(_drafts.Where(d => d.IsPersonal));

    private bool CanCheck() => !IsChecking && !string.IsNullOrWhiteSpace(Token);

    private async Task SaveAsync(string token, Guid userId, string name, bool isOtherPerson)
    {
        if (!ReferenceEquals(_current, _connection.Current))
        {
            Cancel();
            return;
        }

        // From here it is replaced: the window closes the dialog when the connection changes, which must not count as Cancel.
        _saving = true;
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
                return;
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
            return;
        }

        _actions.ReportSuccess(isOtherPerson ? $"The token is replaced. You are signed in as {name}." : "The token is replaced.");
        Close(true);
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
