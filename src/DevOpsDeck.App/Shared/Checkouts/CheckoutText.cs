namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// The line under a diff's header: <see cref="Text"/> in the warning colour when <see cref="IsWarning"/>, else in the
/// secondary colour with <see cref="Good"/> after it in the success colour.
/// </summary>
public sealed record CheckoutLine(string Text, string? Good = null, bool IsWarning = false);

/// <summary>The words for a checkout, a folder's state and a file's.</summary>
public static class CheckoutText
{
    public const string SameVersion = "Same version as here";

    /// <summary>The line under a diff's header, or null without a link.</summary>
    /// <param name="ofCommit">The diff is a commit's: the file is compared with that commit's version.</param>
    /// <param name="fromFork">The pull request's branch is in a fork: a local branch of that name is not it.</param>
    public static CheckoutLine? Line(Checkout checkout, LocalFile? file, string? sourceBranch, int? line, bool ofCommit = false, bool fromFork = false)
    {
        ArgumentNullException.ThrowIfNull(checkout);
        if (checkout.State == CheckoutState.NotLinked || checkout.Folder is not { } folder)
        {
            return null;
        }

        if (checkout.State == CheckoutState.Broken)
        {
            return new CheckoutLine(Problem(folder, checkout.Problem), IsWarning: true);
        }

        var mayNotMatch = line is { } at ? $" Line {at} may not match." : " Its lines may not match.";
        var version = ofCommit ? "this commit's version" : "the pull request's version";
        var place = checkout.OnBranch ? $"{folder}, on {checkout.Branch}."
            : checkout.IsDetached ? $"{folder} is not on a branch."
            : checkout.Branch is not { } branch ? $"{folder}: its branch could not be read."
            : fromFork ? $"{folder} is on {branch}. This pull request's branch is in a fork."
            : $"{folder} is on {branch}, not {sourceBranch}.";
        return file?.State switch
        {
            LocalFileState.Same => new CheckoutLine(place + " ", SameVersion),
            LocalFileState.Missing => new CheckoutLine($"{place} This file is not in your folder.", IsWarning: true),
            LocalFileState.Refused => new CheckoutLine($"{place} This file's path cannot be opened.", IsWarning: true),
            LocalFileState.Folder => new CheckoutLine($"{place} This path is a folder in yours.", IsWarning: true),
            LocalFileState.Differs when checkout.OnBranch =>
                new CheckoutLine($"{place} This file differs from {version}.{mayNotMatch}", IsWarning: true),
            LocalFileState.Differs or LocalFileState.Unknown or null when checkout.OnBranch => new CheckoutLine(place),
            LocalFileState.Differs or LocalFileState.Unknown or null => new CheckoutLine(place + mayNotMatch, IsWarning: true),
        };
    }

    /// <summary>Why a linked folder cannot be used.</summary>
    public static string Problem(string folder, FolderCheck? check) => check?.State switch
    {
        FolderCheckState.Missing => $"{folder} no longer exists.",
        FolderCheckState.NotGit => $"{folder} has no .git.",
        FolderCheckState.OtherRepository => $"{folder} is another repository now.",
        FolderCheckState.TooSlow => $"{folder} did not answer in time.",
        FolderCheckState.Ok or FolderCheckState.Unreadable or null => $"{folder} could not be read.",
    };

    /// <summary>The second line of a Settings row and the dialog's result: <c>On main, with 3 worktrees</c>.</summary>
    public static string Branch(FolderCheck check, string joiner = ", ")
    {
        ArgumentNullException.ThrowIfNull(check);
        var branch = check.IsDetached ? "Not on a branch" : check.Branch is { } name ? $"On {name}" : "Branch unknown";
        return check.Worktrees switch
        {
            <= 0 => branch,
            1 => $"{branch}{joiner}1 worktree",
            var count => $"{branch}{joiner}{count} worktrees",
        };
    }
}
