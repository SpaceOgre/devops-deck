using Avalonia.Media;

namespace DevOpsDeck.App.Shared.People;

/// <summary>
/// Gives the picture of a person on the connection in use, read through Microsoft's Graph avatar API
/// (<c>https://vssps.dev.azure.com/{organisation}/_apis/graph/Subjects/{descriptor}/avatars</c>) and kept in memory and in
/// <c>snapshots.db</c>. The
/// <c>Avatar</c> control asks it once the avatar is on screen; nothing else reads pictures. Every failure is "no
/// picture" (null): the avatar keeps its initials, and nothing is reported.
/// </summary>
public interface IAvatarSource
{
    /// <summary>
    /// Raised with a person's id (lower case) when the connection learns their subject descriptor (see
    /// <see cref="PersonDescriptors"/>), on any thread: an avatar shown without a picture for want of one asks again.
    /// </summary>
    event EventHandler<string>? DescriptorLearned;

    /// <summary>
    /// <paramref name="person"/> with the descriptor the connection learned for its id when it came without one
    /// (never built from the id); else as it is.
    /// </summary>
    PersonKey Resolve(PersonKey person);

    /// <summary>The picture when it is already decoded in memory, else null (no request is started).</summary>
    IImage? Peek(PersonKey person);

    /// <summary>The picture, or null for no picture (no descriptor, a group, no connection, any failure).</summary>
    Task<IImage?> GetAsync(PersonKey person, CancellationToken cancellationToken);

    /// <summary>
    /// What a person's card shows beyond the name, from what the connection already holds (no request): the sign-in name
    /// an answer carried for the person's id (<see cref="PersonSignInNames"/>; never for a group), and whether it is the
    /// signed-in user.
    /// </summary>
    PersonFacts Facts(PersonKey person);

    /// <summary>
    /// The picture as large as a person's card shows it (<c>AvatarSource.CardDecodeWidth</c>, never larger than what was
    /// read), decoded from the bytes already kept in <c>snapshots.db</c>; null when none are kept. Never sends a request
    /// and keeps nothing in memory: the card holds it while it is open.
    /// </summary>
    Task<IImage?> GetLargeAsync(PersonKey person, CancellationToken cancellationToken);

    /// <summary>
    /// Forgets every picture (and "no picture") of the connection <paramref name="connectionKey"/>
    /// (<c>ActiveConnection.CacheKey</c>): in memory and in <c>snapshots.db</c>; a load already started keeps its answer
    /// to itself. The next avatar shown asks again.
    /// </summary>
    Task ClearAsync(string connectionKey);
}
