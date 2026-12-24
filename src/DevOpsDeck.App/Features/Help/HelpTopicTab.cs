using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Help;

/// <summary>
/// A help topic beside the page (kind <see cref="HelpFeature.ItemKind"/>, id the topic's: <c>help:deploy-targets</c>). Its
/// read is the topic's embedded text, no request; it needs no connection and stays open when the connection changes
/// (the kind is <c>IsLocal</c>). Its content is a <see cref="HelpTopicViewModel"/>.
/// </summary>
public sealed class HelpTopicTab : ItemTab<string>
{
    /// <summary>The tab's label: every topic tab says Help, its title says which.</summary>
    public const string Label = "Help";

    public HelpTopicTab(HelpTopic topic, AppServices services, INavigator? navigator)
        : base(RefOf(topic?.Id ?? string.Empty), services?.Time!, topic?.Title ?? string.Empty, Label, KindIcons.Help)
    {
        ArgumentNullException.ThrowIfNull(topic);
        ArgumentNullException.ThrowIfNull(services);
        Topic = new HelpTopicViewModel(topic, services, navigator);
        Title = topic.Title;
    }

    public HelpTopicViewModel Topic { get; }

    public override ActiveConnection? Connection => null;

    public override object Content => Topic;

    /// <summary>The item reference of topic <paramref name="id"/>.</summary>
    public static ItemRef RefOf(string id) => new(HelpFeature.ItemKind, id);

    protected override bool StartContentAction(string name) => Topic.StartAction(name);

    /// <summary>A topic has no link cursor (its links are clicked), so the footer names no J K links.</summary>
    public override bool HasLinkKeys => false;

    /// <summary>What the footer names for a topic while the side pane has the focus: Copy copies its title.</summary>
    public override IReadOnlyList<FooterKey> FooterKeys { get; } = [new("Ctrl+C", "copy title")];

    protected override Task<string> ReadAsync(CancellationToken cancellationToken) =>
        HelpTopics.ReadText(Topic.Topic) is { } text
            ? Task.FromResult(text)
            : Task.FromException<string>(new InvalidOperationException($"The app has no text for the help topic {Topic.Topic.Id}."));

    protected override void Apply(string data) => Topic.Markdown = data;
}
