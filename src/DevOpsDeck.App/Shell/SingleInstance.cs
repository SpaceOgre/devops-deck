using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Notifications;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// What a second start asks of the running instance: show the window, and for a click on a toast that started the second
/// process, open what the click asks for (its arguments, checked by <see cref="NotificationActivation.TryParse"/>).
/// </summary>
/// <param name="ClickArguments">A toast click's arguments, already accepted, or null to only show the window.</param>
public sealed record InstanceRequest(string? ClickArguments);

/// <summary>
/// The one message a second start sends over the pipe: a fixed, versioned line of printable ASCII, at most
/// <see cref="MaxLength"/> bytes: <c>DevOpsDeck/1 show</c>, or <c>DevOpsDeck/1 open kind=…&amp;item=…</c>. Nothing from
/// another process is trusted: anything else, also a click's arguments <see cref="NotificationActivation.TryParse"/>
/// refuses, is dropped.
/// </summary>
public static class InstanceMessage
{
    /// <summary>The longest message read (a longer one is refused whole).</summary>
    public const int MaxLength = 512;

    private const string Prefix = "DevOpsDeck/1 ";
    private const string ShowVerb = "show";
    private const string OpenVerb = "open ";

    /// <summary>Show the window.</summary>
    public static string Show => Prefix + ShowVerb;

    /// <summary>Show the window and open what a toast's click asks for; null when the arguments are not accepted.</summary>
    public static string? Open(string? clickArguments) =>
        NotificationActivation.TryParse(clickArguments, out _) ? Prefix + OpenVerb + clickArguments : null;

    /// <summary>Reads a message; false (nothing done) for anything but the two shapes.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out InstanceRequest? request)
    {
        request = null;
        if (text is null || text.Length > MaxLength || !text.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var c in text)
        {
            if (c is < ' ' or > '~')
            {
                return false;
            }
        }

        var rest = text[Prefix.Length..];
        if (string.Equals(rest, ShowVerb, StringComparison.Ordinal))
        {
            request = new InstanceRequest(null);
            return true;
        }

        if (rest.StartsWith(OpenVerb, StringComparison.Ordinal) && NotificationActivation.TryParse(rest[OpenVerb.Length..], out _))
        {
            request = new InstanceRequest(rest[OpenVerb.Length..]);
            return true;
        }

        return false;
    }
}

/// <summary>
/// One running instance per user and Windows session: the first start creates the named mutex <c>Local\{identity}</c> and
/// listens on a named pipe; a later start finds the mutex taken, sends one <see cref="InstanceMessage"/> and exits. The
/// pipe is the current user's only (<see cref="PipeOptions.CurrentUserOnly"/>: Windows refuses other users, and a client
/// checks that the server is the same user) and its name carries the session id and a hash of the user name, so another
/// user, or the same user in another session, never reaches this instance (each session has its own instance: <c>Local\</c>
/// mutexes are per session). Fixture mode, the gallery, screenshots and the probes never take part (see
/// <see cref="TakesPart"/>).
/// </summary>
public sealed class SingleInstance : IDisposable
{
    /// <summary>The app's own identity (its mutex and pipe).</summary>
    public const string AppIdentity = "DevOpsDeck.Instance";

