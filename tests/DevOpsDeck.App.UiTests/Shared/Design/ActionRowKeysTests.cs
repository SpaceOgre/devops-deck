using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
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
    public async Task A_shown_key_chooses_its_line_in_an_open_menu_and_no_other_key_reaches_the_page()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var s = new Sample();
            var texts = new List<string>();
            async Task Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
            {
                Pressed.Press(s.Window, key, modifiers);
                await Layouts.SettleAsync(s.Window);
                texts.Add(s.Seen());
            }

            s.Vote.FocusOpener();
            s.Vote.Open();
            await Press(Key.C); // the page's Set auto-complete: not in this menu
            await Press(Key.X); // its line is off
            await Press(Key.W);
            s.More.FocusOpener();
            s.More.Open();
            await Press(Key.C, RawInputModifiers.Control);
            s.Window.Close();
            return texts;
        });

        await Assert.That(string.Join(" / ", seen)).IsEqualTo(
            "vote open, on Approve;  / vote open, on Approve;  / closed, on Other votes; wait / closed, on More; wait copy-id");
    }

    [Test]
    public async Task A_held_enter_opens_a_menu_or_presses_a_button_once()
    {
        var (menu, button) = await HeadlessApp.RunAsync(async () =>
        {
            var s = new Sample();
            async Task<string> Hold(Func<bool> focus)
            {
                _ = focus();
                for (var i = 0; i < 4; i++)
                {
                    s.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    await Layouts.SettleAsync(s.Window);
                }

                s.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                await Layouts.SettleAsync(s.Window);
                return s.Seen();
            }

            var more = await Hold(s.More.FocusOpener);
            s.More.Close();
            await Layouts.SettleAsync(s.Window);
            var comment = await Hold(() => s.Comment.Focus(NavigationMethod.Tab));
            s.Window.Close();
            return (more, comment);
        });

        await Assert.That(menu).IsEqualTo("more open, on Copy id; ");
        await Assert.That(button).IsEqualTo("closed, on Comment; new-comment");
    }

    [Test]
    public async Task A_menu_with_every_line_off_keeps_the_keys_and_closes_with_esc()
    {
        var (open, closed) = await HeadlessApp.RunAsync(async () =>
        {
            var s = new Sample();
            s.Vote.Entries = [MenuEntry.For(s.Rejected)];
            s.Vote.Open();
            await Layouts.SettleAsync(s.Window);
            Pressed.Press(s.Window, Key.J, RawInputModifiers.None);
            Pressed.Press(s.Window, Key.C, RawInputModifiers.None);
            var before = $"{s.Vote.IsOpen} {s.Done}";
            Pressed.Press(s.Window, Key.Escape, RawInputModifiers.None);
            await Layouts.SettleAsync(s.Window);
            var after = $"{s.Vote.IsOpen} {s.Done} {s.Panes.Focused}";
            s.Window.Close();
            return (before, after);
        });

        await Assert.That(open).IsEqualTo("True ");
        await Assert.That(closed).IsEqualTo("False  Detail");
    }

    [Test]
    public async Task A_menu_closes_when_the_selection_changes_and_never_acts_on_the_new_item()
    {
        var (open, late) = await HeadlessApp.RunAsync(async () =>
        {
            var s = new Sample();
            s.Vote.FocusOpener();
            s.Vote.Open();
            await Layouts.SettleAsync(s.Window);
            s.Row.Subject = "!4830";
            await Layouts.SettleAsync(s.Window);
            var after = s.Seen();

            // Chosen just before the selection changed: what it would have done is not done to the other item.
            var subject = "!4830";
            var line = (MenuItem)ActionMenu.Items([MenuEntry.For(s.Comment.For!)], () => subject == "!4830").Single();
            line.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            subject = "!4831";
            await Layouts.SettleAsync(s.Window);
            var chosen = s.Seen();
            s.Window.Close();
            return (after, chosen);
        });

        await Assert.That(open).IsEqualTo("closed, on Other votes; ");
        await Assert.That(late).IsEqualTo("closed, on Other votes; ");
    }

    [Test]
    public async Task A_button_keeps_its_words_and_its_off_state_in_more_and_says_them_when_only_its_icon_shows()
    {
        var (more, off, tips) = await HeadlessApp.RunAsync(async () =>
        {
            var s = new Sample();
            var state = new ActionMenuButton { Text = "You approved", Leading = new StatusDot(), Entries = [new MenuEntry("Reset my vote", new RelayCommand(() => { }))] };
            s.Row.Children.Insert(1, state);
            s.Comment.IsEnabled = false;
            s.Window.Width = 200;
            await Layouts.SettleAsync(s.Window);
            var lines = string.Join(" ", s.Row.MoreEntries.Select(e => (e.StartsGroup ? "| " : string.Empty) + e.Text));
            var canRun = s.Row.MoreEntries.Single(e => e.Name == "new-comment").CanRun;

            s.Row.Children.Remove(state);
            var alone = new ActionRow { Children = { state } };
            ActionRow.SetDropsText(state, 1);
            s.Window.Content = alone;
            s.Window.Width = 400;
            await Layouts.SettleAsync(s.Window);
            var wide = Tip(state);
            s.Window.Width = 70;
            await Layouts.SettleAsync(s.Window);
            var narrow = Tip(state);
            s.Window.Close();
            return (lines, canRun, $"{wide} / {narrow}");
        });

        await Assert.That(more).IsEqualTo("You approved Reset my vote | Comment | Copy id");
        await Assert.That(off).IsFalse();
        await Assert.That(tips).IsEqualTo("none / You approved");
    }

    // The tooltip the button would open now.
    private static string Tip(ActionMenuButton button)
    {
        var main = button.Children[0];
        var opening = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent);
        main.RaiseEvent(opening);
        return opening.Cancel ? "none" : $"{ToolTip.GetTip(main)}";
    }

    [Test]
    public async Task A_row_menus_keys_choose_its_lines_and_it_closes_when_another_row_is_selected()
    {
        var (chosen, closed) = await HeadlessApp.RunAsync(async () =>
        {
            var started = new List<string>();
            var menu = RowContextMenu.Create(name =>
            {
                started.Add(name);
                return true;
            });
            var s = new Sample();
            menu.Open(s.Comment);
            await Layouts.SettleAsync(s.Window);
            Pressed.Press(s.Window, Key.A, RawInputModifiers.None);
            Pressed.Press(s.Window, Key.C, RawInputModifiers.Control | RawInputModifiers.Shift);
            await Layouts.SettleAsync(s.Window);

            // A menu is a window of its own on a desktop, whose keys pass the page first: the page leaves them alone.
            var passing = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.C, Source = menu };
            ListKeyboard.HandleKey(s.Window, s, new PaneKeyMap("!4821", PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]), passing);
            var one = $"{string.Join(" ", started)} {menu.IsOpen} {passing.Handled}{s.Done}";
            s.Window.Close();

            var rows = new[] { new SampleRow("4101"), new SampleRow("4102") };
            var selection = new RowSelection<SampleRow>(() => rows, r => r.Id);
            var list = new ListBox { ItemsSource = rows };
            ListSelection.SetRows(list, selection);
            var page = new Sample(list);
            await Layouts.SettleAsync(page.Window);
            var container = list.ContainerFromIndex(0)!;
            container.RaiseEvent(new ContextRequestedEventArgs());
            await Layouts.SettleAsync(page.Window);
            var open = OpenMenu(page.Window);
            selection.SelectRow(rows[1]);
            await Layouts.SettleAsync(page.Window);
            var two = $"{open} {OpenMenu(page.Window)}";
            page.Window.Close();
            return (one, two);
        });

        await Assert.That(chosen).IsEqualTo("copy-link False False");
        await Assert.That(closed).IsEqualTo("True False");
    }

    private static bool OpenMenu(Window window) =>
        window.GetVisualDescendants().OfType<ListBoxItem>().Any(i => MenuKeys.MenuOf(TopLevel.GetTopLevel(i)?.FocusManager?.GetFocusedElement()) is { IsOpen: true });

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

    private sealed class SampleRow(string id) : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        public string Id => id;
    }

    // A page with one pane: a split vote whose menu has a line that is off, Comment, and More.
    private sealed class Sample : IPanePage, IPaneLinks
    {
        private readonly List<string> _done = [];
        private readonly PaneFrame _detail;
        private readonly ActionRow _row;

        public Sample(Control? rows = null)
        {
            var approve = Act("approve", "Approve", "A");
            Rejected = Act("reject", "Reject", "X", "Not now");
            Vote = new ActionMenuButton
            {
                For = approve,
                MenuName = "Other votes",
                Entries = [MenuEntry.For(approve), MenuEntry.For(Rejected), MenuEntry.For(Act("wait", "Wait for the author", "W"))],
            };
            Comment = new ActionButton { For = Act("new-comment", "Comment", "N") };
            _row = new ActionRow { Subject = "!4821", More = [MenuEntry.For(Act(CopyActions.IdName, "Copy id", CopyActions.IdShortcut))], Children = { Vote, Comment } };
            _detail = new PaneFrame { Content = _row };
            var list = new PaneFrame { Content = rows ?? new Border { Width = 10 } };
            var root = new DockPanel { Children = { list, _detail } };
            ListKeyboard.Attach(root, () => this, () => new PaneKeyMap(SubjectName, PullRequestKeyboard.Kind, [PullRequestKeyboard.Kind]), list, _detail);
            Window = new Window { Width = 700, Height = 400, Content = root };
            KeyRepeat.Attach(Window);
            Window.Show();
            Panes.Focus(Pane.Detail);
            Layouts.Settle(Window);
        }

        public Window Window { get; }

        public ActionMenuButton Vote { get; }

        public ActionButton Comment { get; }

        public BoundAction Rejected { get; }

        public ActionRow Row => _row;

        public ActionMenuButton More => _row.MoreButton;

        public string Done => string.Join(" ", _done);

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
