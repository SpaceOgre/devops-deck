namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// What "Set auto-complete" asks Azure DevOps to do after the merge when the pull request has no completion options of
/// its own: the user's choice in Settings ("Pull requests"), saved as <c>autoComplete</c> in <c>settings.json</c>
/// (per user, not in a profile). An older file without it reads as <see cref="Default"/>.
/// </summary>
/// <param name="DeleteSourceBranch">Delete the source branch after completing (default on).</param>
/// <param name="TransitionWorkItems">Complete linked work items after merging (default off).</param>
public sealed record AutoCompleteDefaults(bool DeleteSourceBranch = true, bool TransitionWorkItems = false)
{
    public static AutoCompleteDefaults Default { get; } = new();
}
