namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// From one deletion of what is stored for a project to the next. Every connection the project had in between shares it, also
/// one that a token, a team or a profile replaced: a read on its way there must not store its answer after the deletion.
/// </summary>
public sealed class StoredLifetime
{
    private readonly Action _end;

    public StoredLifetime()
    {
        // Never disposed: it has no timer and no handle, and whoever holds a connection may still ask for its token.
        var ended = new CancellationTokenSource();
        Ended = ended.Token;
        _end = ended.Cancel;
    }

    /// <summary>Cancelled once what is stored is being deleted.</summary>
    public CancellationToken Ended { get; }

    /// <summary>It ended because the app stopped working with the project, while it goes on with the organisation's others.</summary>
    public bool IsRemoved { get; internal set; }

    /// <summary>Nothing more is stored through these connections. Call it before deleting.</summary>
    public void End() => _end();
}
