using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.Phone.Updates;

/// <summary>What this copy can do about a new version.</summary>
public enum PhoneUpdateAbility
{
    /// <summary>Built from the source, a fixture build or a trial build: it never looks.</summary>
    OwnBuild,

    /// <summary>A release without the public key: it could check nothing, so it does not look.</summary>
    NoKey,

    /// <summary>It looks and tells, and the person downloads in the browser.</summary>
    Looks,
}

/// <summary>What went wrong last. A look the app made by itself reports no <see cref="NoAnswer"/>.</summary>
public enum PhoneUpdateProblem
{
    None,

    /// <summary>GitHub could not be asked.</summary>
    NoAnswer,

    /// <summary>The update file is not signed by the key.</summary>
    NotTrusted,

    /// <summary>The update file is in a form this version does not know.</summary>
    NotReadable,
}

/// <summary>What the last update file said when it offered no version.</summary>
public enum PhoneUpdateAnswer
{
    None,

    /// <summary>The latest release is not newer, or it is a prerelease.</summary>
    Newest,

    /// <summary>GitHub has no release, or one without an update file.</summary>
    NoRelease,

    /// <summary>A newer version without an app for the phone.</summary>
    NotForPhone,
}

/// <summary>A newer version, from a signed update file.</summary>
/// <param name="Version">The version.</param>
/// <param name="Size">The APK's size in bytes.</param>
/// <param name="New">What is new: text to show, never markup to trust.</param>
public sealed record PhoneOffer(string Version, long Size, IReadOnlyList<string> New)
{
    /// <summary>The APK's own address, for the browser.</summary>
    public Uri Download => UpdateVersion.TryParse(Version, out var version) ? UpdateAddresses.PhoneDownload(version) : UpdateAddresses.Releases;

    /// <summary>The version's page.</summary>
    public Uri Page => UpdateVersion.TryParse(Version, out var version) ? UpdateAddresses.Page(version) : UpdateAddresses.Releases;
}

/// <summary>Everything the screens show of the updates, replaced as a whole.</summary>
public sealed record PhoneUpdateState(
    PhoneUpdateAbility Ability,
    PhoneOffer? Offer = null,
    PhoneUpdateProblem Problem = PhoneUpdateProblem.None,
    PhoneUpdateAnswer Answer = PhoneUpdateAnswer.None,
    bool IsLooking = false,
    DateTimeOffset? LookedAt = null,
    bool Unanswered = false);

/// <summary>
/// Looks for a new version on GitHub when the app is opened, at most once a day, never in the background, and tells. It
/// downloads nothing: the browser does, after a tap. It asks without the Azure DevOps token, with a client of its own
/// (<see cref="UpdateClient"/>), and believes only what the project's key signed. Nothing of it is of the organisation, so
/// Disconnect keeps it. Used from the UI thread.
/// </summary>
public sealed class PhoneUpdates : IDisposable
{
    /// <summary>From one look by itself to the next.</summary>
    internal static readonly TimeSpan Every = TimeSpan.FromDays(1);

    /// <summary>From a look by itself that got no answer to the next.</summary>
    internal static readonly TimeSpan AfterNoAnswer = TimeSpan.FromHours(4);

    private readonly PhoneEnvironment _environment;
    private readonly string _file;
    private readonly UpdateVersion? _current;
    private readonly Lazy<UpdateKey> _key;
    private readonly CancellationTokenSource _closing = new();
    private UpdateClient? _client;
    private Kept _kept = new();
    private PhoneUpdateState _state;
    private bool _busy;

    internal PhoneUpdates(PhoneEnvironment environment)
    {
        _environment = environment;
        _file = Path.Combine(environment.Folder, "updates.json");
        _current = UpdateVersion.TryParse(environment.Version, out var parsed) ? parsed : null;
        _key = new Lazy<UpdateKey>(environment.SigningKey ?? UpdateKey.OfApp);
        Read();
        _state = new PhoneUpdateState(
            !environment.IsRelease || _current is null ? PhoneUpdateAbility.OwnBuild
            : !_key.Value.IsSet ? PhoneUpdateAbility.NoKey
            : PhoneUpdateAbility.Looks);
        Restore();
    }

