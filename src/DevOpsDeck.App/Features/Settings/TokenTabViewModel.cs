using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// What the token can do, on Settings › Connection: in plain words (<see cref="Abilities"/>), and on demand each scope the app uses (<see cref="TokenScopes"/>), what for, and what the app has seen the token do
/// with it (<see cref="TokenAccess"/>). A check sends one read per scope: by itself after connecting and
/// after a new token, else when "Check" is pressed.
/// </summary>
public sealed partial class TokenTabViewModel : ObservableObject, IDisposable
{
    /// <summary>The <c>--action</c> that presses Check the token.</summary>
    public const string CheckActionName = "token:check";

    /// <summary>The <c>--action</c> that shows each scope.</summary>
    public const string ScopesActionName = "token:scopes";

    private readonly AppServices _services;
    private IReadOnlyList<TokenWrite> _writes = [];
    private Task _loading = Task.CompletedTask;

    public TokenTabViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Rows = [.. TokenScopes.All.Select(s => new TokenScopeRow(s))];
        Abilities =
        [
            Ability(TokenScopes.Code),
            Ability(TokenScopes.Build),
            Ability(TokenScopes.WorkItems),
            Ability(TokenScopes.PipelineResources),
            Ability(TokenScopes.Graph),
            Ability(TokenScopes.Identity),
            Ability(TokenScopes.TestManagement),
            Ability(TokenScopes.Wiki),
            Ability(TokenScopes.VariableGroups),
        ];
        services.Connection.TokenAccess.Changed += OnAccessChanged;
        services.Connection.Changed += OnAccessChanged;
        Reload();
    }

    public IReadOnlyList<TokenScopeRow> Rows { get; }

    /// <summary>What the app can do with the token, one line each, from the same results as <see cref="Rows"/>.</summary>
    public IReadOnlyList<TokenAbility> Abilities { get; }

    /// <summary>The first half of <see cref="Abilities"/>, and the second: they stand in two columns.</summary>
    public IEnumerable<TokenAbility> FirstAbilities => Abilities.Take(Abilities.Count / 2);

    public IEnumerable<TokenAbility> OtherAbilities => Abilities.Skip(Abilities.Count / 2);

    /// <summary>Said once under the lines.</summary>
    public const string WriteNote = "A tick means that reading works. Writing is never tested.";

    /// <summary>Said under the lines while one is refused.</summary>
    public const string RefusedNote =
        "Refused means that the scope is missing, or that your account lacks the permission. \"Add it\" opens your tokens in the browser.";

    /// <summary>Whether a line says that something is refused.</summary>
    [ObservableProperty]
    public partial bool HasRefused { get; private set; }

    /// <summary>"Show each scope": the table of scopes is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopesText))]
    public partial bool ShowsScopes { get; set; }

    public string ScopesText => ShowsScopes ? "Hide each scope" : "Show each scope";

    [RelayCommand]
    public void ToggleScopes() => ShowsScopes = !ShowsScopes;

    public bool IsConnected => _services.Connection.Primary is not null;

    /// <summary><c>checked 12:41</c>, with the day when it was not today and the project when it was another; or that nothing was yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheckText))]
    public partial string CheckedText { get; private set; } = NotCheckedYet;

    private const string NotCheckedYet = "not checked yet";

    public string CheckText => CheckedText == NotCheckedYet ? "Check" : "Check again";

    /// <summary>Where the two Microsoft services beside the organisation's own address are, which the token is sent to.</summary>
    public string IdentityHostNote =>
        $"Profile pictures (Graph) and the names of mentioned people (Identity) are read from vssps.dev.azure.com/{_services.Connection.Primary?.Organization.Name}.";

    /// <summary>Why the last check could not check any scope, or null.</summary>
    [ObservableProperty]
    public partial string? TokenProblem { get; private set; }

    /// <summary>The line under the heading.</summary>
    [ObservableProperty]
    public partial string CheckNote { get; private set; } = ReadyNote;

    public const string ReadyNote = "One small read per scope. Nothing is changed";

    private const string CheckingNote = "Checking…";

    /// <summary>Completes once the last check, and what is kept, are shown (screenshots and tests).</summary>
    public Task WhenIdleAsync() => WhenAllAsync();

    private async Task WhenAllAsync()
    {
        await _services.Connection.TokenAccess.Started;
        await (CheckCommand.ExecutionTask ?? Task.CompletedTask);
        await _loading;
    }

    private bool CanCheck => IsConnected && !_services.Connection.TokenAccess.IsChecking;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        CheckNote = CheckingNote;
        try
        {
            await _services.Connection.TokenAccess.CheckAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Settings was left: nothing more is sent, and what the check saw so far is not shown.
            return;
        }
        finally
        {
            CheckNote = ReadyNote;
        }

        Reload();
        await _loading;
    }

    [RelayCommand(CanExecute = nameof(IsConnected))]
    private async Task OpenTokensAsync()
    {
        if (_services.Connection.Primary is { } connection)
        {
            await _services.Actions.RunAsync(OpenTokensPage.Create(connection.Organization, _services.Launcher.OpenAsync));
        }
    }

    /// <summary>Stops a check that is running (Settings is left): no further read is sent.</summary>
    public void StopChecking() => CheckCommand.Cancel();

    public void Dispose()
    {
        StopChecking();
        _services.Connection.TokenAccess.Changed -= OnAccessChanged;
        _services.Connection.Changed -= OnAccessChanged;
    }

    private void OnAccessChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IdentityHostNote));
        CheckNote = _services.Connection.TokenAccess.IsChecking ? CheckingNote : ReadyNote;
        CheckCommand.NotifyCanExecuteChanged();
        OpenTokensCommand.NotifyCanExecuteChanged();
        Reload();
    }

    private void Reload() => _loading = LoadAsync();

    private async Task LoadAsync()
    {
        var connection = _services.Connection.Primary;
        await _services.Connection.TokenAccess.ReadCheckAsync();
        var writes = await _services.Connection.TokenAccess.ReadWritesAsync();
        if (!ReferenceEquals(connection, _services.Connection.Primary))
        {
            return;
        }

        _writes = writes;
        Show();
    }

    private void Show()
    {
        var check = _services.Connection.TokenAccess.LastCheck;
        CheckedText = check is null ? NotCheckedYet : $"checked {When(check)}";
        TokenProblem = check?.TokenProblem;
        foreach (var row in Rows)
        {
            row.Show(check, [.. _writes.Where(w => w.Scope == row.Scope.Scope)], Day);
        }

        foreach (var ability in Abilities)
        {
            ability.Show();
        }

        HasRefused = Abilities.Any(a => a.IsMissing);
    }

    private TokenAbility Ability(TokenScope scope) => new(scope.Gives, Rows.First(r => r.Scope == scope));

    private DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, _services.Time.LocalTimeZone);

    private string When(TokenCheck check)
    {
        var at = Local(check.At);
        var time = at.ToString(at.Date == Local(_services.Time.GetUtcNow()).Date ? "HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture);
        return check.Project is { } project && project != _services.Connection.Primary?.Project ? $"{time} in {project}" : time;
    }

    private string Day(DateTimeOffset at) => Local(at).ToString("d MMM", CultureInfo.InvariantCulture);
}

