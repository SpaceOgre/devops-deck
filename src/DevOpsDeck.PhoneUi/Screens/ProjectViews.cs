using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>What stands for one of the phone's projects: its two letters in a square, and its row.</summary>
internal static class ProjectSign
{
    internal static Border Of(ProjectRow project)
    {
        // These letters stop growing before they need another square.
        var letters = Ui.Text(project.Letters, TextSize.InBar, project.IsShown ? "Text.Accent" : "Text.Secondary", bold: true, wrap: false);
        letters.HorizontalAlignment = HorizontalAlignment.Center;
        letters.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Child = letters,
            Width = Sizes.ProjectSign,
            Height = Sizes.ProjectSign,
            CornerRadius = new CornerRadius(Sizes.Radius),
            BorderThickness = new Thickness(1.5),
        }.Token(Border.BorderBrushProperty, project.IsShown ? "Text.Accent" : "Border.Strong").Token(Border.BackgroundProperty, project.IsShown ? "Surface.Selected" : "Surface.Raised");
    }

    /// <summary>The button over every place; null while there is nothing to choose between.</summary>
    internal static Button? Button(Shell shell)
    {
        if (Host.App.Projects is not { HasSeveral: true, Shown: { } shown })
        {
            return null;
        }

        // No wider than a finger needs: the title beside it has little room on a narrow phone.
        var button = Ui.Flat(Of(shown), () => shell.Navigation.Push(new ProjectSheet()), $"Project {shown.Name}, choose another project");
        button.Padding = default;
        return button;
    }

    internal static Control Row(ProjectRow project, IReadOnlyList<string> under, Control? right, string name, Action tap)
    {
        var sign = Of(project);
        sign.VerticalAlignment = VerticalAlignment.Center;
        var words = Ui.Column(2, [Ui.Text(project.Name, bold: true), .. under.Select(u => Ui.Small(u))]);
        words.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = Sizes.IconGap, Children = { sign, words.At(column: 1) } };
        if (right is not null)
        {
            right.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(right.At(column: 2));
        }

        return Ui.RowOf(grid, name, tap);
    }

    /// <summary>The way to one more project, or that there is no room for one.</summary>
    internal static Control Add(Phone.PhoneApp app, Action? before = null)
    {
        if (!app.Projects.CanAdd)
        {
            return Ui.Padded(Ui.Small($"This phone can have {ProjectLimit.Most} projects. Remove one to add another."), Sizes.IconGap, Sizes.IconGap);
        }

        var plus = Ui.Icon("Icon.Plus", colour: "Text.Accent");
        plus.HorizontalAlignment = HorizontalAlignment.Center;
        var words = Ui.Text("Add a project\u2026", colour: "Text.Accent");
        words.VerticalAlignment = VerticalAlignment.Center;
        return Ui.RowOf(
            new Grid { ColumnDefinitions = new ColumnDefinitions($"{Sizes.ProjectSign},*"), ColumnSpacing = Sizes.IconGap, Children = { plus, words.At(column: 1) } },
            "Add a project",
            () =>
            {
                before?.Invoke();
                app.Projects.Add();
            });
    }
}

/// <summary>The phone's projects: a tap shows another one, in the place that is open.</summary>
internal sealed class ProjectSheetView : SheetView
{
    private readonly Phone.PhoneApp _app;

    internal ProjectSheetView(Shell shell, Phone.PhoneApp app)
        : base(shell, "Project")
    {
        _app = app;
        _app.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is ProjectSheet;

    internal override void Closed()
    {
        _app.Changed -= Draw;
        _app.Projects.Forget();
    }

    private void Draw()
    {
        var projects = _app.Projects;
        Head.Child = Part("problem", [projects.Problem], () => projects.Problem is { } problem ? Ui.Banner(problem, "Waiting") : new Border());
        Fill(Rows,
        [
            .. projects.All.Select(p => Part($"project {p.Id}", [p], () => Row(p))),
            Part("add", [projects.CanAdd], () => ProjectSign.Add(_app, Close)),
        ]);
    }

    private Control Row(ProjectRow project)
    {
        var row = ProjectSign.Row(
            project, [project.Team], project.IsShown ? Ui.Icon("Icon.Check", colour: "Text.Accent") : null,
            $"{project.Name}, {project.Team}{(project.IsShown ? ", shown" : null)}", () => Choose(project));
        return project.IsShown ? new Border { Child = row }.Token(Border.BackgroundProperty, "Surface.Selected") : row;
    }

    // It closes this sheet too: nothing that was open is of the other project.
    private void Choose(ProjectRow project)
    {
        if (project.IsShown)
        {
            Close();
        }
        else
        {
            _ = _app.Projects.SwitchAsync(project.Id);
        }
    }
}

/// <summary>One of the phone's projects in Settings, shown or not: its team, its team profile and removing it.</summary>
internal sealed class ProjectView : ScreenView
{
    private readonly Shell _shell;
    private readonly Phone.PhoneApp _app;
    private readonly Guid _id;
    private readonly StackPanel _rows = new() { MaxWidth = Sizes.Reading };

