using Avalonia;
using Avalonia.Controls.Primitives;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The row under a page's toolbar that chooses the project it shows: a <see cref="CountPill"/> for each choice, on as many
/// lines as they need. The same row on every page: My work gives its own choices, with "All" and how much needs me, the
/// others the window's (<see cref="ProjectSwitch"/>). Takes no room without a choice, as with one project.
/// </summary>
public class ProjectRow : TemplatedControl
{
    public static readonly StyledProperty<IReadOnlyCollection<ProjectChoice>?> ChoicesProperty =
        AvaloniaProperty.Register<ProjectRow, IReadOnlyCollection<ProjectChoice>?>(nameof(Choices));

    public IReadOnlyCollection<ProjectChoice>? Choices
    {
        get => GetValue(ChoicesProperty);
        set => SetValue(ChoicesProperty, value);
    }
}
