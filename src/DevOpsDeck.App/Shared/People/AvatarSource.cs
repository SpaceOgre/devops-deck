using Avalonia.Media;
using Avalonia.Media.Imaging;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.People;

/// <summary>
/// The app's <see cref="IAvatarSource"/>: pictures of the connection in use, read through
/// <see cref="AvatarClient"/> (Microsoft's Graph avatar API on the identity service, the one exception to the token going
/// only to the organisation's own host, <see cref="AdoHttp.GetGraphAvatarAsync{T}"/>) and kept at three levels:
/// <list type="bullet">
/// <item>in memory: the last <see cref="MemoryCapacity"/> people, decoded (and "no picture");</item>
/// <item>in <c>snapshots.db</c> (<see cref="IAvatarStore"/>): a picture for <see cref="PictureMaxAge"/>, "no picture"
/// for <see cref="NoPictureMaxAge"/>, at most <see cref="MaxStoredBytes"/> per connection (oldest go first), deleted
/// with the connection's snapshots;</item>
/// <item>in flight: one request per person per connection, shared by every avatar that asks meanwhile.</item>
/// </list>
/// Requests go through their own <see cref="RequestGate"/> of <see cref="MaxConcurrentRequests"/>, separate from every
/// refresh's, are not made while Azure DevOps asks to slow down (<see cref="AdoHttp.LastRateLimit"/>), and the bytes
/// are decoded off the UI thread. A picture is read by the person's subject descriptor and kept by their id
/// (<see cref="PersonKey.CacheId"/>). Every failure is "no picture": a missing or unusable one is kept as such for a
/// day (404; any other 4xx but 401, 403 and 429, such as the 400 a service identity gets; a redirect; an answer in a
/// shape the app cannot read; bytes that are not a PNG, JPEG or GIF; too big). A refusal of the token (401, 403, a
/// sign-in page), throttling, a network or a server failure is kept in memory only, for this run, so a token with
/// another scope shows pictures at the next start (<see cref="KeepsForADay"/>).
/// Refusals and unusable answers are logged by the identity's kind (the descriptor's prefix, <see cref="KindOf"/>), the
/// error's kind and the status, once per run for each combination; never an address or a whole descriptor.
/// <see cref="ClearAsync"/> forgets everything of a connection.
/// Built with <c>sendsRequests: false</c> (the plain <c>--startup-probe</c>) it asks for nothing at all.
/// <see cref="WhenIdleAsync"/> completes once no load is in flight (what <c>--screenshot</c> waits for).
/// </summary>
public sealed class AvatarSource : IAvatarSource, IDisposable
{
    /// <summary>How many people's pictures stay decoded in memory.</summary>
    public const int MemoryCapacity = 500;

    /// <summary>At most this many picture requests run at once.</summary>
    public const int MaxConcurrentRequests = 2;

    /// <summary>The most picture bytes stored per connection.</summary>
    public const long MaxStoredBytes = 20L * 1024 * 1024;

    /// <summary>The decoded width: the largest avatar (28 px) at twice the pixels, for high-DPI screens.</summary>
    public const int DecodeWidth = 56;

    /// <summary>
    /// The decoded width of a person's card's picture: the card's 96 px avatar (<c>Size.Avatar.Card</c>) at twice the
    /// pixels. Under the 220 px Graph sends for <c>size=large</c>; a picture read smaller is decoded at its own width, never
    /// enlarged. Decoded from the stored bytes when a card opens, held by the card only (about 144 KB), never in
    /// <see cref="MemoryCapacity"/>'s memory.
    /// </summary>
    public const int CardDecodeWidth = 192;

    /// <summary>How long a stored picture is used before it is read again.</summary>
    public static readonly TimeSpan PictureMaxAge = TimeSpan.FromDays(7);

    /// <summary>How long a stored "no picture" is believed.</summary>
    public static readonly TimeSpan NoPictureMaxAge = TimeSpan.FromDays(1);

    /// <summary>Below this share of the rate limit's remaining budget, no picture is asked for.</summary>
    private const double LowRemainingShare = 0.2;

    private readonly Func<ActiveConnection?> _connection;
    private readonly IAvatarStore _store;
    private readonly TimeProvider _time;
    private readonly Func<byte[], IImage?> _decode;
    private readonly Func<byte[], IImage?> _decodeLarge;
    private readonly IAppLog _log;
    private readonly HashSet<(string Identity, AdoErrorKind Kind, int? Status)> _logged = [];
    private readonly RequestGate _gate = new(MaxConcurrentRequests);
    private readonly Lru _memory = new(MemoryCapacity);
    private readonly Dictionary<(string Connection, string Person), Task<IImage?>> _inFlight = [];
    private readonly Lock _lock = new();
    private readonly PendingWork _pending = new();
    private readonly bool _sendsRequests;
    private int _generation;
    private PersonDescriptors? _listening;

