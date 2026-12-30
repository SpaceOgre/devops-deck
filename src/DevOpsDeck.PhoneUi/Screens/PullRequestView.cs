using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>One pull request: Overview, Comments and Files.</summary>
internal sealed class PullRequestView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly PullRequestPage _page;
    private readonly Border _header = new();
    private readonly StackPanel _body;
    private readonly Border _footer = new();
    private readonly StackPanel _tab = new();
    private readonly TextBlock _updated = Ui.Small(string.Empty);
    private PullRequestScreen _screen;

    internal PullRequestView(Shell shell, PhoneSession session, int id)
    {
        _shell = shell;
        _session = session;
        _page = session.PullRequest(id);
        _screen = new PullRequestScreen(id);
        Children.Add(_header);
        var (whole, body) = Scrolled(_page.RefreshAsync);
        _body = body;
        Children.Add(whole.At(row: 1));
        Children.Add(_footer.At(row: 2));
        _page.Changed += Draw;
        _session.Votes.Changed += Draw;
        _session.AutoComplete.Changed += Draw;
        _session.Publishing.Changed += Draw;
    }

    internal override bool IsOf(Screen screen) => screen is PullRequestScreen { Id: var id } && id == _page.Id;

    internal override void Show(Screen screen)
    {
        _screen = (PullRequestScreen)screen;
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
        _session.Votes.Changed -= Draw;
        _session.AutoComplete.Changed -= Draw;
        _session.Publishing.Changed -= Draw;
    }

    private void Draw()
    {
        var pr = _page.Shown;
        _header.Child = Part("header", [_page.Repository, _page.Address], () => ItemHeader.Build(
            _shell,
            ItemHeader.WithId(_shell, $"!{_page.Id}", _page.Id, Ui.Text(_page.Repository ?? string.Empty, colour: "Text.Secondary", wrap: false), isIdFirst: true),
            $"!{_page.Id} {_page.Title}",
            _page.Address));

        List<Control> parts = [];
        if (_page.Details.Trouble is { } trouble && !_page.Details.IsReading)
        {
            parts.Add(Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind switch
            {
                TroubleKind.NoNetwork when _page.Details.Value is null => "This pull request can be read when there is one: pull down to try again.",
                TroubleKind.NoNetwork => $"This is from {Trouble.Clock(_page.Details.ReadAt!.Value, _session.Time)}.",
                TroubleKind.TokenRefused or TroubleKind.MissingScope or TroubleKind.CannotBeRead or TroubleKind.AskedToWait or TroubleKind.Other => null,
            })));
        }
        else if (_page.Details.IsSlow || _page.Files.IsSlow)
        {
            parts.Add(Slow());
        }

        // Checks and votes are of that moment.
        _updated.Text = _page.Details.ReadAt is { } read ? $"Updated {Trouble.Clock(read, _session.Time)}" : "From the list, not read yet";
        parts.Add(Part("facts", [pr, _page.Title], () => Facts(pr)));
        parts.Add(Part("updated", [], () => Ui.Padded(_updated)));
        if (_page.Details.Value is { } details)
        {
            var names = new[] { "Overview", $"Comments {_page.Threads.Count}", _page.Files.Value is { } files ? $"Files {files.CountText}" : "Files" };
            parts.Add(Part("tabs", [_screen.Tab, .. names], () => Ui.Tabs(names, (int)_screen.Tab, i => _shell.Navigation.Replace(_screen with { Tab = (PullRequestTab)i }))));
            Fill(_tab, _screen.Tab switch
            {
                PullRequestTab.Comments => Comments(details),
                PullRequestTab.Files => [FilesTab(details)],
                PullRequestTab.Overview => Overview(details),
            });
            parts.Add(_tab);
        }
        else if (_page.Details.Trouble is null || _page.Details.IsReading)
        {
            parts.Add(Part("reading", [], () => Line("Reading")));
        }

        Fill(_body, parts);

        // Nothing is written to one that is completed or abandoned; a text that was begun stays in reach.
        var comment = new CommentScreen(CommentOn.PullRequest, _page.Id);
        var isOnComments = _screen.Tab == PullRequestTab.Comments;
        List<Control> foot = [];
        if (_page.Details.Value is null ? _page.Details.Trouble is not null : isOnComments)
        {
            var begun = _session.OwnComments.NotInSight(comment, _page.ThreadsShown(_screen.AllThreads).SelectMany(t => t.Comments.Select(c => new OwnComment(c.Id, t.Id))));

            // Without the pull request there is no Overview, and no way to a change of its description there.
            begun = _page.Details.Value is null ? [.. begun, .. _session.OwnComments.TextsNotInSight(comment, [])] : begun;
            foot.AddRange(OwnCommentRows.NotInSight(_shell, begun) is { } row ? [row] : []);
        }

        if (_session.CommentEntry(comment, isOnComments) is { } entry)
        {
            foot.Add(Part("comment", [entry], () => CommentField.Build(_shell, comment, entry)));
        }

        if (PullRequestFoot.Of(_session, _page) is { } under)
        {
            foot.Add(Part("buttons", [under.Above, under.Under, .. under.Buttons], () => PullRequestButtons.Build(_shell, _session, _page, under)));
        }

        // Where the buttons would be with the switch on.
        if (_screen.Tab == PullRequestTab.Overview && _shell.ShowsSwitchLine(_page))
        {
            foot.Add(Part("switch line", [], SwitchOff));
        }

        _footer.Child = Stacked(foot);
    }

    private Control SwitchOff()
    {
        var words = Ui.Flat(Ui.Text(SwitchLine.Words, colour: "Text.Accent"), () => _shell.Navigation.Push(new SettingsScreen(AtSwitch: true)), SwitchLine.Words);
        words.HorizontalAlignment = HorizontalAlignment.Stretch;
        words.HorizontalContentAlignment = HorizontalAlignment.Left;
        var cross = Ui.Flat(Ui.Icon("Icon.Close", colour: "Text.Secondary"), () =>
        {
            _shell.HideSwitchLine();
            Draw();
        }, SwitchLine.Hide);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(words);
        grid.Children.Add(cross.At(column: 1));
        return new Border { Child = grid, Padding = new Thickness(Sizes.Edge - Sizes.IconGap, Sizes.SmallGap), BorderThickness = new Thickness(0, 1, 0, 0) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }

    private Control Facts(PullRequestSnapshot? pr)
    {
        var title = Ui.Title(_page.Title ?? $"Pull request !{_page.Id}");
        var facts = Ui.Column(Sizes.Gap, title);
        if (pr is not null)
        {
            var badges = PullRequestPresenter.SummaryBadges(pr);
            if (badges.Count > 0)
            {
                facts.Children.Add(Ui.Wrapped([.. badges.Select(b => Ui.Badge(b.Text, Tone(b.Tone)))]));
            }

            if (PullRequestPresenter.WaitingForText(pr) is { } waiting)
            {
                facts.Children.Add(Ui.Small(waiting, "Text.Secondary"));
            }

            var author = PullRequestPresenter.Author(pr);
            facts.Children.Add(pr.CreatedAt is { } at
                ? Ui.Person(_session.Pictures, author, new AgeText(at, _session.Time, age => $"{author.Name}, {age} old", "Text.Secondary"))
                : Ui.Person(_session.Pictures, author));
            facts.Children.Add(Ui.Small($"{pr.SourceBranch} into {pr.TargetBranch}"));
        }

        return Ui.Padded(facts, Sizes.SmallGap);
    }

    // The badges' tones for environments are not used by a pull request.
    private static string Tone(BadgeTone tone) => Enum.TryParse<StatusKind>(tone.ToString(), out var status) ? status.ToString() : nameof(StatusKind.Neutral);

    private IReadOnlyList<Control> Overview(PullRequestDetails details)
    {
        var pr = details.Snapshot;
        var work = _page.WorkItems;
        var owner = _session.OwnComments.Of(_page);
        return
        [
            Part("description", [pr.Description, owner.Value], () =>
            {
                var text = Ui.Padded(
                    string.IsNullOrWhiteSpace(pr.Description) ? Ui.Text("No description", colour: "Text.Muted")
                        : new Folded(ThreadCard.Markdown(_shell, _session, _page.Mentions, pr.Description)),
                    Sizes.IconGap);

                // As it always was while it cannot be changed from here.
                return owner is OwnEdit ? new StackPanel { Children = { OwnCommentRows.Heading(_shell, "Description", owner), text } } : text;
            }),
            Part("checks", [pr], () => Checks(pr)),
            Part("reviewers", [pr], () => Reviewers(pr)),
            Part("work items", [work.Value, work.IsReading && work.Value is null, work.Trouble], () =>
            {
                var section = new StackPanel { Children = { Ui.Section("Work items", work.Value is { Count: > 0 } some ? Ui.Count(some.Count) : null) } };
                section.Children.AddRange(work.Value switch
                {
                    { Count: > 0 } items => items.Select(i => ItemRows.WorkItem(_shell, i, withType: true)),
                    { } => [Line("No work item is linked.")],
                    null => [Line(work.Trouble is { } trouble && !work.IsReading ? trouble.Text : "Reading")],
                });
                return section;
            }),
        ];
    }

    private Control Checks(PullRequestSnapshot pr)
    {
        var checks = PullRequestPresenter.Checks(pr);
        var section = new StackPanel { Children = { Ui.Section("Checks") } };
        if (PullRequestPresenter.ChecksSummaryLine(checks, pr.MergesCleanly, pr.DetailsLoaded) is { } summary)
        {
            section.Children.Add(Ui.Padded(Ui.Small(summary, "Text.Secondary"), Sizes.Gap, Sizes.SmallGap));
        }

        section.Children.AddRange(checks.Count == 0
            ? [Line("No checks run on this pull request.")]
            : checks.Select(c => Fact(Ui.StatusIcon(c.Status), c.Name, c.Metadata, tap: c.RunId is { } run ? () => _shell.OpenLink(_session.RunAddress(run)) : null)));
        return section;
    }

    private Control Reviewers(PullRequestSnapshot pr)
    {
        var section = new StackPanel { Children = { Ui.Section("Reviewers") } };
        var policies = PullRequestPresenter.ReviewerPolicies(pr).Select(p => Fact(Ui.StatusIcon(p.Status), p.Name, p.Metadata));
        var people = PullRequestPresenter.Reviewers(pr).Select(r => Fact(new Avatar(r.Person ?? new PersonKey(null, r.Name), _session.Pictures), r.Name, r.Metadata, r.Status));
        section.Children.AddRange(policies.Concat(people));
        if (section.Children.Count == 1)
        {
            section.Children.Add(Line("Nobody is asked to review."));
        }

        return section;
    }

    private static Control Fact(Control icon, string name, string detail, StatusKind? status = null, Action? tap = null) =>
        Ui.ListRow(icon, Ui.Text(name), Ui.Small(detail, status is null or StatusKind.Neutral ? "Text.Muted" : $"Status.{status}.Foreground"), tap is null ? name : $"{name}, {detail}", tap);

    private IReadOnlyList<Control> Comments(PullRequestDetails details)
    {
        if (_page.Threads.Count == 0)
        {
            return [Part("no comments", [], () => Line("Nobody has commented."))];
        }

        var all = _page.ShowsAll(_screen.AllThreads);
        var choice = Part("choice", [all, _page.OpenThreads, _page.Threads.Count], () =>
        {
            var row = Ui.Wrapped(
                Ui.Chip($"Open {_page.OpenThreads}", !all, () => _shell.Navigation.Replace(_screen with { AllThreads = false })),
                Ui.Chip($"All {_page.Threads.Count}", all, () => _shell.Navigation.Replace(_screen with { AllThreads = true })),
                Ui.Small("Newest first"));
            return Ui.Padded(row, Sizes.Gap, 0);
        });
        var threads = _page.ThreadsShown(_screen.AllThreads);
        return
        [
            choice,
            .. threads.Count == 0 ? [Part("none open", [], () => Line("No thread is open."))] : threads.Select(Thread),
        ];
    }

    private Control Thread(PullRequestThread thread)
    {
        var file = _page.FileOf(thread);

        // A card stays while it says the same: its thumbs follow the likes by themselves.
        thread = _page.CardOf(thread);
        return Part($"thread {thread.Id}", [thread, file?.Path, .. thread.Comments.Select(c => _session.OwnComments.Of(_page, thread, c).Value)], () => ThreadCard.Build(
            _shell, _session, _page, thread, thread.Location ?? "On the pull request",
            file is null ? null : () => _shell.Navigation.Push(new FileScreen(_page.Id, file.Path, thread.Id))));
    }

    private Control FilesTab(PullRequestDetails details) => Part("files", [_page.Files.Value, _page.Files.Trouble, _page.Files.IsReading, details, _page.Marks?.Version], () =>
    {
        var list = new StackPanel();
        if (_page.Files.Trouble is { } trouble && !_page.Files.IsReading)
        {
            list.Children.Add(TroubleBanner(trouble));
        }

        if (_page.Files.Value is not { } files)
        {
            if (list.Children.Count == 0)
            {
                list.Children.Add(Line("Reading"));
            }

            return list;
        }

        list.Children.Add(Ui.Padded(Ui.Small(files.SummaryText), Sizes.IconGap));
        var marks = _page.Marks is { IsRead: true } read ? read : null;
        if (marks is not null && files.Shown.Count > 0)
        {
            list.Children.Add(ViewedViews.Head(marks, files.Shown));
        }

        string? folder = null;
        foreach (var file in files.Shown)
        {
            if (marks is { HideViewed: true } && marks.IsViewed(file))
            {
                continue;
            }

            if (!string.Equals(folder, file.Folder, StringComparison.OrdinalIgnoreCase))
            {
                folder = file.Folder;
                list.Children.Add(new Border
                {
                    Child = Ui.Small(folder.Length == 0 ? "/" : folder, "Text.Secondary", bold: true),
                    Padding = new Thickness(Sizes.Edge, 10, Sizes.Edge, 6),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                }.Token(Border.BackgroundProperty, "Surface.Raised").Token(Border.BorderBrushProperty, "Border.Subtle"));
            }

            var row = FileRow(file, _page.OpenThreadsOn(file), marks?.StateOf(file), () => _shell.Navigation.Push(new FileScreen(_page.Id, file.Path)));
            list.Children.Add(marks is null ? row : ViewedViews.WithBox(row, marks, file));
        }

        if (marks is not null && ViewedViews.Hidden(marks, files.Shown) is { } hidden)
        {
            list.Children.Add(hidden);
        }

        if (files.MoreText is { Length: > 0 } more)
        {
            list.Children.Add(Line(more));
        }

        return list;
    });

    /// <param name="viewed">Its mark; null while the marks are not there, and then the row has no box.</param>
    private static Control FileRow(ChangedFile file, int comments, FileViewedState? viewed, Action open)
    {
        var (letter, word, tone) = file.Kind switch
        {
            FileChangeKind.Added => ("A", "Added", StatusKind.Succeeded),
            FileChangeKind.Deleted => ("D", "Deleted", StatusKind.Failed),
            FileChangeKind.Renamed => ("R", "Renamed", StatusKind.Waiting),
            FileChangeKind.Edited => ("M", "Edited", StatusKind.Running),
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = Sizes.IconGap };
        var type = FileType.Of(file.Name);
        grid.Children.Add(Ui.Icon(type.Icon, colour: type.Token));
        var text = Ui.Column(3, Ui.Text(file.Name, colour: viewed == FileViewedState.Viewed ? "Text.Muted" : "Text.Primary"));
        if (viewed == FileViewedState.ChangedSinceViewed)
        {
            text.Children.Add(Ui.Small(ViewedViews.Changed, "Status.Waiting.Foreground", bold: true));
        }

        if (file.OriginalPath is { } original)
        {
            text.Children.Add(Ui.Small($"from {original.TrimStart('/')}"));
        }

        text.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(text.At(column: 1));
        if (comments > 0)
        {
            var count = Ui.Row(Sizes.SmallGap, Ui.Icon("Icon.Comment", Sizes.SmallIcon), Ui.Small(Ui.Count(comments), "Text.Secondary"));
            grid.Children.Add(count.At(column: 2));
        }

        grid.Children.Add(Ui.Badge(letter, tone).At(column: 3));

        // The box lies over the end of the row.
        grid.Margin = new Thickness(0, 0, viewed is null ? 0 : Sizes.Touch - Sizes.SmallGap, 0);
        var state = viewed switch
        {
            FileViewedState.Viewed => ", viewed",
            FileViewedState.ChangedSinceViewed => ", changed since you viewed it",
            FileViewedState.NotViewed or null => null,
        };
        return Ui.RowOf(grid, $"{file.Name}, {word}{(comments > 0 ? $", {comments} open comments" : null)}{state}", open);
    }
}
