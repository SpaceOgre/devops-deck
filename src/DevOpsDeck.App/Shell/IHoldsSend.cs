namespace DevOpsDeck.App.Shell;

/// <summary>
/// A page view model that can hold a change it has not yet sent but will by itself (the Backlog view's move, waiting out
/// its pause). The window sends it before the app exits (<see cref="ExitGuard.SendBeforeExit"/>).
/// </summary>
public interface IHoldsSend
{
    /// <summary>Whether something is still to be sent or being sent.</summary>
    bool HasUnsent { get; }

    /// <summary>What is not yet sent, in words: <c>the move of User Story 4165</c>.</summary>
    string Unsent { get; }

    /// <summary>
    /// How far a send of many requests has come (<c>3 of 12</c>): a close waits as long as this changes, and gives up
    /// after <see cref="ExitGuard.ExitStallLimit"/> without a change. Null when what is held is given up on after
    /// <see cref="ExitGuard.ExitSendLimit"/>.
    /// </summary>
    string? Progress { get; }

    /// <summary>What the request under way changes, in words, while <see cref="Progress"/> is given; else null.</summary>
    string? InFlight { get; }

    /// <summary>Raised when <see cref="Progress"/> changed.</summary>
    event EventHandler? ProgressChanged;

    /// <summary>Sends it now; false when it could not be sent.</summary>
    Task<bool> SendNowAsync();
}
