using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>A folder of a repository on a branch: folders, files, and its README under them.</summary>
internal sealed class FolderView : ScreenView
{
    // Rows are drawn as far as they are scrolled to: a folder can have thousands.
    private const int Drawn = 60;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly CodeFolderScreen _screen;
    private readonly FolderPage _page;
    private readonly StackPanel _header = new();
    private readonly StackPanel _body;
    private int _drawn = Drawn;

    internal FolderView(Shell shell, PhoneSession session, CodeFolderScreen screen)
    {
        _shell = shell;
        _session = session;
        _screen = screen;
        _page = session.Folder(screen);
        Children.Add(_header);
        (var whole, _body) = Scrolled(_page.RefreshAsync, taken: () =>
        {
            _drawn = int.MaxValue;
            Draw();
        });
        var scroll = (ScrollViewer)_body.Parent!;
        scroll.ScrollChanged += (_, _) =>
        {
            if (_drawn < _page.Content.Value?.Entries.Count && scroll.Offset.Y + (2 * scroll.Viewport.Height) > scroll.Extent.Height)
            {
                _drawn += Drawn;
                Draw();
            }
        };
        Children.Add(whole.At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen == _screen;

    internal override async void Opened()
    {
        await _page.OpenAsync();
        if (_page.Content.Value?.File is { } file && _shell.Navigation.Top == _screen)
        {
            // A link does not say whether its path is a file's.
            _shell.Navigation.Replace(new CodeFileScreen(_page.Repository, _page.Branch, file));
        }
    }

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        var name = _page.RepositoryName ?? "Repository";
        Fill(_header, Part("bar", [name, _page.Address], () => ItemHeader.Build(
            _shell, Ui.Text(name, bold: true, wrap: false), _page.Path == "/" ? name : $"{name}, {_page.Path[1..]}", _page.Address, Search(name))));

        var content = _page.Content;
        List<Control> parts = [];
        if (!_page.IsEmpty)
        {
            parts.Add(Part("where", [], Where));
        }

        if (_page.Trouble is { } trouble && !content.IsReading)
        {
            parts.Add(Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind switch
            {
                TroubleKind.NoNetwork when content.Value is null => "Pull down to try again.",
                TroubleKind.CannotBeRead => "The button above has the other branches.",
                TroubleKind.NoNetwork or TroubleKind.TokenRefused or TroubleKind.MissingScope or TroubleKind.AskedToWait or TroubleKind.Other => null,
            })));
        }

        if (content.IsSlow)
        {
            parts.Add(Slow());
        }

        if (_page.IsEmpty)
        {
            parts.Add(Part("empty", [], () => Line("This repository is empty: nothing was pushed to it yet.")));
        }
        else if (content.Value is { } value)
        {
            if (value.Entries.Count == 0 && value.File is null)
            {
                parts.Add(Part("none", [], () => Line("Nothing is in this folder.")));
            }

            parts.AddRange(value.Entries.Take(_drawn).Select(e => Part($"entry {e.Path}", [e], () => Row(e))));
            if (_drawn >= value.Entries.Count)
            {
                parts.AddRange(Readme());
            }
        }
        else if (_page.Trouble is null || content.IsReading)
        {
            parts.Add(Part("reading", [], () => Line("Reading")));
        }

