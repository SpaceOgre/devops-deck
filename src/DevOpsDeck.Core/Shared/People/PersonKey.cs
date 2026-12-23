namespace DevOpsDeck.App.Shared.People;

/// <summary>
/// Who an avatar shows: the identity's id (what its picture is kept by), its subject descriptor (what its picture is read
/// by; null when Azure DevOps sent none), the name shown (its initials and tooltip) and whether it is a group (a group
/// shows <c>Icon.Group</c> and never reads a picture). View models hold this, never a picture: the <c>Avatar</c> control
/// asks the <see cref="IAvatarSource"/>.
/// </summary>
/// <param name="Id">The identity id (a GUID as Azure DevOps sends it), or null.</param>
/// <param name="Name">The display name.</param>
/// <param name="IsGroup">Whether the identity is a group or team.</param>
/// <param name="Descriptor">The subject descriptor (<c>aad.…</c>) as Azure DevOps sent it, or null.</param>
public sealed record PersonKey(string? Id, string Name, bool IsGroup = false, string? Descriptor = null)
{
    /// <summary>A person known by name only: initials, no picture.</summary>
    public static PersonKey NameOnly(string name) => new(null, name);

    /// <summary>A person from an id that may be missing or empty.</summary>
    public static PersonKey Of(Guid? id, string name, bool isGroup = false, string? descriptor = null) =>
        new(id is { } value && value != Guid.Empty ? value.ToString("D") : null, name, isGroup, descriptor);

    /// <summary>Whether an identity id, a text as Azure DevOps sends it, is <paramref name="id"/>.</summary>
    public static bool IsSame(string? identity, Guid id) => Guid.TryParse(identity, out var parsed) && parsed == id;

    /// <summary>
    /// Whether a picture may be read for it: a descriptor, and not a group. A person without one shows initials and
    /// costs no request (a bare id does not give a picture).
    /// </summary>
    public bool HasPicture => !IsGroup && !string.IsNullOrWhiteSpace(Descriptor);

    /// <summary>
    /// What its picture is kept by in the caches: the id when there is one (lower case), because Graph documents that a
    /// descriptor can change while the id does not; else the descriptor as sent (base64 text, so its case is kept).
    /// Null when it has no picture.
    /// </summary>
    public string? CacheId =>
        !HasPicture ? null
        : !string.IsNullOrWhiteSpace(Id) ? Id.Trim().ToLowerInvariant()
        : Descriptor!.Trim();

    /// <summary>
    /// The initials shown when there is no picture: the first letters of the first and last word of the name
    /// (<c>Robin Sample</c> → <c>RS</c>, <c>Robin</c> → <c>R</c>), upper case; <c>?</c> when the name has no letter or
    /// digit. Brackets, backslashes and punctuation around words are skipped (<c>[Sample Project]\Release
    /// approvers</c> → <c>SA</c>).
    /// </summary>
    public static string InitialsOf(string? name)
    {
        var words = (name ?? string.Empty)
            .Split([' ', '\t', '\\', '/', '[', ']', '(', ')', '.', ',', '-', '_', '@'], StringSplitOptions.RemoveEmptyEntries)
            .Select(FirstLetter)
            .Where(c => c is not null)
            .Select(c => c!.Value)
            .ToList();
        return words.Count switch
        {
            0 => "?",
            1 => char.ToUpperInvariant(words[0]).ToString(),
            _ => string.Concat(char.ToUpperInvariant(words[0]), char.ToUpperInvariant(words[^1])),
        };

        static char? FirstLetter(string word)
        {
            foreach (var c in word)
            {
                if (char.IsLetterOrDigit(c))
                {
                    return c;
                }
            }

            return null;
        }
    }
}
