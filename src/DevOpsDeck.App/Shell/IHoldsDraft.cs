namespace DevOpsDeck.App.Shell;

/// <summary>
/// A page view model that can hold changes not yet applied (Settings › Team profile's draft): before the app exits the window
/// asks whether to discard them (<see cref="ExitGuard.AskBeforeExit"/>).
/// </summary>
public interface IHoldsDraft
{
    /// <summary>What the unapplied changes would change, in words; null when there are none.</summary>
    string? UnappliedChanges { get; }

    /// <summary>Shows where the changes are (the tab), so the user can apply them.</summary>
    void ShowDraft();

    /// <summary>Drops the changes.</summary>
    void DiscardDraft();
}