        Fill(_body, parts);
    }

    // Looks in this repository's code; an empty one has none.
    private Button? Search(string name) => _page.IsEmpty ? null : Ui.Flat(Ui.Icon("Icon.Search", Sizes.BarIcon),
        () => _shell.Navigation.Push(SearchScreen.Above(_shell.Navigation.Stack, _page.Repository, _page.Branch)), $"Search in {name}");

    // The button with the branch, and the path beside it, or under it when both do not fit.
    private Control Where()
    {
        var branch = new DockPanel { HorizontalSpacing = Sizes.Gap };
        var (icon, chevron) = (Ui.Icon("Icon.Phone.Branch", Sizes.SmallIcon), Ui.Icon("Icon.ChevronDown", Sizes.SmallIcon));
        DockPanel.SetDock(chevron, Dock.Right);
        branch.Children.AddRange([icon, chevron, Ui.Text(_page.Branch, TextSize.Small, wrap: false)]);
        var choose = Ui.Flat(branch, () => _shell.Navigation.Push(new BranchSheet(_page.Repository, _page.Branch)), $"Branch {_page.Branch}, choose another");
        choose.BorderThickness = new Thickness(1);
        choose.CornerRadius = new CornerRadius(Sizes.Radius);
        choose.Token(Button.BorderBrushProperty, "Border.Strong").Token(Button.BackgroundProperty, "Surface.Raised");
        var where = Ui.Wrapped(choose);
        where.ItemSpacing = Sizes.IconGap;
        if (_page.Path != "/")
        {
            where.Children.Add(Ui.Small(string.Join(" / ", _page.Path[1..].Split('/')), "Text.Secondary"));
        }

        return new Border { Child = where, Padding = new Thickness(Sizes.Edge, 0, Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }

    private Control Row(FolderEntry entry)
    {
        var name = Ui.Text(entry.Name);
        return entry.Kind switch
        {
            FolderEntryKind.Folder => Ui.ListRow(Ui.Icon("Icon.Folder", colour: "FileKind.Config"), name, null, $"Folder {entry.Name}",
                () => _shell.Navigation.Push(new CodeFolderScreen(_page.Repository, _page.Branch, entry.Path))),
            FolderEntryKind.Submodule => Ui.ListRow(Ui.Icon("Icon.Folder", colour: "Text.Muted"), name, Ui.Small("A submodule: it is in another repository"), entry.Name, null),
            FolderEntryKind.File => FileRow(entry, name),
        };
    }

    private Control FileRow(FolderEntry entry, Control name)
    {
        var type = FileType.Of(entry.Name);
        return Ui.ListRow(Ui.Icon(type.Icon, colour: type.Token), name, null, entry.Name,
            () => _shell.Navigation.Push(new CodeFileScreen(_page.Repository, _page.Branch, entry.Path)));
    }

    private IEnumerable<Control> Readme()
    {
        var readme = _page.Readme;
        if (readme.Value is { } value)
        {
            yield return Part("readme name", [value.Name], () => Ui.Section(value.Name));
            yield return Part("readme", [value, _page.ReadmeText], () => value switch
            {
                ReadmeShown => Ui.Padded(ThreadCard.Markdown(_shell, _session, NoMentions.Instance, _page.ReadmeText!), Sizes.IconGap, Sizes.Edge),
                ReadmeNotShown refused => Line(refused.Reason),
            });
        }
        else if (readme.IsReading)
        {
            yield return Part("readme reading", [readme.IsSlow], () => Line(readme.IsSlow ? "Azure DevOps is slow to answer, still reading the README" : "Reading the README"));
        }

        if (readme.Trouble is { } trouble && !readme.IsReading)
        {
            yield return Part("readme trouble", [trouble], () => TroubleBanner(trouble));
        }
    }

    /// <summary>A number in a README may be anything, so it stays a number.</summary>
    private sealed class NoMentions : IMarkdownMentions
    {
        internal static readonly NoMentions Instance = new();

        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public MarkdownMention? Find(MentionKind kind, int id) => null;

        public MarkdownPerson? FindPerson(Guid id) => null;
    }
}

/// <summary>The branches of a repository, the default one first.</summary>
internal sealed class BranchSheetView : SheetView
{
    /// <summary>How many are drawn; the filter finds the others.</summary>
    private const int Drawn = 100;

    private readonly BranchSheet _screen;
    private readonly BranchesPage _page;

    internal BranchSheetView(Shell shell, PhoneSession session, BranchSheet screen)
        : base(shell, "Branches")
    {
        _screen = screen;
        _page = session.Branches(screen.Repository);
        _page.Show(string.Empty);
        Head.Child = Ui.Padded(Ui.Filter("Filter branches", string.Empty, _page.Show), Sizes.SmallGap);
        _page.Changed += Draw;
        Draw();
    }

    // Its height stays while the filter makes the list shorter, or the box would move under the finger.
    protected override bool IsTall => true;

    internal override bool IsOf(Screen screen) => screen == _screen;

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        List<Control> rows = [];
        if (_page.Trouble is { } trouble && !_page.All.IsReading)
        {
            rows.Add(Part("trouble", [trouble], () => TroubleBanner(trouble)));
        }
        else if (_page.All.Value is null)
        {
            rows.Add(Part("reading", [_page.All.IsSlow], () => Line(_page.All.IsSlow ? "Azure DevOps is slow to answer, still reading" : "Reading")));
        }

        // The one that is shown comes after the default one, or it would be far down among two hundred.
        var shown = _page.Shown.OrderBy(b => b == _page.Default ? 0 : b == _screen.Branch ? 1 : 2).ToList();
        rows.AddRange(shown.Take(Drawn).Select(b => Part($"branch {b}", [], () =>
            Choice(b, b == _page.Default ? "default" : null, b == _screen.Branch, () => Shell.Navigation.Switch(b)))));
        if (shown.Count > Drawn)
        {
            rows.Add(Part("first", [shown.Count], () => Line($"The first {Drawn} of {Ui.Count(shown.Count)} are shown. The filter finds the others.")));
        }

        if (_page.Words is { } words)
        {
            rows.Add(Part("words", [words], () => Line(words)));
        }

        Fill(Rows, rows);
    }
}
