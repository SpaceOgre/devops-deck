using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Access;

/// <summary>
/// The rule of when something is left out for lack of access: the same list's main read refused
/// (<see cref="AccessArea.IsRefusedBy"/>) <see cref="Needed"/> times in a row. Anything else that list's read ends with, a
/// success or another failure, starts the count again, and so does <see cref="Forget"/>. Holds no clock and sends nothing.
/// </summary>
public sealed class AccessRefusals
{
    /// <summary>How many refusals in a row count: one alone may be a permission that is just being changed.</summary>
    public const int Needed = 2;

    private readonly Dictionary<string, (AccessArea Area, int Refusals)> _counts = new(StringComparer.Ordinal);

    /// <summary>
    /// Takes the end of one read of the list <paramref name="source"/> (<paramref name="failure"/> null: it was read, or it
    /// failed for a reason that is not Azure DevOps'). True once, on the refusal that makes it <see cref="Needed"/>.
    /// </summary>
    public bool Ended(string source, AccessArea area, AdoApiException? failure)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(area);
        if (!area.IsRefusedBy(failure))
        {
            _counts.Remove(source);
            return false;
        }

        var count = _counts.GetValueOrDefault(source).Refusals + 1;
        _counts[source] = (area, count);
        return count == Needed;
    }

    /// <summary>
    /// Forgets the counts of every list of <paramref name="area"/>, so <see cref="Needed"/> new refusals count again: it was
    /// shown again, or what they led to could not be decided.
    /// </summary>
    public void Forget(AccessArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        foreach (var source in _counts.Where(c => c.Value.Area == area).Select(c => c.Key).ToList())
        {
            _counts.Remove(source);
        }
    }

    /// <summary>Forgets every count: another connection or token.</summary>
    public void Clear() => _counts.Clear();
}
