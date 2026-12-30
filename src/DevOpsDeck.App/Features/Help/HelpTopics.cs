using System.Globalization;
using System.Text;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Features.Help;

/// <summary>One help topic: its id (the item's id, <c>help:deploy-targets</c>), title, one-line summary and its file.</summary>
/// <param name="Id">The topic's id: lower case and hyphens, the file's name without <c>.md</c>.</param>
/// <param name="Title">Its title, as the tab, the palette and the index show it.</param>
/// <param name="Summary">One line on what it covers, for the index and the palette.</param>
/// <param name="File">Its Markdown file in <c>Features/Help/Topics/</c>, embedded in the app.</param>
public sealed record HelpTopic(string Id, string Title, string Summary, string File);

/// <summary>
/// The help topics the app ships: the index (<see cref="All"/>), each topic's text and its pictures, read from the app's
/// own embedded resources (so Native AOT and a single folder still work). Nothing is read before a topic is opened, and
/// nothing is ever read from disk or the network.
/// </summary>
public static class HelpTopics
{
    /// <summary>The topic that lists the others (the palette's "Help"); generated from <see cref="All"/>, no file.</summary>
    public const string IndexId = "index";

    /// <summary>The index topic's title.</summary>
    public const string IndexTitle = "Help";

    /// <summary>"Deploy targets and deploying".</summary>
    public const string DeployTargetsId = "deploy-targets";

    /// <summary>"The team profile".</summary>
    public const string TeamProfileId = "team-profile";

    /// <summary>"The merge queue".</summary>
    public const string MergeQueueId = "merge-queue";

    /// <summary>"Sent at once, and Undo".</summary>
    public const string SentAtOnceId = "sent-at-once";

    /// <summary>"Open files in your editor".</summary>
    public const string OpenInEditorId = "open-in-editor";

    /// <summary>"General settings".</summary>
    public const string GeneralSettingsId = "general-settings";

    /// <summary>"Notifications".</summary>
    public const string NotificationsId = "notifications";

    /// <summary>"Your token".</summary>
    public const string YourTokenId = "your-token";

    /// <summary>"What is stored, and where".</summary>
    public const string WhatIsStoredId = "what-is-stored";

    /// <summary>The prefix of a topic's embedded file (<c>help/deploy-targets.md</c>).</summary>
    public const string ResourcePrefix = "help/";

    /// <summary>The prefix of a picture's embedded file (<c>help/pictures/deploy-dialog.png</c>).</summary>
    public const string PictureResourcePrefix = "help/pictures/";