    /// <summary>How long a second start tries to reach the first (it may be starting itself).</summary>
    public static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5);

    // How long the listener waits for a connected client's message.
    private static readonly TimeSpan _readTimeout = TimeSpan.FromSeconds(2);

    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly List<InstanceRequest> _pending = [];
    private Action<InstanceRequest>? _received;
    private bool _disposed;

    private SingleInstance(Mutex mutex, string pipeName)
    {
        _mutex = mutex;
        _pipeName = pipeName;
    }

    /// <summary>Where a refused message or a failed listener is noted (the app's log once it exists; claimed before it does).</summary>
    public IAppLog Log { get; set; } = NullAppLog.Instance;

    /// <summary>
    /// Whether a run with <paramref name="arguments"/> takes part: only an ordinary start (with or without
    /// <c>-ToastActivated</c>, <c>--view</c>, <c>--action</c> or <c>--theme</c>). Fixture mode, <c>--gallery</c>,
    /// <c>--screenshot</c>, <c>--startup-probe</c>, <c>--timing-probe</c>, <c>--unregister</c> and the check verbs neither
    /// hand over to a running instance nor make one hand over to them, so agents can run several fixture instances at once.
    /// </summary>
    public static bool TakesPart(IReadOnlyList<string> args, AppArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments.FixturesPath is null
            && arguments.Gallery == Shared.Design.Gallery.GalleryPage.None
            && arguments.ScreenshotPath is null
            && !arguments.Unregister
            && StartupProbe.ReadOutputPath(args) is null
            && TimingProbe.ReadOutputPath(args) is null
            && !args.Any(a => a.StartsWith("--", StringComparison.Ordinal) && a.EndsWith("-check", StringComparison.Ordinal));
    }

    /// <summary>The pipe's name for <paramref name="identity"/>: per Windows session and per user.</summary>
    public static string PipeName(string identity)
    {
        var user = $"{Environment.UserDomainName}\\{Environment.UserName}";
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(user)).AsSpan(0, 8));
        return $"{identity}.{Process.GetCurrentProcess().SessionId}.{hash}";
    }

    /// <summary>
    /// Claims <paramref name="identity"/> for this process and starts listening, or returns null when another process of
    /// this user and session holds it. Requests that arrive before <see cref="Attach"/> are kept for it.
    /// </summary>
    public static SingleInstance? TryClaim(string identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        // Only whether the object already exists counts (no ownership, so no thread affinity): it exists while a process
        // holds a handle to it and goes with the last handle, so a crashed instance leaves nothing that blocks the next.
        var mutex = new Mutex(initiallyOwned: false, $@"Local\{identity}", out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            return null;
        }

        var instance = new SingleInstance(mutex, PipeName(identity));
        _ = Task.Run(instance.ListenAsync);
        return instance;
    }

    /// <summary>
    /// Sends <paramref name="message"/> to the instance holding <paramref name="identity"/>; false when none answered within
    /// <paramref name="timeout"/> (it may be hung, or exiting).
    /// </summary>
    public static bool Send(string identity, string message, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(message);
        var bytes = Encoding.ASCII.GetBytes(message);
        if (bytes.Length > InstanceMessage.MaxLength)
        {
            return false;
        }

        try
        {
            using var client = new NamedPipeClientStream(".", PipeName(identity), PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)timeout.TotalMilliseconds);
            client.Write(bytes);
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Where requests go from now on (on a pipe thread: post them to the UI thread); hands over those kept so far.</summary>
    public void Attach(Action<InstanceRequest> received)
    {
        ArgumentNullException.ThrowIfNull(received);
        InstanceRequest[] kept;
        lock (_gate)
        {
            _received = received;
            kept = [.. _pending];
            _pending.Clear();
        }

        foreach (var request in kept)
        {
            received(request);
        }
    }

    /// <summary>Stops listening and closes the mutex (exit); Windows closes it too when the process ends.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stop.Cancel();
        _mutex.Dispose();
    }

    private async Task ListenAsync()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The name is taken (by something else of this user): a second start then cannot reach this instance and
                // starts as before. Said once; nothing else changes.
                Log.Warning("app", $"Listening for a second start failed: {ex.GetType().Name}.");
                return;
            }

            await using (server)
            {
                try
                {
                    await server.WaitForConnectionAsync(token);
                    using var read = CancellationTokenSource.CreateLinkedTokenSource(token);
                    read.CancelAfter(_readTimeout);
                    var text = await ReadMessageAsync(server, read.Token);
                    if (InstanceMessage.TryParse(text, out var request))
                    {
                        Deliver(request);
                    }
                    else
                    {
                        Log.Warning("app", "A second start sent a message the app does not accept; it did nothing.");
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
                {
                    // A client that went away or sent nothing in time: wait for the next.
                }
            }
        }
    }

    // At most MaxLength bytes, until the client closes its end; null when longer or holding anything but printable ASCII.
    private static async Task<string?> ReadMessageAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[InstanceMessage.MaxLength + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken);
            if (n == 0)
            {
                break;
            }

            length += n;
        }

        if (length > InstanceMessage.MaxLength || buffer.AsSpan(0, length).ContainsAnyExceptInRange((byte)' ', (byte)'~'))
        {
            return null;
        }

        return Encoding.ASCII.GetString(buffer, 0, length);
    }

    private void Deliver(InstanceRequest request)
    {
        Action<InstanceRequest>? received;
        lock (_gate)
        {
            received = _received;
            if (received is null)
            {
                _pending.Add(request);
                return;
            }
        }

        received(request);
    }
}
