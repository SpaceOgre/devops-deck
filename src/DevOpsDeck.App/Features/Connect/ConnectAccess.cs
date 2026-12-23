using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Connect;

/// <summary>
/// What a token that is not saved yet will not give in the project picked: checked once per project, with the reads of
/// Settings' check (<see cref="TokenAccess.CheckAsync(ActiveConnection, CancellationToken)"/>). It never keeps anybody from going on.
/// </summary>
public sealed partial class ConnectAccess : ObservableObject
{
    /// <summary>The check, once it has ended, for the connection to keep.</summary>
    public TokenCheck? Result { get; private set; }

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    /// <summary>What will be missing, in a sentence; null when nothing the check saw is.</summary>
    [ObservableProperty]
    public partial string? Missing { get; private set; }

    /// <summary>The check's other outcome: nothing it could check is missing, or why it could not check.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>"Why?": each scope that is missing, and what to do about it.</summary>
    [ObservableProperty]
    public partial string? Why { get; private set; }

    [ObservableProperty]
    public partial bool ShowsWhy { get; private set; }

    [RelayCommand]
    public void ToggleWhy() => ShowsWhy = !ShowsWhy;

    internal void Clear() => (Result, IsChecking, Missing, Note, Why, ShowsWhy) = (null, false, null, null, null, false);

    internal async Task CheckAsync(TokenAccess access, ActiveConnection candidate, CancellationToken stop)
    {
        IsChecking = true;
        TokenCheck? check = null;
        try
        {
            check = await access.CheckAsync(candidate, stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Another project was picked, or the page was left.
        }

        if (stop.IsCancellationRequested || check is null)
        {
            return;
        }

        IsChecking = false;
        Result = check;
        var missing = check.Results.Where(r => r.Seen == ScopeSeen.Refused).Select(r => r.Scope).ToList();
        if (missing.Count > 0)
        {
            Missing = $"{WordText.Capital(WordText.Join([.. missing.Select(s => s.Gives)]))} will be missing.";
            Why = $"{string.Join('\n', missing.Select(s => $"{s.Label}: without it, {s.Without}"))}\n"
                + "The token lacks this, or your account lacks the permission. You can go on, and add it to the token later: it is in Settings › Connection.";
        }
        else
        {
            Note = check.TokenProblem is not null || check.Results.Any(r => r.Seen == ScopeSeen.CouldNotCheck)
                ? "What the token can do could not all be checked. Settings › Connection can check it again."
                : "Everything the app could check works.";
        }
    }
}