    /// <summary>The topics, in the index's order.</summary>
    public static IReadOnlyList<HelpTopic> All { get; } =
    [
        new("my-work", "My work and fresh lists",
            "Failed runs that leave or are hidden, what stays open, and how soon changes show.",
            "my-work.md"),
        new("finding", "Finding and opening",
            "Ctrl+K, pasted links and numbers, searching Azure DevOps, and the main area.",
            "finding.md"),
        new("several-projects", "Several projects",
            "Up to four projects together: adding one, what needs you, and which project a page shows.",
            "several-projects.md"),
        new("sprints-and-backlog", "Sprints, backlog and plan",
            "Levels, moving and ordering stories, and planning a sprint as a draft.",
            "sprints-and-backlog.md"),
        new("editing-items", "Editing work items and your texts",
            "The edit form, HTML as Markdown, your own comments and descriptions, and changes made by others.",
            "editing-items.md"),
        new("mentions", "Mentions while you type",
            "@ for people, # for work items and ! for pull requests.",
            "mentions.md"),
        new("draft-comments", "Draft comments",
            "Comments saved on this computer and published later.",
            "draft-comments.md"),
        new("wiki", "The wiki",
            "Reading and writing pages, diagrams, and saving without overwriting anyone.",
            "wiki.md"),
        new("library", "Variable groups",
            "The Library: finding and copying, secrets, and what can be changed.",
            "library.md"),
        new("tags", "Git tags",
            "Tagging a version or a commit, what it can start, and the token for a message.",
            "tags.md"),
        new("images", "Images in texts",
            "Adding pictures to comments, descriptions and wiki pages, and what is uploaded.",
            "images.md"),
        new("send-to-claude", "Send to Claude",
            "A prompt from what you see: what goes in it, and that you send it yourself.",
            "send-to-claude.md"),
        new(DeployTargetsId, "Deploy targets and deploying",
            "Environments, apps and deploy targets; which runs count; Deploy, Redeploy and Roll back, and what keeps them safe.",
            "deploy-targets.md"),
        new(TeamProfileId, "The team profile",
            "What the team profile is, importing it, editing it in Settings › Team profile, Apply and Export.",
            "team-profile.md"),
        new(MergeQueueId, "The merge queue",
            "Describing your team's merge queue in the profile: its status, what its texts mean, and what the app then shows.",
            "merge-queue.md"),
        new(SentAtOnceId, "Sent at once, and Undo",
            "The small actions sent without a dialog (likes, threads, flags, tags, assign, state, moves, priority), their Undo and what it cannot take back.",
            "sent-at-once.md"),
        new(OpenInEditorId, "Open files in your editor",
            "Linking a repository to your clone, opening a pull request's files at the right line, and choosing what opens them.",
            "open-in-editor.md"),
        new(GeneralSettingsId, "General settings",
            "The theme, the tray, completed pull requests, which pages show, and technical details.",
            "general-settings.md"),
        new(NotificationsId, "Notifications",
            "When they arrive, exactly when each kind fires, what they say, and removing them from Windows.",
            "notifications.md"),
        new("limited-access", "When you may not see everything",
            "What is left out when Azure DevOps refuses you, and how it comes back.",
            "limited-access.md"),
        new("updates", "New versions of the app",
            "What is asked of GitHub, installing, and what is checked.",
            "updates.md"),
        new("phone", "The phone app",
            "What it reads and may change, and its own token.",
            "phone.md"),
        new(YourTokenId, "Your token, or the Azure CLI",
            "What to tick when you make a token, what the check says, replacing it, where it is sent, and signing in with the Azure CLI instead.",
            "your-token.md"),
        new(WhatIsStoredId, "What is stored, and where",
            "What the app keeps on this computer, and what Clear stored lists and Disconnect remove.",
            "what-is-stored.md"),
    ];

    /// <summary>The topic <paramref name="id"/> (ignoring case), the index for <see cref="IndexId"/>, or null.</summary>
    public static HelpTopic? Find(string? id) =>
        string.Equals(id, IndexId, StringComparison.OrdinalIgnoreCase) ? Index
        : All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The index topic.</summary>
    public static HelpTopic Index { get; } = new(IndexId, IndexTitle, "Every help topic, with what it covers.", string.Empty);

    /// <summary>The topic's Markdown: its embedded file, or the index's list; null when the file is missing.</summary>
    public static string? ReadText(HelpTopic topic)
    {
        ArgumentNullException.ThrowIfNull(topic);
        if (topic.Id == IndexId)
        {
            return IndexText();
        }

        using var stream = Open(ResourcePrefix + topic.File);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>The picture <paramref name="name"/> (<see cref="BundledPictures.IsName"/> only), or null when there is none.</summary>
    public static Stream? OpenPicture(string name) =>
        BundledPictures.IsName(name) ? Open(PictureResourcePrefix + name) : null;

    /// <summary>The names of the pictures the app ships (for the tests).</summary>
    public static IReadOnlyList<string> PictureNames() =>
        [.. typeof(HelpTopics).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(PictureResourcePrefix, StringComparison.Ordinal))
            .Select(n => n[PictureResourcePrefix.Length..])
            .Order(StringComparer.Ordinal)];

    /// <summary>A topic's address, as a link in a topic writes it: <c>help:team-profile</c>.</summary>
    public static string LinkOf(string id) => $"{HelpFeature.ItemKind}:{id}";

    private static string IndexText()
    {
        var text = new StringBuilder();
        text.AppendLine("What DevOpsDeck's parts do, and how to set them up. Each topic opens beside the page; the palette (Ctrl+K) finds them as \"Help: …\".");
        text.AppendLine();
        foreach (var topic in All)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"- [{topic.Title}]({LinkOf(topic.Id)}): {topic.Summary}");
        }

        return text.ToString();
    }

    private static Stream? Open(string resource) => typeof(HelpTopics).Assembly.GetManifestResourceStream(resource);
}
