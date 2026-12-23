using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// Ctrl+Tab under Avalonia: its keyboard navigation moves the focus on Tab whatever the modifiers, so the side pane's tab
/// keys must reach the page's router (a tunnelling handler) before it. Driven through a headless window, as a keyboard
/// would send them.
/// </summary>
public class SideTabKeysTests
{
    [Test]
    public async Task Ctrl_tab_ctrl_page_down_and_ctrl_w_reach_the_router_before_avalonia_moves_the_focus()
    {
        var seen = await HeadlessApp.RunAsync(() =>
        {
            var (window, first, page, side) = Build(withSide: true);
            first.Focus();
            window.KeyPress(Key.Tab, RawInputModifiers.Control, PhysicalKey.Tab, null);
            var focusAfterTab = window.FocusManager?.GetFocusedElement();
            window.KeyPress(Key.PageDown, RawInputModifiers.Control, PhysicalKey.PageDown, null);
            window.KeyPress(Key.Tab, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.Tab, null);
            window.KeyPress(Key.W, RawInputModifiers.Control, PhysicalKey.W, "w");
            var result = (ReferenceEquals(focusAfterTab, first), string.Join(",", side.Moves), side.Closed, page.Panes.Focused);
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(seen.Item1).IsTrue();
        await Assert.That(seen.Item2).IsEqualTo("1,1,-1");
        await Assert.That(seen.Item3).IsEqualTo(1);
        await Assert.That(seen.Item4).IsEqualTo(Pane.Side);
    }

    [Test]
    public async Task Without_a_side_pane_ctrl_tab_is_avalonia_s_and_moves_the_focus()
    {
        var moved = await HeadlessApp.RunAsync(() =>
        {
            var (window, first, _, _) = Build(withSide: false);
            first.Focus();
            window.KeyPress(Key.Tab, RawInputModifiers.Control, PhysicalKey.Tab, null);
            var result = !ReferenceEquals(window.FocusManager?.GetFocusedElement(), first);
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(moved).IsTrue();
    }

    private static (Window Window, Button First, FakePage Page, FakeSide Side) Build(bool withSide)
    {
        var page = new FakePage();
        var side = new FakeSide();
        if (withSide)
        {
            page.Panes.Side = side;
        }

        var first = new Button { Content = "one" };
        var list = new PaneFrame { Content = new StackPanel { Children = { first, new Button { Content = "two" } } } };
        var detail = new PaneFrame { Content = new Button { Content = "three" } };
        var root = new StackPanel { Children = { list, detail } };
        ListKeyboard.Attach(root, () => page, () => new PaneKeyMap(page.SubjectName, PullRequestKeyboard.Kind, MyWorkKeyboard.Kinds), list, detail);
        var window = new Window { Width = 800, Height = 400, Content = root };
        window.Show();
        window.UpdateLayout();
        return (window, first, page, side);
    }

    private sealed class FakePage : IPanePage
    {
        public PaneFocus Panes { get; } = new();

        public string? SubjectName => "!4821";

        public IPaneLinks? Links => null;

        public object? MoveSelection(int delta) => null;

        public bool StartAction(string name) => false;
    }

    private sealed class FakeSide : ISidePane
    {
        public SideKeyMap? Keys { get; } = new("Task 4150", WorkItemKeyboard.Kind, MyWorkKeyboard.Kinds);

        public PaneKeyMap KeyMap() => new(null, null, []) { Side = Keys };

        public List<int> Moves { get; } = [];

        public int Closed { get; private set; }

        public Pane? MoveTab(int delta)
        {
            Moves.Add(delta);
            return Pane.Side;
        }

        public bool CloseActive()
        {
            Closed++;
            return true;
        }
    }
}
