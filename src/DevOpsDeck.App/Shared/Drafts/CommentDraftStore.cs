using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Shared.Logging;

namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>The drafts could not be written; the message says why, in words for the user.</summary>
public sealed class DraftsNotSavedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The comments written and not published, one file per connection under <c>drafts/</c> in the data folder. They are the
/// user's own words and exist nowhere else, so nothing but the user takes them away: Clear stored lists leaves them, and
/// only Disconnect deletes them (saying how many first).
/// </summary>
/// <param name="folder">The drafts folder; null keeps them in memory (tests).</param>
/// <param name="time">The clock, for the name of a file set aside.</param>
/// <param name="log">Gets no text, title or file name of a draft.</param>
public sealed class CommentDraftStore(string? folder, TimeProvider time, IAppLog log)
{
    private readonly Dictionary<string, ConnectionDrafts> _connections = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The drafts of the connection <paramref name="cacheKey"/> (<c>ActiveConnection.CacheKey</c>); always the same object.</summary>
    public ConnectionDrafts For(string cacheKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(cacheKey);
        if (!_connections.TryGetValue(cacheKey, out var drafts))
        {
            // The organisation's address stays out of the file's name: hashed, in one case.
            var name = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey.ToLowerInvariant())))[..16];
            drafts = new ConnectionDrafts(folder is null ? null : Path.Combine(folder, name + ".json"), time, log);
            _connections[cacheKey] = drafts;
        }

        return drafts;
    }
}
