namespace DevOpsDeck.Phone.PullRequests;

/// <summary>One thing the dots of a file offer.</summary>
/// <param name="Words">What it says, which is also what a screen reader says.</param>
/// <param name="Icon">The icon's key.</param>
/// <param name="Run">Does it, after the sheet has closed.</param>
public sealed record FileMenuItem(string Words, string Icon, Action Run);

/// <summary>What the dots over a file or a log open.</summary>
/// <param name="Title">What the file is of: a pull request, a repository and branch, a run.</param>
public sealed record FileMenu(string Title, IReadOnlyList<FileMenuItem> Items);
