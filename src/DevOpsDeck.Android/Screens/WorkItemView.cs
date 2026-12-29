using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.WorkItems;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>One work item: Overview and Discussion.</summary>
internal sealed class WorkItemView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly WorkItemPage _page;
    private readonly Border _header = new();
    private readonly StackPanel _body;
    private readonly Border _footer = new();
    private readonly StackPanel _tab = new();
    private readonly TextBlock _updated = Ui.Small(string.Empty);
    private WorkItemScreen _screen;

    internal WorkItemView(Shell shell, PhoneSession session, int id)
    {
        _shell = shell;
        _session = session;
        _page = session.WorkItem(id);
        _screen = new WorkItemScreen(id);
        Children.Add(_header);
        (var whole, _body) = Scrolled(() =>
        {
            _session.States.Forget(_page.Id);
            return _page.RefreshAsync();
        });
        Children.Add(whole.At(row: 1));
        Children.Add(_footer.At(row: 2));
        _page.Changed += Draw;
        session.States.Changed += Draw;
    }

    private Uri Address => _session.WorkItemAddress(_page.Id, _page.OtherProject);

    internal override bool IsOf(Screen screen) => screen is WorkItemScreen { Id: var id } && id == _page.Id;

    internal override void Show(Screen screen)
    {
        _screen = (WorkItemScreen)screen;
        Draw();
    }

    internal override void Opened()
    {
        Draw();
        _ = _page.OpenAsync();
    }

    internal override void Closed()
    {
        _page.Changed -= Draw;
        _session.States.Changed -= Draw;
    }

    private void Draw()
    {
        var item = _page.Shown;
        _header.Child = Part("header", [_page.TypeName, item?.TypeColour, item?.Title, _page.OtherProject], () => ItemHeader.Build(
            _shell,
            ItemHeader.WithId(_shell, Ui.Count(_page.Id), _page.Id, ItemRows.TypeWithIcon(_page.TypeName, item), isIdFirst: false, TextSize.Number),
            $"{_page.Id} {item?.Title}",
            Address));

        List<Control> parts = [];
        if (_page.Read.Trouble is { } trouble && !_page.Read.IsReading)
        {
            parts.Add(Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind switch
            {
                TroubleKind.NoNetwork when _page.Read.Value is null => "This work item can be read when there is one: pull down to try again.",
                TroubleKind.NoNetwork => $"This is from {Trouble.Clock(_page.Read.ReadAt!.Value, _session.Time)}.",
                TroubleKind.TokenRefused or TroubleKind.MissingScope or TroubleKind.CannotBeRead or TroubleKind.AskedToWait or TroubleKind.Other => null,
            })));
        }
        else if (_page.Read.IsSlow || _page.Family.IsSlow || _page.Discussion.IsSlow)
        {
            parts.Add(Slow());
        }

        if (_session.States.WordsOf(_page.Id) is { } words)
        {
            parts.Add(Part("change", [words], () => Ui.Banner(words, "Waiting")));
        }

        var canChange = _session.States.CanChange(_page);
        var goingTo = _session.States.GoingTo(_page.Id);
        parts.Add(Part("facts", [item, _page.Read.Value, _page.Sprint, canChange, goingTo], () => Facts(item, canChange, goingTo)));
        if (item is not null)
        {
            _updated.Text = _page.Read.ReadAt is { } read ? $"Updated {Trouble.Clock(read, _session.Time)}" : "From the list, not read yet";
            parts.Add(Part("updated", [], () => Ui.Padded(_updated)));
        }

        if (_page.Read.Value is { } value)
        {
            var names = new[] { "Overview", _page.Discussion.Value is { } said ? $"Discussion {said.Total}" : "Discussion" };
            parts.Add(Part("tabs", [_screen.Tab, .. names], () => Ui.Tabs(names, (int)_screen.Tab, i => _shell.Navigation.Replace(_screen with { Tab = (WorkItemTab)i }))));
            Fill(_tab, _screen.Tab == WorkItemTab.Discussion ? Discussion() : Overview(value.Details));
            parts.Add(_tab);
        }
        else if (_page.Read.Trouble is null || _page.Read.IsReading)
        {
            parts.Add(Part("reading", [], () => Line("Reading")));
        }

        Fill(_body, parts);

        // An item of another project is not written to; a text that was begun stays in reach.
        var comment = new CommentScreen(CommentOn.WorkItem, _page.Id);
        var isOnComments = _screen.Tab == WorkItemTab.Discussion;
        List<Control> foot = [];
        List<OwnEdit> begun = [];
        if (_page.Read.Value is null ? _page.Read.Trouble is not null : isOnComments && (_page.Discussion.Value is not null || _page.Discussion.Trouble is not null))
        {
            begun.AddRange(_session.OwnComments.NotInSight(comment, _page.Discussion.Value?.Comments.Select(c => new OwnComment(c.Id)) ?? []));
        }

        if (_page.Read.Value is not null ? !isOnComments : _page.Read.Trouble is not null)
        {
            begun.AddRange(_session.OwnComments.TextsNotInSight(comment, _page.Read.Value is { Details: var shown } ? WorkItemLongText.Of(shown).Select(t => t.Field) : []));
        }

        foot.AddRange(OwnCommentRows.NotInSight(_shell, begun) is { } row ? [row] : []);

        if (_session.CommentEntry(comment, isOnComments) is { } entry)
        {
            foot.Add(Part("comment", [entry], () => CommentField.Build(_shell, comment, entry)));
        }

        _footer.Child = Stacked(foot);
    }

    // What is not known is left out: before it is read, only what a list said.
    private Control Facts(WorkItemRow? item, bool canChange, string? goingTo)
    {
        var title = Ui.Title(item?.Title ?? $"Work item {_page.Id}");
        var facts = Ui.Column(Sizes.Gap, title);
        if (item is not null)
        {
            var state = Ui.Wrapped(canChange ? StateButton(item) : Ui.Badge(item.State, item.Status));
            if (goingTo is not null)
            {
                var going = Ui.Small($"Changing to {goingTo}", "Text.Secondary");
                AutomationProperties.SetLiveSetting(going, AutomationLiveSetting.Polite);
                state.Children.Add(going);
            }

            if (_page.Person is { } person)
            {
                state.Children.Add(Ui.Person(_session.Pictures, person));
            }
            else if (_page.Read.Value is not null)
            {
                state.Children.Add(Ui.Small("Nobody has it"));
            }

            facts.Children.Add(state);
        }

        if (_page.OtherProject is { } project)
        {
            facts.Children.Add(Ui.Small($"In the project {project}, not in yours", "Text.Secondary"));
        }

        if (_page.Sprint is { } sprint)
        {
            facts.Children.Add(Ui.Small(sprint, "Text.Secondary"));
        }

        if (_page.Read.Value?.Details.Tags is { Count: > 0 } tags)
        {
            facts.Children.Add(Ui.Wrapped([.. tags.Select(t => Ui.Badge(t, StatusKind.Neutral))]).Named($"Tags: {string.Join(", ", tags)}"));
        }

        return Ui.Padded(facts, Sizes.SmallGap);
    }

    // The badge, as high as a finger needs, with the sign that there are others behind it.
    private Button StateButton(WorkItemRow item)
    {
        var badge = Ui.Badge(item.State, item.Status);
        var words = badge.Child!;
        badge.Child = null;
        var sign = Ui.Icon("Icon.ChevronDown", Sizes.SmallIcon, $"Status.{item.Status}.Foreground");
        sign.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(sign, Dock.Right);
        badge.Child = new DockPanel { HorizontalSpacing = Sizes.SmallGap, Children = { sign, words } };
        var button = Ui.Flat(badge, () => _shell.Navigation.Push(new StateSheet(item.Id)), $"{item.State}, change the status");
        button.Padding = default;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        return button;
    }

    private IReadOnlyList<Control> Overview(WorkItemDetails details)
    {
        var family = _page.Family;
        var linked = _page.PullRequests;
        List<Control> parts = [];
        if (family.Value?.Parent is { } parent)
        {
            parts.Add(Part("parent", [parent], () => new StackPanel { Children = { Ui.Section("Parent"), ItemRows.WorkItem(_shell, parent, withType: true) } }));
        }

        parts.AddRange(WorkItemLongText.Of(details)
            .Select(s => (Text: s, Owner: _session.OwnComments.Of(_page, s.Field, s.Text)))
            .Select(t => Part($"text {t.Text.Field}", [t.Text, t.Owner.Value], () => new StackPanel
            {
                Children =
                {
                    OwnCommentRows.Heading(_shell, t.Text.Title, t.Owner),
                    Ui.Padded(t.Text.Text.IsEmpty ? Ui.Text("No description", colour: "Text.Muted")
                        : OwnCommentRows.WithReason(new Folded(TextOf(t.Text.Text)), _shell, t.Owner, address: null), Sizes.IconGap),
                },
            })));
        parts.Add(Part("children", [family.Value, family.IsReading && family.Value is null, family.Trouble, _page.ChildrenTitle], () => Linked(
            _page.ChildrenTitle,
            family.Value?.Progress is { } done ? string.Create(Ui.English, $"{done.Done} of {done.Total} done") : null,
            family,
            family.Value?.Children.Select(c => ItemRows.WorkItem(_shell, c, withType: true)),
            "Nothing is under it.")));
        parts.Add(Part("pull requests", [linked.Value, linked.IsReading && linked.Value is null, linked.Trouble], () => Linked(
            "Pull requests",
            linked.Value is { Count: > 0 } some ? Ui.Count(some.Count) : null,
            linked,
            linked.Value?.Select(p => ItemRows.Linked(_shell, p)),
            "No pull request is linked.")));
        return parts;
    }

    private static StackPanel Linked<T>(string title, string? beside, Load<T> load, IEnumerable<Control>? rows, string none)
        where T : class
    {
        var section = new StackPanel { Children = { Ui.Section(title, beside) } };
        if (load.Trouble is { } trouble && !load.IsReading)
        {
            section.Children.Add(Line(trouble.Text));
        }

        section.Children.AddRange(rows ?? []);
        if (section.Children.Count == 1)
        {
            section.Children.Add(Line(rows is null ? "Reading" : none));
        }

        return section;
    }

    private IReadOnlyList<Control> Discussion()
    {
        var load = _page.Discussion;
        List<Control> parts = [];
        if (load.Trouble is { } trouble && !load.IsReading)
        {
            parts.Add(Part("no discussion", [trouble], () => TroubleBanner(trouble)));
        }

        if (load.Value is not { } said)
        {
            return parts.Count > 0 ? parts : [Part("reading discussion", [], () => Line("Reading"))];
        }

        // The reactions are no part of what a card is drawn again for: they follow by themselves (ReactionSlot).
        var canReact = _page.Read.Value is not null && _page.OtherProject is null;
        parts.AddRange(said.Comments.Select(c => (Comment: c, Owner: _session.OwnComments.Of(_page, c))).Select(own => Part($"comment {own.Comment.Id}", [own.Comment.WithoutReactions, own.Owner.Value, canReact], () =>
        {
            var (c, owner) = own;
            var top = Ui.Wrapped(OwnCommentRows.Author(_session, c.Author, owner));
            if (c.CreatedAt is { } at)
            {
                top.Children.Add(new AgeText(at, _session.Time));
            }

            OwnCommentRows.AddEdit(top, _shell, owner);
            Control line = top;
            if (canReact)
            {
                var face = ReactionParts.Face(_shell, _page.Id, c);
                DockPanel.SetDock(face, Dock.Right);
                line = new DockPanel { HorizontalSpacing = Sizes.Gap, Children = { face, top } };
            }

            return ThreadCard.Card(Ui.Column(6, line, OwnCommentRows.WithReason(TextOf(c.Text), _shell, owner, Address), new ReactionSlot(_session, _page, c)));
        })));
        if (said.NotShown > 0)
        {
            parts.Add(Part("more", [said.NotShown, _page.OtherProject], () => Ui.Padded(
                Ui.Secondary($"{Ui.Count(said.NotShown)} older in the browser", () => _shell.OpenInBrowser(Address)), Sizes.Gap)));
        }
        else if (said.Comments.Count == 0)
        {
            parts.Add(Part("nobody", [], () => Line("Nobody has said anything.")));
        }

        return parts;
    }

    private Control TextOf(WorkItemText text)
    {
        var content = text.IsPlain ? (Control)TextSelection.In(Ui.Text(text.PlainText)) : ThreadCard.Markdown(_shell, _session, _page.Mentions, text.Markdown);
        return text.IsPlain ? Ui.Column(Sizes.Gap, content, Ui.Small(WorkItemText.PlainNote)) : content;
    }
}