/// <summary>How a row's result is drawn: its colour and whether it has a mark.</summary>
public enum TokenResultTone
{
    Neutral,
    Good,
    Bad,
}

/// <summary>One thing the app does with the token, in plain words, and whether the token was seen to allow it.</summary>
public sealed partial class TokenAbility(string title, TokenScopeRow row) : ObservableObject
{
    public string Title { get; } = title;

    [ObservableProperty]
    public partial bool IsGood { get; private set; }

    /// <summary>Refused: "Add it" opens the page where the token's scopes are changed.</summary>
    [ObservableProperty]
    public partial bool IsMissing { get; private set; }

    /// <summary>Neither seen to work nor refused.</summary>
    [ObservableProperty]
    public partial bool IsUnknown { get; private set; } = true;

    /// <summary>The result in words beside the mark: <c>works</c>, <c>refused</c>, <c>not checked</c>.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = TokenScopeRow.NotCheckedWord;

    /// <summary>What is missing without it, and what a refusal means.</summary>
    public string MissingTip { get; } =
        $"Without it: {row.Scope.Without} It needs {row.Scope.Label}: the token lacks it, or your account lacks the permission.";

    internal void Show()
    {
        (IsGood, IsMissing, IsUnknown) = (row.IsGood, row.IsBad, !row.IsGood && !row.IsBad);
        Note = row.Word;
    }
}

/// <summary>One scope's row.</summary>
public sealed partial class TokenScopeRow : ObservableObject
{
    public TokenScopeRow(TokenScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        Scope = scope;
        Purpose = WordText.Capital(scope.Purpose);
    }

    public TokenScope Scope { get; }

