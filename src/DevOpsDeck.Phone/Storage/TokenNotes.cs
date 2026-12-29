using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Storage;

/// <summary>A part of the app as a check of the stored token found it.</summary>
/// <param name="Name">The part, in the check's words.</param>
/// <param name="State">What the token gives of it.</param>
/// <param name="At">When that was found: older than the check when a later one could not tell.</param>
/// <param name="Detail">The check's words about what is missing, or null.</param>
public sealed record KeptPart(string Name, PartState State, DateTimeOffset At, string? Detail);

/// <summary>What the last check of the stored token that could tell anything found. Never the token.</summary>
/// <param name="At">When.</param>
/// <param name="UserName">Whose token it is; null when it was not accepted.</param>
/// <param name="IsRefused">Azure DevOps did not accept the token.</param>
/// <param name="Parts">What it reads; none when it was not accepted.</param>
public sealed record KeptCheck(DateTimeOffset At, string? UserName, bool IsRefused, IReadOnlyList<KeptPart> Parts);

/// <summary>The last time a write of one kind went through or was refused.</summary>
/// <param name="Line">Which write: <see cref="Requests.PhoneRequest.For"/> of its line, as two lines can share a client's method. Never what was sent.</param>
/// <param name="At">When.</param>
/// <param name="Worked">Azure DevOps took it; false: it refused it.</param>
public sealed record KeptWrite(string Line, DateTimeOffset At, bool Worked);

/// <summary>What is known about the token on the phone. It goes with the token: a new one has none of it.</summary>
public sealed record TokenNotes
{
    public KeptCheck? Check { get; init; }

    public IReadOnlyList<KeptWrite> Writes { get; init; } = [];

    /// <summary>
    /// Whether the last write that needs <see cref="Writing.WriteScopes.Threads"/> was refused and no check was made since. It is what the
    /// app knows of the token; it never says more than that.
    /// </summary>
    internal bool WasThreadWriteRefused =>
        Writes.Where(w => Requests.PhoneWrites.NeedThreads.Contains(w.Line)).MaxBy(w => w.At) is { Worked: false } last
        && !(Check?.At > last.At);
}
