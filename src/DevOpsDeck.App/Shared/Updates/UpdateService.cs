using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// Looks for a new version on GitHub, once a day and when asked, downloads it when asked (or by itself once the user has
/// turned that on) and checks it. It installs nothing. Its calls and events are on the thread that made it (the UI thread).
/// </summary>
internal sealed class UpdateService : IDisposable
{
    /// <summary>From one look by itself to the next.</summary>
    internal static readonly TimeSpan Every = TimeSpan.FromDays(1);

    /// <summary>From the window to the first look: the first frame and the first page come before it.</summary>
    internal static readonly TimeSpan After = TimeSpan.FromSeconds(10);

    // How often it is asked whether a day has passed: a computer that slept is not a day late.
    private static readonly TimeSpan _checkEvery = TimeSpan.FromHours(1);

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
    private bool _restored;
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

    /// <summary>Raised once per version, when the app found it by itself: the window says so.</summary>
    public event EventHandler? Found;

    public UpdateState State => _state ??= new UpdateState(
        !_isRelease || _current is null ? UpdateAbility.OwnBuild
        : !_key.Value.IsSet ? UpdateAbility.NoKey
        : _platform?.StartsWith("osx", StringComparison.Ordinal) == true ? UpdateAbility.Tells
        : UpdateAbility.Downloads);

    /// <summary>Whether a newer version is on offer. Unlike <see cref="State"/> it does not read the key.</summary>
    public bool HasOffer => _state?.Offer is not null;

    /// <summary>The folder the download is in.</summary>
    public string Folder => _folder.Path;

    public UpdateSettings Options => _settings.Current.Updates ?? UpdateSettings.Default;

    /// <summary>What was started last by the clock; tests wait for it.</summary>
    internal Task LastCheck { get; private set; } = Task.CompletedTask;

    /// <summary>Starts looking by itself, <see cref="After"/> from now. Never called in fixture mode.</summary>
    public void Start()
    {
        if (!State.CanLook || _timer is not null)
        {
            return;
        }

        var context = SynchronizationContext.Current;
        _timer = _time.CreateTimer(
            _ =>
            {
                if (context is null)
                {
                    LastCheck = CheckAsync();
                }
                else
                {
                    context.Post(_ => LastCheck = CheckAsync(), null);
                }
            },
            null,
            After,
            _checkEvery);
    }

    /// <summary>The user asks: it looks now, also for a version skipped before.</summary>
    public Task LookNowAsync() => LookAsync(byUser: true);

    /// <summary>Downloads the version on offer and checks it.</summary>
    public async Task DownloadAsync()
    {
        if (_busy || State is not { Ability: UpdateAbility.Downloads, Phase: UpdatePhase.Out })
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

        Save(o => o with { Skipped = offer.Version.ToString() });
        Withdraw();
    }

    public void SetLook(bool on) => Save(o => o with { Look = on });

    /// <summary>Turning it on also downloads the version on offer.</summary>
    public Task SetDownloadAsync(bool on)
    {
        Save(o => o with { Download = on });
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
        if (_closing.IsCancellationRequested || _busy)
        {
            return;
        }

        if (!_restored)
        {
            _restored = true;
            _busy = true;
            try
            {
                await RestoreAsync();
            }
            finally
            {
                _busy = false;
            }
        }

        // A clock that was set back counts as a day passed.
        var since = _time.GetUtcNow() - Options.LastLooked;
        if (Options.Look && (since is null || since < TimeSpan.Zero || since >= Every))
        {
            await LookAsync(byUser: false);
        }
    }

    // What an earlier run found or downloaded, checked again from the signature on: no request.
    private async Task RestoreAsync()
    {
        try
        {
            if (await _folder.ReadOfferAsync() is not { } file)
            {
                return;
            }

            if (Read(file) is not (UpdateResult.Newer, { } offer) || offer.Version.ToString() == Options.Skipped)
            {
                // Installed since, or not to be trusted.
                _folder.Clear();
                return;
            }

            var ready = State.Ability == UpdateAbility.Downloads && await Task.Run(() => _folder.HasAsync(offer.File, _closing.Token));
            Set(State with { Phase = ready ? UpdatePhase.Ready : UpdatePhase.Out, Offer = offer });
            Tell(offer, byUser: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _log.Warning("updates", $"What was kept could not be read: {ex.GetType().Name}.");
        }
    }

    private async Task LookAsync(bool byUser)
    {
        if (_busy || !State.CanLook)
        {
            return;
        }

        _busy = true;
        Save(o => o with { LastLooked = _time.GetUtcNow() });
        Set(State with { IsLooking = true, IsNewest = false, Problem = UpdateProblem.None });
        try
        {
            var file = await _client.ReadLatestAsync(_closing.Token);
            var (result, update) = file is null ? (UpdateResult.NotNewer, null) : Read(file);
            _log.Info("updates", $"Looked: {(file is null ? "no release" : result)}{(update is null ? string.Empty : $" {update.Version}")}.");
            if (update is not null)
            {
                await OfferAsync(update, file!, byUser);
            }
            else if (result is UpdateResult.NotNewer or UpdateResult.Prerelease or UpdateResult.OtherPlatform)
            {
                // A version that was taken back is not kept either.
                Withdraw(isNewest: true);
            }
            else
            {
                Set(State with { IsLooking = false, Problem = UpdateProblem.NotTrusted });
            }
        }
        catch (HttpRequestException ex)
        {
            _log.Warning("updates", $"Looked: no answer ({ex.StatusCode?.ToString() ?? ex.HttpRequestError.ToString()}).");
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

        if (Options.Download && State is { Ability: UpdateAbility.Downloads, Phase: UpdatePhase.Out })
        {
            await DownloadCoreAsync();
        }

        Tell(update, byUser);
    }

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

    private void Withdraw(bool isNewest = false)
    {
        try
        {
            _folder.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning("updates", $"The download could not be deleted: {ex.GetType().Name}.");
        }

        Set(new UpdateState(State.Ability, IsNewest: isNewest));
    }

    private void Save(Func<UpdateSettings, UpdateSettings> change)
    {
        _ = _settings.Update(s => s with { Updates = change(s.Updates ?? UpdateSettings.Default) });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Set(UpdateState state)
    {
        _state = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
