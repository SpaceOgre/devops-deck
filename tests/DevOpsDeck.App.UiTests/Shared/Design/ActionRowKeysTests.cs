using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.UiTests.Support;
using Pressed = DevOpsDeck.App.UiTests.Support.Keys;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// A pane's row of buttons with the keyboard and a screen reader, inside a page whose key router sees every key first: a
/// menu keeps its keys while it is open, and Esc closes it without the page noticing.
/// </summary>
public class ActionRowKeysTests
{
    [Test]
    public async Task The_menus_are_worked_with_the_keyboard_and_keep_their_keys_from_the_page()
    {
        var steps = await HeadlessApp.RunAsync(async () =>
        {
            var s = new Sample();
            var found = new List<string>();
            async Task Step(string name, Key key, RawInputModifiers modifiers, string expected)
            {
                Pressed.Press(s.Window, key, modifiers);
                await Layouts.SettleAsync(s.Window);
                if (s.Seen() is var seen && seen != expected)
                {
                    found.Add($"{name}: {seen}, not {expected}");
                }
            }

            s.Vote.FocusOpener();
            await Step("Enter on the arrow", Key.Enter, RawInputModifiers.None, "vote open, on Approve; ");
            await Step("Down", Key.Down, RawInputModifiers.None, "vote open, on Wait for the author; ");
            await Step("Down, past the one that is off, round to the first", Key.Down, RawInputModifiers.None, "vote open, on Approve; ");
            await Step("End", Key.End, RawInputModifiers.None, "vote open, on Wait for the author; ");
            await Step("Esc", Key.Escape, RawInputModifiers.None, "closed, on Other votes; ");
            await Step("Alt+Down", Key.Down, RawInputModifiers.Alt, "vote open, on Approve; ");
            await Step("Down again", Key.Down, RawInputModifiers.None, "vote open, on Wait for the author; ");
            await Step("Enter chooses", Key.Enter, RawInputModifiers.None, "closed, on Other votes; wait");
            await Step("Tab", Key.Tab, RawInputModifiers.None, "closed, on Comment; wait");
            await Step("Enter presses the button", Key.Enter, RawInputModifiers.None, "closed, on Comment; wait new-comment");
            await Step("Tab to More", Key.Tab, RawInputModifiers.None, "closed, on More; wait new-comment");
            await Step("Space opens More", Key.Space, RawInputModifiers.None, "more open, on Copy id; wait new-comment");
            await Step("Esc closes More", Key.Escape, RawInputModifiers.None, "closed, on More; wait new-comment");
            await Step("j goes to a link", Key.J, RawInputModifiers.None, "closed, on the pane; wait new-comment link+1");
            await Step("Enter opens the link", Key.Enter, RawInputModifiers.None, "closed, on the pane; wait new-comment link+1 opened");
            s.Window.Close();
            return found;
        });

        await Assert.That(steps).IsEmpty();
    }

    [Test]
    public async Task The_keyboard_follows_a_button_into_more()
    {
        var (before, after) = await HeadlessApp.RunAsync(async () =>
        {
            var s = new Sample();
            s.Comment.Focus(NavigationMethod.Tab);
            var wide = s.Seen();
            s.Window.Width = 220;
            await Layouts.SettleAsync(s.Window);
            var narrow = s.Seen();
            s.Window.Close();
            return (wide, narrow);
        });

        await Assert.That(before).IsEqualTo("closed, on Comment; ");
        await Assert.That(after).IsEqualTo("closed, on More; ");
    }

