using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Help;

/// <summary>
/// Registers help: the <c>help</c> item kind (a topic beside the page, with or without a connection), its view, and the
/// palette's "Help" (the index) and "Help: &lt;topic&gt;" for each topic. No page of its own.
/// </summary>
public static class HelpFeature
{
    /// <summary>The kind of item a help topic is beside the page: id the topic's (<c>help:deploy-targets</c>).</summary>
    public const string ItemKind = "help";

    /// <summary>The palette's prefix of a topic's command: <c>Help: The team profile</c>.</summary>
    public const string CommandPrefix = "Help: ";

    /// <summary>The kind's keys: none of its own (Copy is the router's; a topic has no other action).</summary>
    public static KeyKind Keys { get; } = new("help topic", (_, _) => null);

    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddItemKind(new ItemKindDefinition(ItemKind, "help topic", Open) { Keys = Keys, IsLocal = true });
        shell.AddView<HelpTopicViewModel>(() => new HelpTopicView());
        shell.AddCommands(Commands);
    }

    // The topic's id (or the index's), with or without a connection.
    private static HelpTopicTab? Open(FeatureContext context, string id) =>
        HelpTopics.Find(id) is { } topic ? new HelpTopicTab(topic, context.Services, context.Navigator) : null;

    private static IEnumerable<PaletteCommand> Commands(FeatureContext context)
    {
        var navigator = context.Navigator;
        yield return new PaletteCommand(HelpTopics.IndexTitle, () => Show(navigator, HelpTopics.IndexId))
        {
            Detail = "every topic",
            IconKey = KindIcons.Help,
            Keywords = "help topics guide how documentation",
        };
        foreach (var topic in HelpTopics.All)
        {
            yield return new PaletteCommand(CommandPrefix + topic.Title, () => Show(navigator, topic.Id))
            {
                Keywords = "help guide how " + topic.Summary,
                IconKey = KindIcons.Help,
            };
        }
    }

    /// <summary>
    /// Opens topic <paramref name="id"/> beside the page. A page without a side pane (Connect) shows Settings first, which
    /// has one with or without a connection, so the topic is seen.
    /// </summary>
    public static void Show(INavigator navigator, string id)
    {
        ArgumentNullException.ThrowIfNull(navigator);
        if (navigator.CurrentPage is not IPanePage)
        {
            navigator.NavigateTo(MainWindowViewModel.SettingsPage);
        }

        navigator.OpenBeside(new ItemRef(ItemKind, id));
    }
}
