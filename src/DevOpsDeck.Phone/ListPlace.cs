namespace DevOpsDeck.Phone;

/// <summary>A part of a list and where it is, from the list's top.</summary>
public readonly record struct PlacedPart(string Name, double Top, double Height);

/// <summary>Where a list is scrolled to once parts of it were taken away, so what the person looks at does not jump.</summary>
public static class ListPlace
{
    /// <summary>
    /// The new offset: the first part in sight that is still there stays where it was. When all that was in sight went, the
    /// part <paramref name="nearest"/> is at the top. The caller keeps it within the list's ends.
    /// </summary>
    public static double After(IReadOnlyList<PlacedPart> before, double offset, double viewport, IReadOnlyList<PlacedPart> after, string? nearest)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var now = after.ToDictionary(p => p.Name, p => p.Top);
        foreach (var part in before.Where(p => p.Top + p.Height > offset && p.Top < offset + viewport))
        {
            if (now.TryGetValue(part.Name, out var top))
            {
                return Math.Max(0, offset + top - part.Top);
            }
        }

        return nearest is not null && now.TryGetValue(nearest, out var at) ? at : 0;
    }
}
