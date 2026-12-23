using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Help;

/// <summary>
/// One help topic as its tab shows it: the title, the summary and the Markdown, rendered with the app's own pictures and
/// links (<see cref="Bundled"/>, which no view of Azure DevOps text has). A link to another topic opens it beside; a link
/// to a place of the app (<see cref="HelpLinks"/>) goes there. No write actions: Copy copies the topic's title.
/// </summary>
public sealed partial class HelpTopicViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly INavigator? _navigator;

    /// <param name="topic">The topic.</param>
    /// <param name="services">The app's services (the action pipeline and the clipboard, for Copy).</param>
    /// <param name="navigator">Opens a linked topic beside and goes to a linked place; null: links do nothing (tests).</param>
    public HelpTopicViewModel(HelpTopic topic, AppServices services, INavigator? navigator)
    {
        Topic = topic ?? throw new ArgumentNullException(nameof(topic));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _navigator = navigator;
    }

    public HelpTopic Topic { get; }

    public string Title => Topic.Title;

    public string Summary => Topic.Summary;

    /// <summary>The topic's Markdown, once read.</summary>
    [ObservableProperty]
    public partial string? Markdown { get; set; }

    /// <summary>The app's own pictures and links: the help topic view is the one view that sets it.</summary>
    public IBundledMarkdown Bundled { get; } = HelpLinks.Bundled;

    /// <summary>
    /// A link in the topic: another topic opens beside (after this one), a place of the app is shown; nothing else is a
    /// link in a topic (an http(s) address is plain text there), so nothing else is followed.
    /// </summary>
    [RelayCommand]
    public void OpenLink(Uri? uri)
    {
        if (uri is null || _navigator is null)
        {
            return;
        }

        if (HelpLinks.TopicOf(uri) is { } topic)
        {
            _navigator.OpenBeside(new ItemRef(HelpFeature.ItemKind, topic.Id));
        }
        else if (HelpLinks.PlaceOf(uri) is { } place)
        {
            // The page's own actions (its tab, its form), started on the page even while the side pane has the focus; then
            // the focus goes to the page, so in a narrow window it is the place shown.
            // An action the page cannot do now (no connection, no profile, JSON that does not read) stops there, and the
            // footer says why; the page is still shown, as far as it got.
            _navigator.NavigateTo(place.Page);
            string? notice = null;
            if (_navigator.CurrentPage is IActionPage page)
            {
                foreach (var action in place.Actions)
                {
                    notice = page.WhyNot(action)
                        ?? (page.StartAction(action) ? null : $"Could not open {place.Title}: the page cannot show it now.");
                    if (notice is not null)
                    {
                        break;
                    }
                }
            }

            if (_navigator.CurrentPage is IPanePage panePage)
            {
                panePage.Panes.Focus(Pane.Detail);
                panePage.Panes.Notice = notice;
            }
        }
    }

    /// <summary>Copy id and Copy link (Ctrl+C, Ctrl+Shift+C) copy the topic's title: a topic has no id or web page.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name is not (CopyActions.IdName or CopyActions.LinkName))
        {
            return false;
        }

        _ = _services.Actions.RunAsync(ActionRequest.Copy($"the title of the help topic", Title, $"Copied {Title}", _services.Clipboard.SetTextAsync));
        return true;
    }
}