    /// <summary>Raised when something here changed.</summary>
    public event Action? Changed;

    public PhoneUpdateState State => _state;

    /// <summary>The switch "Look for new versions".</summary>
    public bool Looks => _kept.Look;

    /// <summary>The offer that My work says in a card: the one that was not put away.</summary>
    public PhoneOffer? Card => State.Offer is { } offer && offer.Version != _kept.PutAway ? offer : null;

    /// <summary>The card of one version is put away for good; the dot on Settings stays.</summary>
    public void PutAway(string version)
    {
        _kept = _kept with { PutAway = version };
        _ = Write();
        Changed?.Invoke();
    }

    public void SetLook(bool on)
    {
        _kept = _kept with { Look = on };
        _ = Write();
        Changed?.Invoke();
    }

    /// <summary>The app is opened: it asks when a day has passed since it last did.</summary>
    public Task LookIfDueAsync()
    {
        // A clock that was set back counts as a day passed.
        var since = _environment.Time.GetUtcNow() - _kept.LookedAt;
        return Looks && (since is null || since < TimeSpan.Zero || since >= (_kept.Unanswered ? AfterNoAnswer : Every))
            ? LookAsync(byUser: false)
            : Task.CompletedTask;
    }

    /// <summary>The person asks: it looks now.</summary>
    public Task LookNowAsync() => LookAsync(byUser: true);

    /// <summary>A fixture build only: shows an invented state, so that each can be seen without a release.</summary>
    public void Pretend(PhoneUpdateState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!_environment.IsInvented)
        {
            throw new InvalidOperationException("Only a fixture build pretends.");
        }

