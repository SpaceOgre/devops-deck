using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// A person's card through a headless window: what it shows per case, the sign-in name only when an answer carried it,
/// a mention's click, Enter and Esc, an avatar's click in a list row (selects the row, opens nothing) and in a pane
/// (opens the card), keys that never reach the page, one card at a time, and a card that stays inside the window.
/// </summary>
public class PersonCardTests
{
    private const string NoorId = "7b1d2e00-0000-4000-8000-000000000002";
    private const string MeId = "7b1d2e00-0000-4000-8000-000000000001";
    private const string GroupId = "7b1d2e00-0000-4000-8000-0000000000aa";

    private static readonly PersonKey _noor = new(NoorId, "Noor Sample", Descriptor: "aad.bm9vcg");
    private static readonly PersonKey _me = new(MeId, "Alex Example");
    private static readonly PersonKey _rui = new("7b1d2e00-0000-4000-8000-000000000007", "Rui Sample");
    private static readonly PersonKey _group = new(GroupId, "[Sample Project]\\Release approvers", IsGroup: true);
    private static readonly Guid _unknown = Guid.Parse("7b1d2e00-0000-4000-8000-0000000009fe");

    private static readonly string[] _oneRow = ["row"];

    private static CardPeople People() => new(new Dictionary<string, PersonFacts>
    {
        [NoorId] = new("noor@example.test", false),
        [MeId] = new("alex@example.test", true),
        [GroupId] = new("vssgp-should-not-show", false),
    });

