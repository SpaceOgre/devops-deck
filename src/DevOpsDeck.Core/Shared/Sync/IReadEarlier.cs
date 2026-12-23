namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// A value of a <see cref="SyncSource{T}"/> part of which another list may have read a moment before: then "Updated" and
/// everything that asks how old the value is go by that part.
/// </summary>
public interface IReadEarlier
{
    /// <summary>When its oldest part was read; null when this refresh read all of it.</summary>
    DateTimeOffset? ReadAt { get; }
}