    [Test]
    public async Task A_screen_reader_has_the_name_the_key_and_whether_the_menu_is_open()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var s = new Sample();
            var (main, arrow) = (Peer(s.Vote, 0), Peer(s.Vote, 1));
            var expand = arrow.GetProvider<IExpandCollapseProvider>()!;
            var texts = new List<string>
            {
                $"{main.GetName()} {main.GetAcceleratorKey()} {main.GetProvider<IExpandCollapseProvider>() is null}",
                $"{arrow.GetName()} {expand.ExpandCollapseState}",
            };
            expand.Expand();
            await Layouts.SettleAsync(s.Window);
            texts.Add(expand.ExpandCollapseState.ToString());
            expand.Collapse();
            await Layouts.SettleAsync(s.Window);
            texts.Add(expand.ExpandCollapseState.ToString());
            var comment = ControlAutomationPeer.CreatePeerForElement(s.Comment);
            texts.Add($"{comment.GetName()} {comment.GetAcceleratorKey()}");
            s.Window.Close();
            return texts;
        });

        await Assert.That(string.Join("; ", seen)).IsEqualTo("Approve A True; Other votes Collapsed; Expanded; Collapsed; Comment N");
    }

    [Test]
    public async Task The_attention_box_says_its_status_and_is_heard_again_only_for_the_same_item()
    {
        var (name, heard) = await HeadlessApp.RunAsync(async () =>
        {
            var box = new AttentionBox { Status = StatusKind.Running, Title = "2 checks are running", Subject = 1 };
            var window = new Window { Width = 400, Height = 200, Content = box };
            window.Show();
            await Layouts.SettleAsync(window);
            var peer = ControlAutomationPeer.CreatePeerForElement(box);
            var spoken = new List<string>();
            peer.PropertyChanged += (_, e) =>
            {
                if (e.Property == AutomationElementIdentifiers.NameProperty)
                {
                    spoken.Add($"{e.NewValue}");
                }
            };
            var first = peer.GetName();
            (box.Status, box.Title, box.Detail) = (StatusKind.Failed, "orders-api CI failed", "2 tests\n1 warning");
            await Layouts.SettleAsync(window);
            (box.Subject, box.Title) = (2, "Another item");
            await Layouts.SettleAsync(window);
            box.Title = null;
            await Layouts.SettleAsync(window);
            var gone = box.IsVisible ? "still there" : "gone";
            window.Close();
            return ($"{first}, {gone}", spoken);
        });

        await Assert.That(name).IsEqualTo("Running: 2 checks are running, gone");
        await Assert.That(heard).IsEquivalentTo(["Failed: orders-api CI failed. 2 tests. 1 warning"]);
    }

    private static AutomationPeer Peer(ActionMenuButton button, int part) => ControlAutomationPeer.CreatePeerForElement(button.Children[part]);

    // A page with one pane: a split vote whose menu has a line that is off, Comment, and More.
    private sealed class Sample : IPanePage, IPaneLinks
    {
        private readonly List<string> _done = [];
        private readonly PaneFrame _detail;
        private readonly ActionRow _row;

        public Sample()
        {
            var approve = Act("approve", "Approve", "A");
            Vote = new ActionMenuButton
            {
                For = approve,
                MenuName = "Other votes",
                Entries = [MenuEntry.For(approve), MenuEntry.For(Act("reject", "Reject", "X", "Not now")), MenuEntry.For(Act("wait", "Wait for the author", "W"))],
            };
            Comment = new ActionButton { For = Act("new-comment", "Comment", "N") };
            _row = new ActionRow { More = [MenuEntry.For(Act(CopyActions.IdName, "Copy id", CopyActions.IdShortcut))], Children = { Vote, Comment } };
            _detail = new PaneFrame { Content = _row };
            var list = new PaneFrame { Content = new Border { Width = 10 } };
            var root = new DockPanel { Children = { list, _detail } };
            ListKeyboard.Attach(root, () => this, () => new PaneKeyMap(SubjectName, PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]), list, _detail);
            Window = new Window { Width = 700, Height = 400, Content = root };
            Window.Show();
            Panes.Focus(Pane.Detail);
            Layouts.Settle(Window);
        }

        public Window Window { get; }

        public ActionMenuButton Vote { get; }

        public ActionButton Comment { get; }

        public PaneFocus Panes { get; } = new();

        public string? SubjectName => "!4821";

        public IPaneLinks? Links => this;

        public int Count => 2;

        public object? MoveSelection(int delta) => null;

        public bool StartAction(string name)
        {
            _done.Add($"key:{name}");
            return true;
        }

        public bool Move(int delta)
        {
            _done.Add($"link{delta:+0;-0}");
            return true;
        }

        public bool OpenCurrent()
        {
            _done.Add("opened");
            return true;
        }

        /// <summary>Which menu is open, what has the keyboard, and what was done so far.</summary>
        public string Seen()
        {
            var focused = Window.FocusManager?.GetFocusedElement() as Control;
            var on = focused switch
            {
                PaneFrame => "the pane",
                null => "nothing",
                _ => ControlAutomationPeer.CreatePeerForElement(focused).GetName(),
            };
            var open = Vote.IsOpen ? "vote open" : _row.MoreButton.IsOpen ? "more open" : "closed";
            return $"{open}, on {on}; {string.Join(" ", _done)}";
        }

        private BoundAction Act(string name, string label, string key, string? reason = null) => new(
            new ActionDescriptor(name, label, label, key),
            () => reason is null ? ActionAvailability.Available : ActionAvailability.Unavailable(reason),
            () =>
            {
                _done.Add(name);
                return Task.CompletedTask;
            });
    }
}
