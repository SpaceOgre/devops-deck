using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// Looks for a new version on GitHub, once a day and when asked, downloads it when asked (or by itself once the user has
/// turned that on) and checks it. It makes it ready to install when asked; the new version itself takes the app's
/// place once that has closed. Its calls and events are on the thread that made it (the UI thread).
/// </summary>
internal sealed class UpdateService : IDisposable
{
    /// <summary>From one look by itself to the next.</summary>
    internal static readonly TimeSpan Every = TimeSpan.FromDays(1);

    /// <summary>From a look by itself that got no answer to the next: a computer may wake without a network each morning.</summary>
    internal static readonly TimeSpan AfterNoAnswer = TimeSpan.FromHours(4);

    /// <summary>From the window to the first look: the first frame and the first page come before it.</summary>
    internal static readonly TimeSpan After = TimeSpan.FromSeconds(10);

    // How often it is asked whether a day has passed: a computer that slept is not a day late.
    private static readonly TimeSpan _checkEvery = TimeSpan.FromHours(1);

    // How often what is kept is tried before the next look has to do: a minute is long for a scanner.
    private const int MaxRestores = 6;

    private readonly SettingsStore _settings;
    private readonly UpdateFolder _folder;
    private readonly UpdateClient _client;
    private readonly Lazy<UpdateKey> _key;
    private readonly bool _isRelease;
    private readonly UpdateVersion? _current;
    private readonly string? _platform;
    private readonly TimeProvider _time;
    private readonly IAppLog _log;
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _download;
    private ITimer? _timer;
    private UpdateState? _state;
    private UpdateSettings? _unsaved;
    private bool _restored;
    private int _failedRestores;
    private bool _hasSaidEnd;
    private bool _busy;

    /// <param name="settings">The user's choices.</param>
    /// <param name="folder">Where the download goes.</param>
    /// <param name="client">Reads from GitHub.</param>
    /// <param name="key">The key the app checks with; read when it is first needed, not at the start.</param>
    /// <param name="version">The version in use.</param>
    /// <param name="isRelease">Whether release.yml built this copy.</param>
    /// <param name="platform">This copy's platform (<see cref="UpdatePlatform.Current"/>).</param>
    /// <param name="time">The clock.</param>
    /// <param name="log">The log: version numbers and kinds of result only.</param>
    public UpdateService(SettingsStore settings, UpdateFolder folder, UpdateClient client, Func<UpdateKey> key, string version, bool isRelease, string? platform, TimeProvider time, IAppLog log)
    {
        _settings = settings;
        _folder = folder;
        _client = client;
        _key = new Lazy<UpdateKey>(key);
        _isRelease = isRelease;
        _current = UpdateVersion.TryParse(version, out var parsed) ? parsed : null;
        _platform = platform;
        _time = time;
        _log = log;
    }

    /// <summary>Raised when <see cref="State"/> changed.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised once per version, when the app found it by itself, and when the person has not seen how the last update ended:
    /// the window says so.
    /// </summary>
    public event EventHandler? Found;

    /// <summary>Raised when the update is ready to take the app's place: the window closes.</summary>
    public event EventHandler? Installing;

    /// <summary>The app's part of installing; null where nothing is ever installed.</summary>
    public UpdateSwap? Swap { get; init; }

    /// <summary>Whether Restart and update is offered: not in a second window, whose place the installer could not take.</summary>
    public bool CanInstall => Swap?.IsOnly != false;

    public UpdateState State => _state ??= new UpdateState(
        !_isRelease || _current is null ? UpdateAbility.OwnBuild
        : !_key.Value.IsSet ? UpdateAbility.NoKey
        : _platform?.StartsWith("osx", StringComparison.Ordinal) == true ? UpdateAbility.Tells
        : UpdateAbility.Downloads);

    /// <summary>Whether a newer version is on offer. Unlike <see cref="State"/> it does not read the key.</summary>
    public bool HasOffer => _state?.Offer is not null;

    /// <summary>Whether the person has yet to see how the last update ended. It does not read the key either.</summary>
    public bool IsUntold => _state?.IsUntold == true;

    /// <summary>The choices, also when they could not be saved.</summary>
    public UpdateSettings Options => _unsaved ?? _settings.Current.Updates ?? UpdateSettings.Default;