    /// <param name="connection">The connection in use (<see cref="ConnectionService.Current"/>), or null.</param>
    /// <param name="store">Where pictures are kept between runs (the snapshot store).</param>
    /// <param name="time">The clock the cache ages run on.</param>
    /// <param name="decode">Turns PNG, JPEG or GIF bytes into a picture (tests pass their own); null when it cannot.</param>
    /// <param name="log">Where every refused request is logged (by kind and status only).</param>
    /// <param name="sendsRequests">False: no picture is read at all, not even from the cache (the startup probe).</param>
    /// <param name="decodeLarge">Turns stored bytes into a card's picture (tests pass their own); null when it cannot.</param>
    public AvatarSource(
        Func<ActiveConnection?> connection,
        IAvatarStore store,
        TimeProvider? time = null,
        Func<byte[], IImage?>? decode = null,
        IAppLog? log = null,
        bool sendsRequests = true,
        Func<byte[], IImage?>? decodeLarge = null)
    {
        _decodeLarge = decodeLarge ?? DecodeLarge;
        _sendsRequests = sendsRequests;
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _time = time ?? TimeProvider.System;
        _decode = decode ?? Decode;
        _log = log ?? NullAppLog.Instance;
    }

    /// <summary>How many loads are in flight.</summary>
    public int Pending => _pending.Count;

    /// <summary>Completes once no load is in flight (at once when none is).</summary>
    public Task WhenIdleAsync() => _pending.WhenIdleAsync();

    public event EventHandler<string>? DescriptorLearned;

    public PersonKey Resolve(PersonKey person)
    {
        ArgumentNullException.ThrowIfNull(person);
        if (_connection() is not { } connection)
        {
            return person;
        }

        Listen(connection.Descriptors);
        return connection.Descriptors.Fill(person);
    }

    public PersonFacts Facts(PersonKey person)
    {
        ArgumentNullException.ThrowIfNull(person);
        if (_connection() is not { } connection)
        {
            return PersonFacts.None;
        }

        var isMe = connection.UserId is { } me && PersonKey.IsSame(person.Id, me);
        return new PersonFacts(person.IsGroup ? null : connection.SignInNames.Find(person.Id), isMe);
    }

    public Task<IImage?> GetLargeAsync(PersonKey person, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(person);
        person = Resolve(person);
        return !_sendsRequests || _connection() is not { } connection || person.CacheId is null
            ? Task.FromResult<IImage?>(null)
            : _pending.TrackAsync(() => LoadLargeAsync(connection, person, cancellationToken));
    }

    // Tracked with the loads (WhenIdleAsync), so a screenshot of an open card waits for its picture.
    private async Task<IImage?> LoadLargeAsync(ActiveConnection connection, PersonKey person, CancellationToken cancellationToken)
    {
        try
        {
            var stored = await _store.GetAvatarAsync(connection.CacheKey, person.CacheId!, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return stored?.Image is { } bytes && AvatarClient.IsBitmap(bytes)
                ? await Task.Run(() => _decodeLarge(bytes), cancellationToken)
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A card without its large picture shows the small one, or the initials.
            return null;
        }
    }

    public IImage? Peek(PersonKey person)
    {
        ArgumentNullException.ThrowIfNull(person);
        person = Resolve(person);
        return _connection() is { } connection && person.CacheId is not null && _memory.TryGet(Key(connection, person), out var image)
            ? image
            : null;
    }

    public Task<IImage?> GetAsync(PersonKey person, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(person);
        person = Resolve(person);
        if (!_sendsRequests || _connection() is not { } connection || person.CacheId is null)
        {
            return Task.FromResult<IImage?>(null);
        }

        var key = Key(connection, person);
        if (_memory.TryGet(key, out var known))
        {
            return Task.FromResult(known);
        }

        Task<IImage?> load;
        lock (_lock)
        {
            if (!_inFlight.TryGetValue(key, out load!))
            {
                var descriptor = person.Descriptor!.Trim();
                load = _pending.TrackAsync(() => LoadAsync(connection, key, descriptor));
                if (!load.IsCompleted)
                {
                    _inFlight[key] = load;
                }
            }
        }

        // One caller giving up (scrolled away) does not stop the load the others share.
        return load.WaitAsync(cancellationToken);
    }

    public async Task ClearAsync(string connectionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionKey);

        // Loads already started keep their answer to themselves: a later generation stores and remembers nothing.
        Interlocked.Increment(ref _generation);
        lock (_lock)
        {
            foreach (var key in _inFlight.Keys.Where(k => k.Connection == connectionKey).ToList())
            {
                _inFlight.Remove(key);
            }
        }

        await _store.DeleteAvatarsAsync(connectionKey);
        _memory.RemoveConnection(connectionKey);
    }

