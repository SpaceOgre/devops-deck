using System.Windows.Input;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.UiTests.Support;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// <see cref="MarkdownView.Bundled"/> in a real (headless) visual tree: a help topic's picture, named by its plain file
/// name, is read from the app's resources and drawn, its links to topics run the command and a web link is plain text;
/// the same text in a view
/// without it (every description, comment and work item text) asks for no picture and has no such link.
/// </summary>
public class BundledMarkdownViewTests
{
    private const string Text = """
        ![shipped](deploy-dialog.png)

        ![climbs](../deploy-dialog.png) ![absolute](C:/Temp/deploy-dialog.png) ![file](file:///C:/Temp/deploy-dialog.png)

        ![scheme](devopsdeck-picture:deploy-dialog.png) ![web](https://example.com/deploy-dialog.png)

        [topic](help:team-profile) [place](place:settings-profile) [nowhere](place:nowhere) [file](file:///C:/Temp/a.txt) [web](https://example.com/docs)
        """;

    private static readonly string[] _asked = ["deploy-dialog.png"];
    private static readonly string[] _helpLinks = ["topic", "place"];
    private static readonly string[] _clicked = ["help:team-profile", "place:settings-profile"];

    [Test]
    public async Task A_help_topic_draws_its_shipped_picture_and_follows_only_its_own_links()
    {
        var (asked, webAsked, drawn, links, clicked) = await HeadlessApp.RunAsync(async () =>
        {
            var bundled = new RecordingBundled(HelpLinks.Bundled);
            var images = new RecordingImages();
            var command = new RecordingCommand();
            var view = new MarkdownView { Markdown = Text, Bundled = bundled, Images = images, LinkCommand = command };
            var (window, viewer) = await ShowAsync(view);
            await UntilDrawnAsync(view);
            var peers = HyperlinkPeers(viewer);
            foreach (var peer in peers)
            {
                peer.GetProvider<IInvokeProvider>()!.Invoke();
            }

            Dispatcher.UIThread.RunJobs();
            var pictures = view.GetVisualDescendants().OfType<Image>().Count(i => i.Source is not null);
            var names = peers.Select(p => p.GetName()).ToList();
            window.Close();
            return (bundled.Asked, images.Asked.Count, pictures, names, command.Executed.Select(u => u.OriginalString).ToList());
        });

        await Assert.That(asked).IsEquivalentTo(_asked);
        await Assert.That(webAsked).IsEqualTo(0);
        await Assert.That(drawn).IsEqualTo(1);
        await Assert.That(links).IsEquivalentTo(_helpLinks);
        await Assert.That(clicked).IsEquivalentTo(_clicked);
    }

    [Test]
    public async Task The_same_text_from_azure_devops_reaches_no_picture_and_no_app_link()
    {
        var (webAsked, drawn, links) = await HeadlessApp.RunAsync(async () =>
        {
            // A description, comment or work item text: Images set as those views set it, Bundled never.
            var images = new RecordingImages();
            var view = new MarkdownView { Markdown = Text, Images = images, LinkCommand = new RecordingCommand() };
            var (window, viewer) = await ShowAsync(view);
            var pictures = view.GetVisualDescendants().OfType<Image>().Count(i => i.Source is not null);
            var names = HyperlinkPeers(viewer).Select(p => p.GetName()).ToList();
            window.Close();
            return (images.Asked.Select(u => u.AbsoluteUri).ToList(), pictures, names);
        });

        // Only the web image goes to the loader and only the web link is a link (as before); no bundled picture is drawn,
        // and no help or place link exists.
        await Assert.That(webAsked).IsEquivalentTo(["https://example.com/deploy-dialog.png"]);
        await Assert.That(drawn).IsEqualTo(0);
        await Assert.That(links).IsEquivalentTo(["web"]);
    }

    private static async Task<(Window Window, MarkdownViewer Viewer)> ShowAsync(MarkdownView view)
    {
        var window = new Window { Width = 800, Height = 1200, Content = view };
        window.Show();
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await MarkdownImageLoads.WhenIdleAsync();
            await Task.Yield();
        }

        Dispatcher.UIThread.RunJobs();
        return (window, view.GetVisualDescendants().OfType<MarkdownViewer>().Single());
    }

    // The picture is read off the UI thread and drawn on a later layout pass; under load that can take several rounds.
    // Waits until one is drawn, up to 10 s (the assertion then says what was found).
    private static async Task UntilDrawnAsync(MarkdownView view)
    {
        await MarkdownImageLoads.WhenIdleAsync();
        await Layouts.UntilAsync((Window)TopLevel.GetTopLevel(view)!, () => view.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null), "the picture drawn");
    }

    private static List<AutomationPeer> HyperlinkPeers(MarkdownViewer viewer)
    {
        var found = new List<AutomationPeer>();
        Collect(ControlAutomationPeer.CreatePeerForElement(viewer));
        return found;

        void Collect(AutomationPeer peer)
        {
            foreach (var child in peer.GetChildren())
            {
                if (child.GetAutomationControlType() == AutomationControlType.Hyperlink && child.GetProvider<IInvokeProvider>() is not null)
                {
                    found.Add(child);
                }

                Collect(child);
            }
        }
    }

    private sealed class RecordingBundled(IBundledMarkdown inner) : IBundledMarkdown
    {
        public List<string> Asked { get; } = [];

        public Stream? OpenPicture(string name)
        {
            Asked.Add(name);
            return inner.OpenPicture(name);
        }

        public bool IsAppLink(Uri uri) => inner.IsAppLink(uri);
    }

    private sealed class RecordingCommand : ICommand
    {
        public List<Uri> Executed { get; } = [];

        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => Executed.Add((Uri)parameter!);
    }

    private sealed class RecordingImages : IMarkdownImages
    {
        public List<Uri> Asked { get; } = [];

        public Task<Stream> OpenAsync(Uri uri, CancellationToken cancellationToken)
        {
            Asked.Add(uri);
            return Task.FromException<Stream>(new HttpRequestException("not in this test"));
        }
    }
}