        Set(state);
    }

    public void Dispose()
    {
        _closing.Cancel();
        _client?.Dispose();
    }

    private async Task LookAsync(bool byUser)
    {
        if (_busy || State.Ability != PhoneUpdateAbility.Looks)
        {
            return;
        }

        // Saved before the request, so that a crash cannot make it ask in a loop. Without that it does not ask by itself.
        _kept = _kept with { LookedAt = _environment.Time.GetUtcNow(), Unanswered = true, IsFileCurrent = false };
        if (!Write() && !byUser)
        {
            return;
        }

        _busy = true;
        Set(State with { IsLooking = true, Problem = PhoneUpdateProblem.None, Answer = PhoneUpdateAnswer.None, LookedAt = _kept.LookedAt, Unanswered = false });
        try
        {
            _client ??= _environment.GitHub is { } gitHub ? new UpdateClient(gitHub(), _environment.Time)
                : _environment.IsInvented ? UpdateClient.Offline(_environment.Time)
                : UpdateClient.Create(_environment.Time);
            var file = await _client.ReadLatestAsync(_closing.Token);
            _kept = _kept with { Unanswered = false };
            if (file is null)
            {
                Set(State with { Answer = PhoneUpdateAnswer.NoRelease });
            }
            else
            {
                Take(file);
            }
        }
        catch (HttpRequestException ex)
        {
            if (ex.StatusCode is not null)
            {
                _kept = _kept with { Unanswered = false };
            }

            Set(State with { Problem = byUser ? PhoneUpdateProblem.NoAnswer : PhoneUpdateProblem.None });
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
        }
        finally
        {
            _busy = false;
            _ = Write();
            Set(State with { IsLooking = false, Unanswered = _kept.Unanswered });
        }
    }

    // What a file that was just fetched says. A file that says nothing about the version on offer leaves it.
    private void Take(byte[] file)
    {
        var (result, update) = UpdateReader.ReadForPhone(file, _key.Value, _current!);
        switch (result)
        {
            case UpdateResult.Newer:
                _kept = _kept with { File = file, IsFileCurrent = true };
                Set(State with { Offer = Offer(update!), Answer = PhoneUpdateAnswer.None });
                break;
            case UpdateResult.NotNewer or UpdateResult.Prerelease:
                // The version on offer was taken back.
                _kept = _kept with { File = file, IsFileCurrent = true };
                Set(State with { Offer = null, Answer = PhoneUpdateAnswer.Newest });
                break;
            case UpdateResult.OtherPlatform when State.Offer is null:
                _kept = _kept with { File = file, IsFileCurrent = true };
                Set(State with { Answer = PhoneUpdateAnswer.NotForPhone });
                break;
            case UpdateResult.OtherPlatform:
                break;
            case UpdateResult.NotReadable or UpdateResult.TooLarge:
                Set(State with { Problem = PhoneUpdateProblem.NotReadable });
                break;
            case UpdateResult.NotSigned or UpdateResult.NoKey:
                Set(State with { Problem = PhoneUpdateProblem.NotTrusted });
                break;
        }
    }

    // What an earlier run kept, checked again from the signature on. An app that was updated finds it not newer any more.
    private void Restore()
    {
        _state = _state with { LookedAt = _kept.LookedAt, Unanswered = _kept.Unanswered };
        if (_state.Ability != PhoneUpdateAbility.Looks || _kept.File is not { } file)
        {
            return;
        }

        var (result, update) = UpdateReader.ReadForPhone(file, _key.Value, _current!);
        // A file that the last look did not show is still an offer, and says nothing about what is newest now.
        _state = result switch
        {
            UpdateResult.Newer => _state with { Offer = Offer(update!) },
            UpdateResult.NotNewer or UpdateResult.Prerelease when _kept.IsFileCurrent => _state with { Answer = PhoneUpdateAnswer.Newest },
            UpdateResult.OtherPlatform when _kept.IsFileCurrent => _state with { Answer = PhoneUpdateAnswer.NotForPhone },
            UpdateResult.NotNewer or UpdateResult.Prerelease or UpdateResult.OtherPlatform => _state,
            UpdateResult.TooLarge or UpdateResult.NoKey or UpdateResult.NotSigned or UpdateResult.NotReadable => _state,
        };
    }

    private static PhoneOffer Offer(PhoneUpdate update) => new(update.Version.ToString(), update.Size, update.New);

    private void Set(PhoneUpdateState state)
    {
        _state = state;
        Changed?.Invoke();
    }

    private void Read()
    {
        if (!File.Exists(_file))
        {
            return;
        }

        try
        {
            _kept = JsonSerializer.Deserialize(File.ReadAllBytes(_file), UpdatesKeptJsonContext.Default.Kept) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Whether it may look is not known: off, until the person turns it on.
            _kept = new Kept { Look = false };
        }
    }

    private bool Write()
    {
        try
        {
            Directory.CreateDirectory(_environment.Folder);
            var half = _file + ".new";
            File.WriteAllBytes(half, JsonSerializer.SerializeToUtf8Bytes(_kept, UpdatesKeptJsonContext.Default.Kept));
            File.Move(half, _file, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What stays between two starts. <see cref="Kept.File"/> is the signed update file, so it is checked again.</summary>
    internal sealed record Kept
    {
        public bool Look { get; init; } = true;

        public DateTimeOffset? LookedAt { get; init; }

        public bool Unanswered { get; init; }

        public string? PutAway { get; init; }

        public byte[]? File { get; init; }

        /// <summary>Whether the last look showed <see cref="File"/>; without that it says nothing of what is newest.</summary>
        public bool IsFileCurrent { get; init; }
    }
}

[JsonSerializable(typeof(PhoneUpdates.Kept))]
internal sealed partial class UpdatesKeptJsonContext : JsonSerializerContext;
