using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>
/// The gallery's mentions: three invented work items and pull requests and two invented people, known at once; every
/// other id stays text, and every other person is "@unknown user".
/// </summary>
internal sealed class GalleryMentions : IMarkdownMentions
{
    private static readonly MarkdownMention[] _known =
    [
        new(MentionKind.WorkItem, 4102, "Retry budget is shared across tenants", "Icon.Task", HexColour.Parse("F2CB1D"), "Active", HexColour.Parse("007ACC"), StatusKind.Running),
        new(MentionKind.WorkItem, 4103, "Export retries hide the first error", "Icon.Bug", HexColour.Parse("CC293D"), "Resolved", HexColour.Parse("FF9D00"), StatusKind.Waiting),
        new(MentionKind.PullRequest, 4817, "Billing: round invoice totals per line", KindIcons.PullRequest, null, "Active", null, StatusKind.Running),
    ];

    /// <summary>An invented reviewer, with a descriptor (an avatar; initials in the gallery, which reads no pictures).</summary>
    public static readonly Guid Reviewer = Guid.Parse("0a11e700-0000-4000-8000-000000000011");

    /// <summary>An invented signed-in user (the chip's name is semibold).</summary>
    public static readonly Guid Me = Guid.Parse("0a11e700-0000-4000-8000-000000000001");

    private static readonly MarkdownPerson[] _people =
    [
        new(Reviewer, new PersonKey(Reviewer.ToString("D"), "Noor Sample", Descriptor: "aad.Z2FsbGVyeS1yZXZpZXdlcg")),
        new(Me, new PersonKey(Me.ToString("D"), "Alex Example"), IsMe: true),
    ];

    public event EventHandler? Changed { add { } remove { } }

    public MarkdownPerson? FindPerson(Guid id) => Array.Find(_people, p => p.Id == id);

    public MarkdownMention? Find(MentionKind kind, int id) => Array.Find(_known, m => m.Kind == kind && m.Id == id);
}