    [Test]
    public async Task A_card_shows_the_name_the_sign_in_name_you_and_group_and_an_unknown_id()
    {
        var shown = await HeadlessApp.RunAsync(() =>
        {
            var people = People();
            var cards = new[]
            {
                new PersonCard { Person = _noor },
                new PersonCard { Person = _rui },
                new PersonCard { Person = _me },
                new PersonCard { Person = _group },
                new PersonCard { UnknownId = _unknown },
            };
            var window = Show(new StackPanel { Children = { cards[0], cards[1], cards[2], cards[3], cards[4] } }, people);
            var result = cards.Select(c => (
                c.DisplayName,
                c.SignInName,
                c.IsMe,
                c.IdText,
                Shown: string.Join(",", c.GetVisualDescendants().OfType<Control>()
                    .Where(v => ReferenceEquals(v.TemplatedParent, c) && v.Name is { } n && n.StartsWith("PART_", StringComparison.Ordinal) && v.IsEffectivelyVisible)
                    .Select(v => v.Name![5..])))).ToList();
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(shown[0]).IsEqualTo(("Noor Sample", (string?)"noor@example.test", false, (string?)null, "Avatar,Name,SignIn,CopyName,CopySignIn"));
        await Assert.That(shown[1]).IsEqualTo(("Rui Sample", (string?)null, false, (string?)null, "Avatar,Name,CopyName"));
        await Assert.That(shown[2]).IsEqualTo(("Alex Example", (string?)"alex@example.test", true, (string?)null, "Avatar,Name,Badges,You,SignIn,CopyName,CopySignIn"));
        await Assert.That(shown[3]).IsEqualTo(("[Sample Project]\\Release approvers", (string?)null, false, (string?)null, "Avatar,Name,Badges,Group,CopyName"));
        await Assert.That(shown[4].DisplayName).IsEqualTo(PersonCard.UnknownTitle);
        await Assert.That(shown[4].IdText).IsEqualTo("7B1D2E00-0000-4000-8000-0000000009FE");
        await Assert.That(shown[4].Shown).IsEqualTo("Name,UnknownText,Id,CopyId");
    }

    [Test]
    public async Task The_copy_buttons_copy_the_name_the_sign_in_name_and_an_unknown_id()
    {
        var copied = await HeadlessApp.RunAsync(() =>
        {
            var actions = new RecordingCardActions();
            var noor = new PersonCard { Person = _noor };
            var unknown = new PersonCard { UnknownId = _unknown };
            var window = Show(new StackPanel { Children = { noor, unknown } }, People(), actions);
            noor.CopyNameCommand.Execute(null);
            noor.CopySignInNameCommand.Execute(null);
            unknown.CopyIdCommand.Execute(null);
            window.Close();
            return Task.FromResult(actions.Copied);
        });

        await Assert.That(copied).IsEquivalentTo(new List<(string, string)>
        {
            ("the name of Noor Sample", "Noor Sample"),
            ("the sign-in name of Noor Sample", "noor@example.test"),
            ("the unknown user's id", "7B1D2E00-0000-4000-8000-0000000009FE"),
        });
    }

    [Test]
    public async Task A_mention_opens_its_card_on_a_click_and_on_Enter_and_Esc_gives_the_focus_back()
    {
        var (clicked, entered, focusInCard, closed, focusBack) = await HeadlessApp.RunAsync(() =>
        {
            var mention = Mention(_noor);
            var window = Show(new StackPanel { Children = { mention } }, People());
            Click(window, mention);
            var clicked = PersonCard.Current?.Person;
            PersonCard.Close();

            mention.Focus(NavigationMethod.Tab);
            Press(window, Key.Enter);
            Dispatcher.UIThread.RunJobs();
            var entered = PersonCard.Current?.Person;
            var focusInCard = window.FocusManager?.GetFocusedElement() is Visual focused
                && focused.FindAncestorOfType<PersonCard>() is not null;
            Press(window, Key.Escape);
            Dispatcher.UIThread.RunJobs();
            var result = (clicked, entered, focusInCard, PersonCard.Current is null, ReferenceEquals(window.FocusManager?.GetFocusedElement(), mention));
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(clicked).IsEqualTo(_noor);
        await Assert.That(entered).IsEqualTo(_noor);
        await Assert.That(focusInCard).IsTrue();
        await Assert.That(closed).IsTrue();
        await Assert.That(focusBack).IsTrue();
    }

    [Test]
    public async Task An_unknown_mention_opens_a_card_that_says_so_with_the_id()
    {
        var (person, id) = await HeadlessApp.RunAsync(() =>
        {
            var mention = new PersonMention { Id = _unknown };
            var window = Show(new StackPanel { Children = { mention } }, People());
            Click(window, mention);
            var result = (PersonCard.Current?.Person, PersonCard.Current?.IdText);
            PersonCard.Close();
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(person).IsNull();
        await Assert.That(id).IsEqualTo("7B1D2E00-0000-4000-8000-0000000009FE");
    }

    [Test]
    public async Task An_avatar_in_a_list_row_selects_the_row_and_one_in_a_pane_opens_the_card()
    {
        var (selected, afterRow, afterPane, networkAsks, opensInRow) = await HeadlessApp.RunAsync(() =>
        {
            var people = People();
            var rowAvatar = new Avatar { Person = _rui };
            var list = new ListBox { ItemsSource = _oneRow, ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((_, _) => new StackPanel { Children = { rowAvatar, new TextBlock { Text = "a row" } } }) };
            var paneAvatar = new Avatar { Person = _noor };
            var window = Show(new StackPanel { Children = { list, paneAvatar } }, people);
            var asksBefore = people.NetworkAsks;
            Click(window, rowAvatar);
            var afterRow = PersonCard.Current?.Person;
            Click(window, paneAvatar);
            Dispatcher.UIThread.RunJobs();
            var result = (list.SelectedIndex, afterRow, PersonCard.Current?.Person, people.NetworkAsks - asksBefore, rowAvatar.OpensCardHere);
            PersonCard.Close();
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(selected).IsEqualTo(0);
        await Assert.That(afterRow).IsNull();
        await Assert.That(afterPane).IsEqualTo(_noor);
        await Assert.That(networkAsks).IsEqualTo(0);
        await Assert.That(opensInRow).IsFalse();
    }

    [Test]
    public async Task A_comments_avatar_opens_the_authors_card()
    {
        var (opened, networkAsks) = await HeadlessApp.RunAsync(() =>
        {
            var people = People();
            var comment = new CommentBlock { Person = _noor, Author = "Noor Sample", Age = "2h", Content = new TextBlock { Text = "A comment." } };
            var reply = new CommentBlock { Person = _me, Author = "Alex Example", Age = "1h", IsReply = true, Content = new TextBlock { Text = "A reply." } };
            var window = Show(new StackPanel { Children = { comment, reply } }, people);
            var asksBefore = people.NetworkAsks;
            var avatar = reply.GetVisualDescendants().OfType<Avatar>().Single();
            Click(window, avatar);
            Dispatcher.UIThread.RunJobs();
            var result = (PersonCard.Current?.Person, people.NetworkAsks - asksBefore);
            PersonCard.Close();
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(opened).IsEqualTo(_me);
        await Assert.That(networkAsks).IsEqualTo(0);
    }

    [Test]
    public async Task Keys_in_the_card_never_reach_the_page_and_one_card_is_open_at_a_time()
    {
        var (reached, first, second, firstClosed) = await HeadlessApp.RunAsync(() =>
        {
            var noor = Mention(_noor);
            var rui = Mention(_rui);
            var page = new StackPanel { Children = { noor, rui } };
            var reached = new List<Key>();
            page.AddHandler(InputElement.KeyDownEvent, (_, e) => reached.Add(e.Key), RoutingStrategies.Tunnel);
            var window = Show(page, People());
            Click(window, noor);
            var first = PersonCard.Current!;
            Dispatcher.UIThread.RunJobs();
            Press(window, Key.J);
            Press(window, Key.A);
            Press(window, Key.Escape);
            Dispatcher.UIThread.RunJobs();
            Click(window, noor);
            var again = PersonCard.Current!;
            PersonCard.Open(rui, _rui);
            Dispatcher.UIThread.RunJobs();
            (List<Key>, PersonKey?, PersonKey?, bool) result = (reached.ToList(), again.Person, PersonCard.Current?.Person, TopLevel.GetTopLevel(again) is null);
            PersonCard.Close();
            window.Close();
            _ = first;
            return Task.FromResult(result);
        });

        await Assert.That(reached).IsEmpty();
        await Assert.That(first).IsEqualTo(_noor);
        await Assert.That(second).IsEqualTo(_rui);
        await Assert.That(firstClosed).IsTrue();
    }

    [Test]
    [Arguments(900, HorizontalAlignment.Right, VerticalAlignment.Bottom)]
    [Arguments(900, HorizontalAlignment.Right, VerticalAlignment.Top)]
    [Arguments(900, HorizontalAlignment.Left, VerticalAlignment.Bottom)]
    [Arguments(1440, HorizontalAlignment.Right, VerticalAlignment.Bottom)]
    public async Task The_card_stays_inside_the_window_and_off_its_mention(double width, HorizontalAlignment across, VerticalAlignment down)
    {
        var (card, window, anchor) = await HeadlessApp.RunAsync(() =>
        {
            var mention = Mention(_noor);
            mention.HorizontalAlignment = across;
            mention.VerticalAlignment = down;
            var host = new Window { Width = width, Height = 600, Content = new Panel { Children = { mention } } };
            Avatar.SetSource(host, People());
            host.Show();
            host.UpdateLayout();
            Click(host, mention);
            Dispatcher.UIThread.RunJobs();
            host.UpdateLayout();
            var shown = PersonCard.Current!;
            var result = (Boxes.Of(shown, host), new Rect(0, 0, host.Bounds.Width, host.Bounds.Height), Boxes.Of(mention, host));
            PersonCard.Close();
            host.Close();
            return Task.FromResult(result);
        });

        await Assert.That(card.Width).IsGreaterThan(0);
        await Assert.That(window.Contains(card)).IsTrue();
        await Assert.That(card.Intersects(anchor)).IsFalse();
    }

    [Test]
    public async Task A_card_from_the_400_px_side_pane_stays_inside_the_pane()
    {
        var (card, pane) = await HeadlessApp.RunAsync(() =>
        {
            var mention = Mention(_noor);
            mention.HorizontalAlignment = HorizontalAlignment.Right;
            var side = new Border { Width = 400, HorizontalAlignment = HorizontalAlignment.Right, Child = new StackPanel { Children = { mention } } };
            var host = new Window { Width = 900, Height = 600, Content = new Panel { Children = { side } } };
            Avatar.SetSource(host, People());
            host.Show();
            host.UpdateLayout();
            Click(host, mention);
            Dispatcher.UIThread.RunJobs();
            host.UpdateLayout();
            var result = (Boxes.Of(PersonCard.Current!, host), Boxes.Of(side, host));
            PersonCard.Close();
            host.Close();
            return Task.FromResult(result);
        });

        await Assert.That(card.Left).IsGreaterThanOrEqualTo(pane.Left);
        await Assert.That(card.Right).IsLessThanOrEqualTo(pane.Right);
    }

    [Test]
    public async Task A_cards_avatar_asks_only_the_kept_picture_never_the_network()
    {
        var (network, large) = await HeadlessApp.RunAsync(() =>
        {
            var people = People();
            var card = new PersonCard { Person = _noor };
            var window = Show(new StackPanel { Children = { card } }, people);
            Dispatcher.UIThread.RunJobs();
            var result = (people.NetworkAsks, people.LargeAsks);
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(network).IsEqualTo(0);
        await Assert.That(large).IsGreaterThanOrEqualTo(1);
    }

    private static PersonMention Mention(PersonKey person) =>
        new() { Person = new MarkdownPerson(Guid.Parse(person.Id!), person), Id = Guid.Parse(person.Id!) };

    private static Window Show(Control content, IAvatarSource people, IPersonCardActions? actions = null)
    {
        var window = new Window { Width = 900, Height = 600, Content = content };
        Avatar.SetSource(window, people);
        PersonCard.SetActions(window, actions);
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static void Click(Window window, Control target)
    {
        var centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
    }
}
