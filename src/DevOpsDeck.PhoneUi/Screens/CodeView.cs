using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The Code tab of the Code place: the project's repositories, those opened recently first.</summary>
internal sealed class CodeView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly RepositoriesPage _page;
    private readonly Border _title = new();
    private readonly Border _tabs = new();
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _body;
    private readonly Border _filter;

    internal CodeView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _page = session.Code;
        _filter = Ui.Padded(Ui.Filter("Filter repositories", _page.Filter, _page.Show), Sizes.IconGap, 0);
        var header = Ui.Column(0, PlaceHeader.Around(shell, PlaceHeader.Words(_title, _line)), _tabs, _says);
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        (var whole, _body) = Scrolled(session.CodePlace.RefreshAsync, ScrollWords.Heading);
        Children.Add(whole.At(row: 1));
        session.CodePlace.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => CodeTop.IsShown(_session, screen, CodeTab.Code);

    internal override void Opened() => _ = _session.CodePlace.OpenAsync();

    internal override void Closed() => _session.CodePlace.Changed -= Draw;

    private void Draw()
    {
        var all = _page.All;
        var name = _session.CodePlace.Name;
        _title.Child = Part("title", [name], () =>
        {
            var title = PlaceHeader.Title(name);
            AutomationProperties.SetHeadingLevel(title, 1);
            return title;
        });
        var tabs = _session.CodePlace.Tabs;
        _tabs.Child = Part("tabs", [.. tabs], () => CodeTop.Tabs(_shell, _session.CodePlace, tabs));
        _line.Line = _page.Line;
        var at = all.ReadAt is { } read ? Trouble.Clock(read, _session.Time) : null;
        var trouble = all.IsReading ? null : _page.Trouble;
        Fill(_says, Says(all.IsSlow, trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, trouble.Kind switch
        {
            TroubleKind.NoNetwork when at is not null => $"This list is from {at}.",
            TroubleKind.NoNetwork => "Pull down to try again.",
            TroubleKind.TokenRefused or TroubleKind.MissingScope or TroubleKind.CannotBeRead or TroubleKind.AskedToWait or TroubleKind.Other => null,
        }))));

        List<Control> parts = [_filter];
        if (_page.ShownRecent is { Count: > 0 } recent)
        {
            parts.Add(Part("recent", [], () => Ui.Section("Opened recently")));
            parts.AddRange(recent.Select(r => Part($"recent {r.Id}", [r], () => Row(r.Id, r.Name, r.Branch, isRecent: true))));
        }

        var shown = _page.Shown;
        if (all.Value is null)
        {
            parts.Add(Part("no value", [all.IsReading], () => Line(all.IsReading ? "Reading" : "Not read yet")));
        }
        else if (shown.Count == 0)
        {
            var none = all.Value.Count == 0 ? "This project has no repositories that you can see." : "No repository matches the filter.";
            parts.Add(Part("none", [none], () => Line(none)));
        }
        else
        {
            parts.Add(Part("all", [], () => Ui.Section("All repositories")));
            parts.AddRange(shown.Select(r => Part($"all {r.Id}", [r], () => Row(r.Id, r.Name, r.DefaultBranch, isRecent: false))));
        }

        Fill(_body, parts);
    }

    private Control Row(Guid id, string name, string branch, bool isRecent)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = Sizes.IconGap };
        row.Children.Add(Ui.Icon("Icon.Folder", colour: isRecent ? "Text.Accent" : "Text.Secondary"));
        row.Children.Add(Ui.Text(name).At(column: 1));
        if (isRecent)
        {
            // A long branch is cut before the name is.
            var on = Ui.Text(branch, TextSize.Small, "Text.Muted", wrap: false);
            on.MaxWidth = Sizes.Beside;
            row.Children.Add(on.At(column: 2));
        }

        return Ui.RowOf(row, isRecent ? $"{name}, branch {branch}, opened recently" : name, () => _shell.Navigation.Push(new CodeFolderScreen(id, branch, "/")));
    }
}
