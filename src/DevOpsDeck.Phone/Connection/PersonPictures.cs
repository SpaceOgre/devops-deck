using System.Collections.Concurrent;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Connection;

/// <summary>
/// People's pictures, for the avatars on screen: one request per person, at most <see cref="AtOnce"/> at a time, kept in
/// memory while the app runs and never stored. A token that may not read them (the scope is optional) is asked once, not
/// once per person. Every failure is "no picture": the initials stay.
/// </summary>
public sealed class PersonPictures : IDisposable
{
    private const int AtOnce = 3;

    private readonly ActiveConnection _connection;
    private readonly RequestGate _gate = new(AtOnce);
    private readonly ConcurrentDictionary<string, Task<byte[]?>> _pictures = new(StringComparer.Ordinal);
    private volatile bool _refused;

    internal PersonPictures(ActiveConnection connection) => _connection = connection;

    /// <summary>
    /// Raised with a person's id, on any thread, when an answer said where their picture is: rows drawn from the stored
    /// lists know their people by id only.
    /// </summary>
    public event EventHandler<string> Learned
    {
        add => _connection.Descriptors.Learned += value;
        remove => _connection.Descriptors.Learned -= value;
    }

    /// <summary>The picture's bytes (PNG, JPEG or GIF), or null: the initials are shown.</summary>
    public Task<byte[]?> GetAsync(PersonKey person)
    {
        ArgumentNullException.ThrowIfNull(person);
        var known = _connection.Descriptors.Fill(person);
        return _refused || !known.HasPicture ? Task.FromResult<byte[]?>(null) : _pictures.GetOrAdd(known.Descriptor!, ReadAsync);
    }

    public void Dispose() => _gate.Dispose();

    private async Task<byte[]?> ReadAsync(string descriptor)
    {
        try
        {
            return await _gate.RunAsync(
                ct => _refused ? Task.FromResult<byte[]?>(null) : ReadOneAsync(descriptor, ct), CancellationToken.None);
        }
        catch (AdoApiException ex)
        {
            if (ex.Kind is AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired or AdoErrorKind.RateLimited)
            {
                _refused = true;
            }
            else if (ex.Kind == AdoErrorKind.Network)
            {
                // Asked again the next time the person is shown.
                _pictures.TryRemove(descriptor, out _);
            }

            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    private async Task<byte[]?> ReadOneAsync(string descriptor, CancellationToken cancellationToken) =>
        await _connection.Avatars.GetAvatarAsync(descriptor, cancellationToken);
}