    internal ProjectView(Shell shell, Phone.PhoneApp app, Guid id)
    {
        (_shell, _app, _id) = (shell, app, id);
        var title = Ui.Title(Row?.Name ?? "Project");
        var header = Ui.Column(0, Ui.BackButton(app.Back), Ui.Padded(title));
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        Children.Add(ScrollHandle.Over(new ScrollViewer { Content = _rows }).At(row: 1));
        app.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    private ProjectRow? Row => _app.Projects.All.FirstOrDefault(p => p.Id == _id);

    internal override bool IsOf(Screen screen) => screen is ProjectScreen { Project: var id } && id == _id;

    internal override void Closed() => _app.Changed -= Draw;

    private void Draw()
    {
        if (Row is not { } project)
        {
            Fill(_rows, Part("gone", [], () => Line("This project is not on the phone any more.")));
            return;
        }

        Fill(_rows,
            Part("team", [project.Team], () => Ui.Setting(
                project.Team, "the team whose sprints you see", Ui.Text("Change", colour: "Text.Accent"), $"{project.Team}, change the team", () => _app.Projects.ChangeTeam(_id))),
            Part("profile heading", [], () => Ui.Section("Team profile")),
            Part("profile", [_app.Profiles.Of(_id), _app.Profiles.RefusalOf(_id)], Profile),
            Part("project heading", [], () => Ui.Section("This project")),
            Part("remove", [_app.Projects.HasSeveral], () => _app.Projects.HasSeveral
                ? Ui.Setting("Remove from this phone", "its lists and its team profile. Comments that are not sent stay", null, $"Remove {project.Name} from this phone", () => _shell.Navigation.Push(new RemoveProjectSheet(_id)), "Status.Failed.Foreground")
                : Line("It is the only project on this phone. To remove it, disconnect in Settings.")));
    }

    // A file exported on the computer, read once: Android's own list of files opens, and nothing is sent.
    private StackPanel Profile()
    {
        var block = new StackPanel();
        if (_app.Profiles.RefusalOf(_id) is { } refusal)
        {
            var banner = Ui.Banner(refusal, "Failed");
            AutomationProperties.SetLiveSetting(banner, AutomationLiveSetting.Polite);
            block.Children.Add(banner);
        }

        if (_app.Profiles.Of(_id) is not { } profile)
        {
            block.Children.Add(Ui.Setting("No profile", TeamProfile.Offer, Ui.Text("Choose", colour: "Text.Accent"), "Choose a team profile", Choose));
            return block;
        }

        if (profile.Problem is { } problem)
        {
            block.Children.Add(Ui.Banner($"{problem} It is not used.", "Waiting"));
        }

        var under = string.Join(' ', new[] { profile.Has, profile.From(_app.Environment.Time) }.OfType<string>());
        block.Children.Add(Ui.Setting(profile.Name, under, Ui.Text("Replace", colour: "Text.Accent"), $"{profile.Name}, {under}. Replace the team profile", Choose));
        block.Children.Add(Ui.Setting("Remove the profile", "from this phone only", null, "Remove the team profile", () => _app.Profiles.Remove(_id)));
        return block;

        void Choose()
        {
            if (Host.Device.Files.ChooseProfile(_id) is { } why)
            {
                Shell.Current?.Notice(why);
            }
        }
    }
}

/// <summary>The question before a project is removed from the phone.</summary>
internal sealed class RemoveProjectView : SheetView
{
    private readonly Phone.PhoneApp _app;
    private readonly Guid _id;

    internal RemoveProjectView(Shell shell, Phone.PhoneApp app, Guid id)
        : base(shell, $"Remove {app.Settings.Find(id)?.Connection.Project} from this phone?")
    {
        (_app, _id) = (app, id);
        Fill(Rows, [.. app.Projects.RemovingWords(id).Select(w => Ui.Padded(Ui.Text(w), Sizes.Gap))]);
        var remove = Ui.Primary("Remove", () => _ = _app.Projects.RemoveAsync(_id), isDanger: true);
        var keep = Ui.Secondary("Keep it", Close);
        keep.HorizontalAlignment = HorizontalAlignment.Stretch;
        Foot.Child = Ui.Padded(Ui.Column(Sizes.Gap, keep, remove), Sizes.IconGap, Sizes.IconGap);
        _app.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is RemoveProjectSheet { Project: var id } && id == _id;

    internal override void Closed()
    {
        _app.Changed -= Draw;
        _app.Projects.Forget();
    }

    // The one on screen cannot be left while something of it is being sent.
    private void Draw() =>
        Head.Child = Part("problem", [_app.Projects.Problem], () => _app.Projects.Problem is { } problem ? Ui.Banner(problem, "Waiting") : new Border());
}

/// <summary>A team profile was chosen for one project and names another: whether it is for that one.</summary>
internal sealed class ProfileForView : SheetView
{
    private readonly Guid _id;

    internal ProfileForView(Shell shell, Phone.PhoneApp app, Guid id)
        : base(shell, $"Use it for {app.Settings.Find(id)?.Connection.Project}?")
    {
        _id = id;
        var name = app.Settings.Find(id)?.Connection.Project;
        Fill(Rows,
        [
            Ui.Padded(Ui.Text($"This team profile is made for {name}, another project on this phone."), Sizes.Gap),
            .. app.Profiles.Of(id) is { } there ? [Ui.Padded(Ui.Text($"It replaces the profile {there.Name} there."), Sizes.Gap)] : Array.Empty<Control>(),
        ]);
        var no = Ui.Secondary("Do not use it", Close);
        no.HorizontalAlignment = HorizontalAlignment.Stretch;
        Foot.Child = Ui.Padded(Ui.Column(Sizes.Gap, no, Ui.Primary($"Use it for {name}", () =>
        {
            // The page of that project says what it has now.
            app.Profiles.UseOffered(id);
            shell.Navigation.Push(new ProjectScreen(id));
        })), Sizes.IconGap, Sizes.IconGap);
    }

    internal override bool IsOf(Screen screen) => screen is ProfileForSheet { Project: var id } && id == _id;
}