    /// <summary>What was started last by the clock; tests wait for it.</summary>
    internal Task LastCheck { get; private set; } = Task.CompletedTask;

    /// <summary>What notes that the person was told; tests wait for it.</summary>
    internal Task LastTold { get; private set; } = Task.CompletedTask;

    /// <summary>Starts looking by itself, <see cref="After"/> from now. Never called in fixture mode.</summary>
    public void Start()
    {
        if (!State.CanLook || _timer is not null)
        {
            return;
        }

        if (ReadEnded())
        {
            // The person sees it now, not after some seconds.
            LastCheck = RestoreAsync(byUser: true);
        }

        var context = SynchronizationContext.Current;
        _timer = _time.CreateTimer(
            _ =>
            {
                if (context is null)
                {
                    Check();
                }
                else
                {
                    context.Post(_ => Check(), null);
                }
            },
            null,
            After,
            _checkEvery);
    }

    /// <summary>The card with <see cref="UpdateState.Problem"/> is on the screen: how the last update ended is said no more.</summary>
    public void ProblemShown()
    {
        if (!State.IsUntold)
        {
            return;
        }

        Set(State with { IsUntold = false });
        LastTold = NoteToldAsync();
    }

    private async Task NoteToldAsync()
    {
        try
        {
            if (Swap is { } swap)
            {
                // Off the UI thread: it may wait for the installer to be gone.
                await Task.Run(swap.Told);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start says it once more.
            _log.Warning("updates", $"That the end of the update was told could not be noted: {ex.GetType().Name}.");
        }
    }

    private void Check()
    {
        if (IsUntold && !_hasSaidEnd)
        {
            // It is not on the screen by now.
            _hasSaidEnd = true;
            Found?.Invoke(this, EventArgs.Empty);
        }

        // One that is still at it stays the last one: whoever waits for it waits for its end.
        LastCheck = LastCheck.IsCompleted ? CheckAsync() : LastCheck;
    }

    /// <summary>The user asks: it looks now, also for a version skipped before.</summary>
    public async Task LookNowAsync()
    {
        if (_busy || !State.CanLook)
        {
            return;
        }

        await RestoreAsync(byUser: true);
        await LookAsync(byUser: true);
    }

    /// <summary>
    /// Restart and update: checks the download again from its signature on, unpacks it, starts the installer, which waits, and
    /// asks the window to close once nothing is being sent.
    /// Whatever stops it before leaves the app as it is.
    /// </summary>
    /// <param name="whenNothingIsSent">Ends when nothing is being sent and no dialog is open.</param>
    public async Task InstallAsync(Func<Task> whenNothingIsSent)
    {
        if (_busy || Swap is null || !CanInstall || State is not { Phase: UpdatePhase.Ready, Offer: { } offer, IsIdle: true })
        {
            return;
        }

        _busy = true;
        Set(State with { IsInstalling = true, Problem = UpdateProblem.None, Failed = null });
        var isPrepared = false;
        try
        {
            // Off the UI thread: the whole file is read, twice.
            var result = await Task.Run(() => PrepareAsync(Swap, offer));
            _log.Info("updates", $"To install {offer.Version}: {result}.");
            isPrepared = result == PrepareResult.Prepared;
            if (isPrepared)
            {
                await whenNothingIsSent();
            }
            else
            {
                Set(State with
                {
                    Phase = result == PrepareResult.Gone ? UpdatePhase.Out : UpdatePhase.Ready,
                    Problem = result switch
                    {
                        PrepareResult.NotHere => UpdateProblem.NotHere,
                        PrepareResult.FolderTaken => UpdateProblem.FolderTaken,
                        PrepareResult.InUse => UpdateProblem.InUse,
                        PrepareResult.NoInstaller => UpdateProblem.NotInstalled,
                        PrepareResult.Gone => UpdateProblem.Gone,
                        PrepareResult.NotReadable => UpdateProblem.NotInstallable,
                        // Prepared is not asked about here.
                        PrepareResult.NotSaved or PrepareResult.Prepared => UpdateProblem.NotSaved,
                    },
                });
            }
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
            isPrepared = false;
        }
        finally
        {
            Set(State with { IsInstalling = false });
            _busy = false;
        }

        if (isPrepared)
        {
            CloseToInstall();
        }
    }

    /// <summary>The installer waits: asks the window to close.</summary>
    internal void CloseToInstall() => Installing?.Invoke(this, EventArgs.Empty);

    // What is installed is what the key signed now, not what an earlier look kept in the memory.
    private async Task<PrepareResult> PrepareAsync(UpdateSwap swap, Update offer)
    {
        try
        {
            return await _folder.ReadOfferAsync() is { } file && Read(file) is (UpdateResult.Newer, { } signed) && signed.File == offer.File
                ? await swap.PrepareAsync(signed, _closing.Token)
                : PrepareResult.Gone;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PrepareResult.NotSaved;
        }
    }

    /// <summary>Downloads the version on offer and checks it.</summary>
    public async Task DownloadAsync()
    {
        if (_busy || State is not { Ability: UpdateAbility.Downloads, Phase: UpdatePhase.Out, IsIdle: true })
        {
            return;
        }

        _busy = true;
        try
        {
            await DownloadCoreAsync();
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Stops the download; what was read is deleted.</summary>
    public void StopDownload() => _download?.Cancel();

    /// <summary>Takes the version away and says no more of it, until the user looks or a newer one is out.</summary>
    public void Skip()
    {
        if (_busy || State.Offer is not { } offer)
        {
            return;
        }

        Save(o => o with { Skipped = offer.Version.ToString() }, isChoice: true);
        Withdraw();
    }

    public void SetLook(bool on) => Save(o => o with { Look = on }, isChoice: true);

    /// <summary>Turning it on also downloads the version on offer.</summary>
    public Task SetDownloadAsync(bool on)
    {
        Save(o => o with { Download = on }, isChoice: true);
        return on ? DownloadAsync() : Task.CompletedTask;
    }

    /// <summary>Fixture mode only: shows an invented state, so that each can be seen without a release.</summary>
    public void Show(UpdateState state, bool isFound)
    {
        Set(state);
        if (isFound)
        {
            Found?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _closing.Cancel();
        _client.Dispose();
    }

    private async Task CheckAsync()
    {
        // Settings that could not be read: neither whether it may look nor what was skipped is known, and nothing the app
        // does by itself may write over them.
        if (_closing.IsCancellationRequested || _busy || _settings.CouldNotRead)
        {
            return;
        }

        await RestoreAsync(byUser: false);

        // A clock that was set back counts as a day passed.
        var since = _time.GetUtcNow() - Options.LastLooked;
        if (Options.Look && (since is null || since < TimeSpan.Zero || since >= (Options.Unanswered ? AfterNoAnswer : Every)))
        {
            await LookAsync(byUser: false);
        }
    }

    // Once per run: what an earlier run found or downloaded, checked again from the signature on. No request, except for a
    // download that the person has turned on and that did not get to its end. A file that another program holds (a scanner)
    // is tried again soon: the version would be missing until the next look otherwise.
    private async Task RestoreAsync(bool byUser)
    {
        if (_restored)
        {
            return;
        }

        _restored = true;
        _busy = true;
        Set(State with { IsRestoring = true });
        try
        {
            await CleanUpAsync();
            if (await _folder.ReadOfferAsync() is { } file)
            {
                if (Read(file) is (UpdateResult.Newer, { } offer) && offer.Version.ToString() != Options.Skipped)
                {
                    if (State.Offer is { } found && found.File != offer.File)
                    {
                        // A look found another one since the last try.
                        return;
                    }

                    var ready = State.Ability == UpdateAbility.Downloads && await HasAsync(offer);
                    Set(State with { IsRestoring = false, Phase = ready ? UpdatePhase.Ready : UpdatePhase.Out, Offer = offer });
                    await DownloadByItselfAsync();
                    Tell(offer, byUser);
                }
                else
                {
                    // Installed since, or not to be trusted.
                    _folder.Clear();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _log.Warning("updates", $"What was kept could not be read: {ex.GetType().Name}.");
            if (ex is not OperationCanceledException && ++_failedRestores < MaxRestores)
            {
                _restored = false;
                _timer?.Change(After, _checkEvery);
            }
        }
        finally
        {
            Set(State with { IsRestoring = false });
            _busy = false;
        }
    }

    // What cannot be deleted now is no reason to miss what can be read.
    private async Task CleanUpAsync()
    {
        try
        {
            _folder.DeleteUnfinished();
            if (Swap is { } swap)
            {
                // Off the UI thread: it may wait for the installer to be gone.
                await Task.Run(() => swap.CleanUp());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("updates", $"What a run left could not be deleted: {ex.GetType().Name}.");
        }
    }

    // What an exchange of the files that ended with this version says. True when there is something to say.
    private bool ReadEnded()
    {
        SwapState? ended;
        try
        {
            ended = Swap?.Untold();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("updates", $"The end of the last update could not be read: {ex.GetType().Name}.");
            return false;
        }

        if (ended is null)
        {
            return false;
        }

        _log.Info("updates", $"Not installed: {ended.To}, {ended.Outcome}.");
        if (ended.Outcome == SwapOutcome.DidNotStart)
        {
            // It would not start the next time either.
            Save(o => o with { Skipped = ended.To, Told = ended.To });
        }

        Set(State with
        {
            Problem = ended.Outcome switch
            {
                SwapOutcome.DidNotStart => UpdateProblem.PutBack,
                SwapOutcome.InUse => UpdateProblem.InUse,
                SwapOutcome.SettingsNotCopied => UpdateProblem.SettingsNotCopied,
                SwapOutcome.None or SwapOutcome.Cancelled or SwapOutcome.NotWritten or SwapOutcome.Unknown => UpdateProblem.NotInstalled,
            },
            Failed = ended.Outcome == SwapOutcome.DidNotStart ? ended.To : null,
            IsUntold = true,
            HasNewSettings = ended.HasNewSettings,
        });
        return true;
    }

    private async Task LookAsync(bool byUser)
    {
        if (_busy || !State.CanLook)
        {
            return;
        }

        _busy = true;
        try
        {
            Save(o => o with { LastLooked = _time.GetUtcNow(), Unanswered = true });
            var keepsProblem = !byUser && State.IsAboutInstalling;
            Set(State with { IsLooking = true, Answer = UpdateAnswer.None, Problem = keepsProblem ? State.Problem : UpdateProblem.None, Failed = keepsProblem ? State.Failed : null });
            var file = await _client.ReadLatestAsync(_closing.Token);
            Save(o => o with { Unanswered = false });
            var (result, update) = file is null ? (UpdateResult.NotNewer, null) : Read(file);
            _log.Info("updates", $"Looked: {(file is null ? "no release" : result)}{(update is null ? string.Empty : $" {update.Version}")}.");
            if (update is not null)
            {
                await OfferAsync(update, file!, byUser);
            }
            else if (file is not null && result is UpdateResult.NotNewer or UpdateResult.Prerelease)
            {
                // The version on offer was taken back.
                Withdraw(UpdateAnswer.NothingNewer);
            }
            else
            {
                // It says nothing about the version on offer, which stays.
                Set(State with
                {
                    IsLooking = false,
                    Answer = file is null ? UpdateAnswer.NoRelease : result == UpdateResult.OtherPlatform ? UpdateAnswer.OtherPlatform : UpdateAnswer.None,
                    Problem = file is null || result == UpdateResult.OtherPlatform ? UpdateProblem.None
                        : result is UpdateResult.NotReadable or UpdateResult.TooLarge ? UpdateProblem.NotReadable
                        : UpdateProblem.NotTrusted,
                });
            }
        }
        catch (HttpRequestException ex)
        {
            if (ex.StatusCode is not null)
            {
                Save(o => o with { Unanswered = false });
            }

            _log.Warning("updates", $"Looked: no file ({ex.StatusCode?.ToString() ?? ex.HttpRequestError.ToString()}).");
            Set(State with { IsLooking = false, Problem = byUser ? UpdateProblem.NoAnswer : UpdateProblem.None });
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task OfferAsync(Update update, byte[] file, bool byUser)
    {
        var name = update.Version.ToString();
        if (name == Options.Skipped)
        {
            if (!byUser)
            {
                Set(State with { IsLooking = false });
                return;
            }

            Save(o => o with { Skipped = null });
        }

        var isKnown = State.Offer?.File == update.File;
        Set(State with { IsLooking = false, Phase = isKnown ? State.Phase : UpdatePhase.Out, Offer = update });
        try
        {
            await _folder.KeepOfferAsync(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is looked for again tomorrow.
            _log.Warning("updates", $"The offer could not be kept: {ex.GetType().Name}.");
        }

        if (State.Phase == UpdatePhase.Ready)
        {
            await CheckReadyAsync(update);
        }

        await DownloadByItselfAsync();
        Tell(update, byUser);
    }

    private async Task DownloadByItselfAsync()
    {
        if (Options.Download && State is { Ability: UpdateAbility.Downloads, Phase: UpdatePhase.Out })
        {
            await DownloadCoreAsync();
        }
    }

    private async Task<bool> CheckReadyAsync(Update offer)
    {
        try
        {
            if (await HasAsync(offer))
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Held by another program, a scanner for one: that says nothing about the file.
            _log.Warning("updates", $"The download could not be read: {ex.GetType().Name}.");
            return true;
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
            return false;
        }

        Set(State with { Phase = UpdatePhase.Out, Problem = UpdateProblem.Gone });
        return false;
    }

    // Off the UI thread: the hash of the whole file is worked out here.
    private Task<bool> HasAsync(Update offer) => Task.Run(() => _folder.HasAsync(offer.File, _closing.Token));

    private async Task DownloadCoreAsync()
    {
        var offer = State.Offer!;
        Set(State with { Phase = UpdatePhase.Downloading, Problem = UpdateProblem.None, Percent = 0 });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _download = stop;
        var progress = new Progress<long>(written =>
        {
            var percent = (int)Math.Min(100, written * 100 / offer.File.Size);
            if (State.Phase == UpdatePhase.Downloading && ReferenceEquals(State.Offer, offer) && percent > State.Percent)
            {
                Set(State with { Percent = percent });
            }
        });
        var problem = UpdateProblem.None;
        try
        {
            // Off the UI thread: the hash of the whole file is worked out here.
            var result = await Task.Run(
                () => _folder.SaveAsync(offer.File, to => _client.DownloadAsync(offer.Version, offer.File, to, progress, stop.Token), stop.Token),
                stop.Token);
            _log.Info("updates", $"Downloaded {offer.Version}: {result}.");
            if (result == UpdatePackageResult.AsPublished)
            {
                Set(State with { Phase = UpdatePhase.Ready });
                return;
            }

            problem = UpdateProblem.NotAsPublished;
        }
        catch (HttpRequestException ex)
        {
            _log.Warning("updates", $"The download of {offer.Version} broke off ({ex.StatusCode?.ToString() ?? ex.HttpRequestError.ToString()}).");
            problem = UpdateProblem.BrokeOff;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("updates", $"The download of {offer.Version} could not be saved: {ex.GetType().Name}.");
            problem = UpdateProblem.NotSaved;
        }
        catch (OperationCanceledException)
        {
            // Stopped by the user, or the app is closing.
        }
        finally
        {
            _download = null;
        }

        Set(State with { Phase = UpdatePhase.Out, Problem = problem });
    }

    private (UpdateResult Result, Update? Update) Read(byte[] file) => UpdateReader.Read(file, _key.Value, _current!, _platform);

    private void Tell(Update update, bool byUser)
    {
        var name = update.Version.ToString();
        if (Options.Told == name)
        {
            return;
        }

        Save(o => o with { Told = name });
        if (!byUser)
        {
            Found?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Withdraw(UpdateAnswer answer = UpdateAnswer.None)
    {
        try
        {
            _folder.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("updates", $"The download could not be deleted: {ex.GetType().Name}.");
        }

        Set(new UpdateState(State.Ability, Answer: answer));
    }

    // The one place that saves. What the app notes for itself never replaces a settings file that could not be read.
    private void Save(Func<UpdateSettings, UpdateSettings> change, bool isChoice = false)
    {
        var wanted = change(Options);
        try
        {
            if (!isChoice && _settings.CouldNotRead)
            {
                _unsaved = wanted;
                return;
            }

            _ = _settings.Update(s => s with { Updates = wanted });
            _unsaved = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It holds for this run, and is saved with the next change.
            _unsaved = wanted;
            _log.Warning("updates", $"The settings could not be saved: {ex.GetType().Name}.");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Set(UpdateState state)
    {
        _state = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