    public string Name => Scope.Scope;

    /// <summary><c>Read &amp; write</c>, or <c>Read, optional</c>.</summary>
    public string Access => Scope.IsOptional ? $"{Scope.Access}, optional" : Scope.Access;

    public string Purpose { get; }

    /// <summary><c>Without it: no pull requests…</c></summary>
    public string Without => $"Without it: {Scope.Without}";

    [ObservableProperty]
    public partial string Result { get; private set; } = NotTried;

    /// <summary>The line under the result, or empty.</summary>
    [ObservableProperty]
    public partial string Detail { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGood), nameof(IsBad))]
    public partial TokenResultTone Tone { get; private set; }

    public bool IsGood => Tone == TokenResultTone.Good;

    public bool IsBad => Tone == TokenResultTone.Bad;

    public const string NotTried = "Not tried";

    private const string CouldNotCheck = "Could not check";

    internal const string NotCheckedWord = "not checked";

    /// <summary>The result as the short line says it: <c>works</c>, <c>worked 12 Dec, not certain</c>.</summary>
    public string Word { get; private set; } = NotCheckedWord;

    // Scopes whose write access shows only after a real write.
    private bool HasWrite => Scope == TokenScopes.Code || Scope == TokenScopes.Build || Scope == TokenScopes.WorkItems;

    private string WriteWord => Scope == TokenScopes.Build ? "execute" : Scope == TokenScopes.PipelineResources ? "use" : "write";

    /// <summary>
    /// A write that worked stands until a newer check says otherwise (this read refused, or the token itself not
    /// accepted), and a refusal since then is told beside it. A refusal with no such write stands until a newer check,
    /// which then keeps its date as detail: the token may have been edited in between.
    /// </summary>
    internal void Show(TokenCheck? check, IReadOnlyList<TokenWrite> writes, Func<DateTimeOffset, string> day)
    {
        var read = check?.For(Scope);
        var worked = writes.FirstOrDefault(w => !w.Refused);
        var refused = writes.FirstOrDefault(w => w.Refused);
        var workedText = worked is null ? null : $"{worked.What} {day(worked.At)}";
        var refusedText = refused is null ? null : $"{WriteWord} refused {day(refused.At)}";
        var denied = read?.Seen == ScopeSeen.Refused || check?.IsTokenRejected == true;

        if (worked is not null && !(denied && check!.At > worked.At))
        {
            var detail = refused is null ? workedText! : $"{workedText}; one write refused {day(refused.At)}";
            (Result, Detail, Tone, Word) = worked.IsUncertain
                ? ("Worked", $"{detail}. {TokenScopes.Build.Label} allows it too", TokenResultTone.Neutral, $"worked {day(worked.At)}, not certain")
                : ($"Read and {WriteWord}", detail, TokenResultTone.Good, "works");
            return;
        }

        if (refused is not null && !(check?.At > refused.At))
        {
            var alsoReads = read?.Seen == ScopeSeen.Works ? "read works; " : string.Empty;
            (Result, Detail, Tone, Word) = ("Refused", alsoReads + refusedText, TokenResultTone.Bad, "refused");
            return;
        }

        var (result, why, tone) = read?.Seen switch
        {
            ScopeSeen.Works when HasWrite => ("Read works", refused is null ? $"{WriteWord} not tested" : null, TokenResultTone.Good),
            ScopeSeen.Works => ("Works", null, TokenResultTone.Good),
            ScopeSeen.NotCertain => ("Not certain", read.Why, TokenResultTone.Neutral),
            ScopeSeen.Refused => ("Refused", null, TokenResultTone.Bad),
            ScopeSeen.CouldNotCheck => (CouldNotCheck, read.Why, TokenResultTone.Neutral),
            ScopeSeen.NotChecked => ("Not checked", read.Why, TokenResultTone.Neutral),
            null => (Scope == TokenScopes.PipelineResources ? "Not checked" : NotTried, null, TokenResultTone.Neutral),
        };
        Word = read?.Seen switch
        {
            ScopeSeen.Works => "works",
            ScopeSeen.NotCertain => "not certain",
            ScopeSeen.Refused => "refused",
            ScopeSeen.CouldNotCheck => "could not check",
            ScopeSeen.NotChecked or null => NotCheckedWord,
        };
        (Result, Detail, Tone) = (result, string.Join('\n', new[] { why, workedText, refusedText }.Where(t => !string.IsNullOrEmpty(t))), tone);
    }
}