    public void Dispose()
    {
        Listen(null);
        _gate.Dispose();
    }

    // Follows the connection in use: its descriptors' Learned becomes DescriptorLearned.
    private void Listen(PersonDescriptors? descriptors)
    {
        lock (_lock)
        {
            if (ReferenceEquals(_listening, descriptors))
            {
                return;
            }

            _listening?.Learned -= OnLearned;
            _listening = descriptors;
            _listening?.Learned += OnLearned;
        }
    }

    private void OnLearned(object? sender, string id) => DescriptorLearned?.Invoke(this, id);

    private static (string, string) Key(ActiveConnection connection, PersonKey person) =>
        (connection.CacheKey, person.CacheId!);

    private async Task<IImage?> LoadAsync(ActiveConnection connection, (string Connection, string Person) key, string descriptor)
    {
        var generation = Volatile.Read(ref _generation);
        try
        {
            var now = _time.GetUtcNow();
            var stored = await _store.GetAvatarAsync(key.Connection, key.Person);
            if (stored is not null && now - stored.FetchedAt < (stored.Image is null ? NoPictureMaxAge : PictureMaxAge))
            {
                return Remember(generation, key, stored.Image is { } bytes ? await DecodeAsync(bytes) : null);
            }

            if (IsSlowingDown(connection))
            {
                return null;
            }

            byte[]? picture;
            try
            {
                picture = await _gate.RunAsync(
                    async ct =>
                    {
                        if (IsSlowingDown(connection))
                        {
                            return null;
                        }

                        return await connection.Avatars.GetAvatarAsync(descriptor, ct);
                    },
                    CancellationToken.None);
                if (picture is null)
                {
                    return null;
                }
            }
            catch (AdoApiException ex) when (KeepsForADay(ex.Kind))
            {
                // Nothing to show for this person: no picture for a day.
                LogFailure(ex, descriptor);
                await StoreAsync(generation, key, null);
                return Remember(generation, key, null);
            }
            catch (AdoApiException ex)
            {
                // The token refused (401, 403, a sign-in page), offline, a server error, throttled: no picture for this
                // run only and nothing kept on disk, so a changed token or scope shows pictures at the next start.
                LogFailure(ex, descriptor);
                return Remember(generation, key, null);
            }

            var image = await DecodeAsync(picture);
            await StoreAsync(generation, key, image is null ? null : picture);
            return Remember(generation, key, image);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A picture is never worth an error: the database closing at exit, a decoder failing, anything.
            return null;
        }
        finally
        {
            lock (_lock)
            {
                if (generation == Volatile.Read(ref _generation))
                {
                    _inFlight.Remove(key);
                }
            }
        }
    }

    private Task StoreAsync(int generation, (string Connection, string Person) key, byte[]? image)
    {
        if (generation != Volatile.Read(ref _generation))
        {
            return Task.CompletedTask;
        }

        var now = _time.GetUtcNow();
        return _store.SetAvatarAsync(key.Connection, key.Person, image, now, now - PictureMaxAge, MaxStoredBytes);
    }

    private IImage? Remember(int generation, (string, string) key, IImage? image)
    {
        if (generation == Volatile.Read(ref _generation))
        {
            _memory.Set(key, image);
        }

        return image;
    }

    private Task<IImage?> DecodeAsync(byte[] bytes) =>
        AvatarClient.IsBitmap(bytes) ? Task.Run(() => _decode(bytes)) : Task.FromResult<IImage?>(null);

