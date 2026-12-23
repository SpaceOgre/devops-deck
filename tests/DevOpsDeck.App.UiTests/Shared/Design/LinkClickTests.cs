using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// A link's click opens beside and Ctrl+click opens the browser, driven through a headless window as a mouse would: a
/// mention chip (its <see cref="LinkButton.BrowserCommand"/>) and a linked row of <see cref="ItemLinkList"/>.
/// </summary>
public class LinkClickTests
{
    [Test]
    public async Task A_mention_chip_opens_beside_on_a_click_and_in_the_browser_on_ctrl_click()
    {
        var (beside, browser) = await HeadlessApp.RunAsync(() =>
        {
            var mention = new MarkdownMention(MentionKind.WorkItem, 4102, "Key the retry budget by tenant", "Icon.Task", null, "Active", null, default);
            var opened = new List<string>();
            var chip = new MentionChip
            {
                Mention = mention,
                Command = new RelayCommand<MarkdownMention>(m => opened.Add($"beside #{m!.Id}")),
                CommandParameter = mention,
                BrowserCommand = new RelayCommand<MarkdownMention>(m => opened.Add($"browser #{m!.Id}")),
            };
            var window = Show(chip);
            Click(window, chip, RawInputModifiers.None);
            Click(window, chip, RawInputModifiers.Control);
            window.Close();
            return Task.FromResult((opened[0], opened[1]));
        });

        await Assert.That(beside).IsEqualTo("beside #4102");
        await Assert.That(browser).IsEqualTo("browser #4102");
    }

    [Test]
    public async Task A_linked_row_opens_beside_on_a_click_and_in_the_browser_on_ctrl_click()
    {
        var (opened, inBrowser, cursorOn) = await HeadlessApp.RunAsync(() =>
        {
            var opener = new Opener();
            var browser = new List<ItemRef>();
            var cursor = ItemLink.Cursor(() => opener);
            var parent = new ItemRef("workitem", "4110");
            cursor.Reset([new ItemLink(parent, "Icon.Story", null, "User Story 4110", "Search orders", "parent", () =>
            {
                browser.Add(parent);
                return Task.CompletedTask;
            })]);
            var list = new ItemLinkList { DataContext = cursor, Width = 400 };
            var window = Show(list);
            var row = list.GetVisualDescendants().OfType<LinkButton>().Single();
            Click(window, row, RawInputModifiers.None);
            Click(window, row, RawInputModifiers.Control);
            var result = (string.Join(",", opener.Opened), string.Join(",", browser), cursor.Current is not null);
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(opened).IsEqualTo("workitem:4110");
        await Assert.That(inBrowser).IsEqualTo("workitem:4110");
        await Assert.That(cursorOn).IsTrue();
    }

    private static Window Show(Control content)
    {
        var window = new Window { Width = 600, Height = 200, Content = new StackPanel { Children = { content } } };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static void Click(Window window, Control target, RawInputModifiers modifiers)
    {
        var centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left, modifiers);
        window.MouseUp(centre, MouseButton.Left, modifiers);
    }

    private sealed class Opener : IItemOpener
    {
        public List<ItemRef> Opened { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened.Add(item);
            return null;
        }
    }
}