    private static Bitmap? Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return Bitmap.DecodeToWidth(stream, DecodeWidth, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    // At its own width when that is no more than a card needs, else down to it: never enlarged.
    private static Bitmap? DecodeLarge(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var full = new Bitmap(stream);
            if (full.PixelSize.Width <= CardDecodeWidth)
            {
                return full;
            }

            full.Dispose();
            stream.Position = 0;
            return Bitmap.DecodeToWidth(stream, CardDecodeWidth, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private bool IsSlowingDown(ActiveConnection connection)
    {
        if (connection.Http.LastRateLimit is not { } status)
        {
            return false;
        }

        var now = _time.GetUtcNow();
        if (status.RetryAfter is { } retryAfter && status.ObservedAt + retryAfter > now)
        {
            return true;
        }

        if (status is { Limit: > 0, Remaining: { } remaining } && remaining / status.Limit.Value < LowRemainingShare)
        {
            var until = status.Reset is { } reset && reset > status.ObservedAt ? reset : status.ObservedAt + TimeSpan.FromMinutes(5);
            return until > now;
        }

        return false;
    }

    /// <summary>
    /// Whether a failure means "no picture for this identity", kept for a day: 404, and <see cref="AdoErrorKind.Unexpected"/>,
    /// which the transport gives for any other 4xx but 401, 403 and 429 (a service identity's 400), a redirect, an answer
    /// it cannot read and a picture over the limit. A refusal of the token (401, 403, a sign-in page), throttling, a
    /// server or a network failure is not: it is kept for this run only.
    /// </summary>
    public static bool KeepsForADay(AdoErrorKind kind) => kind is AdoErrorKind.NotFound or AdoErrorKind.Unexpected;

    /// <summary>
    /// The identity's kind for the log: the descriptor's prefix before the first dot (<c>aad</c>, <c>s2s</c>,
    /// <c>vssgp</c>), lower case; <c>unknown</c> when there is none or it is not a short run of letters and digits, so
    /// nothing else of the descriptor can reach the log.
    /// </summary>
    public static string KindOf(string? descriptor)
    {
        var dot = descriptor?.IndexOf('.', StringComparison.Ordinal) ?? -1;
        if (dot is < 1 or > 8)
        {
            return "unknown";
        }

        var prefix = descriptor![..dot];
        return prefix.All(char.IsAsciiLetterOrDigit) ? prefix.ToLowerInvariant() : "unknown";
    }

    private static bool IsLogged(AdoErrorKind kind) =>
        kind is AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden or AdoErrorKind.SignInRequired or AdoErrorKind.Unexpected;

    private void LogFailure(AdoApiException ex, string descriptor)
    {
        if (!IsLogged(ex.Kind))
        {
            return;
        }

        var identity = KindOf(descriptor);
        int? code = ex.StatusCode is { } statusCode ? (int)statusCode : null;
        lock (_logged)
        {
            if (!_logged.Add((identity, ex.Kind, code)))
            {
                return;
            }
        }

        // The identity's kind, the error's kind and the status only: no token, no address, no descriptor.
        var status = code is { } value ? $", HTTP {value.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : string.Empty;
        _log.Warning("avatars", KeepsForADay(ex.Kind)
            ? $"Profile pictures: none for an identity of kind {identity} ({ex.Kind}{status}); initials are shown for a day."
            : $"Profile pictures: Azure DevOps refused one for an identity of kind {identity} ({ex.Kind}{status}); initials are shown until the next start.");
    }

    /// <summary>A small least-recently-used map, safe across threads.</summary>
    private sealed class Lru(int capacity)
    {
        private readonly Dictionary<(string, string), LinkedListNode<((string, string) Key, IImage? Image)>> _map = [];
        private readonly LinkedList<((string, string) Key, IImage? Image)> _order = new();
        private readonly Lock _lock = new();

        public bool TryGet((string, string) key, out IImage? image)
        {
            lock (_lock)
            {
                if (_map.TryGetValue(key, out var node))
                {
                    _order.Remove(node);
                    _order.AddFirst(node);
                    image = node.Value.Image;
                    return true;
                }

                image = null;
                return false;
            }
        }

        public void RemoveConnection(string connection)
        {
            lock (_lock)
            {
                foreach (var key in _map.Keys.Where(k => k.Item1 == connection).ToList())
                {
                    _order.Remove(_map[key]);
                    _map.Remove(key);
                }
            }
        }

        public void Set((string, string) key, IImage? image)
        {
            lock (_lock)
            {
                if (_map.Remove(key, out var old))
                {
                    _order.Remove(old);
                }

                _map[key] = _order.AddFirst((key, image));
                while (_map.Count > capacity && _order.Last is { } last)
                {
                    _order.RemoveLast();
                    _map.Remove(last.Value.Key);
                }
            }
        }
    }
}
