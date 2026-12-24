using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The project a row is of, as an outlined badge: nothing until something around it says which
/// (<see cref="ProjectProperty"/>, which a list of one project's rows sets for all of them), so the same row says no project
/// on a page of one.
/// </summary>
public class ProjectChip : Badge
{
    /// <summary>The project's name, for every chip inside the element it is set on; null: none shows.</summary>
    public static readonly AttachedProperty<string?> ProjectProperty =
        AvaloniaProperty.RegisterAttached<ProjectChip, Control, string?>("Project", inherits: true);

    public ProjectChip()
    {
        Tone = BadgeTone.Draft;
        TextTrimming = TextTrimming.CharacterEllipsis;
        IsVisible = false;
    }

    public static string? GetProject(Control element) => element?.GetValue(ProjectProperty);

    public static void SetProject(Control element, string? value) => element?.SetValue(ProjectProperty, value);

    protected override Type StyleKeyOverride => typeof(Badge);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ProjectProperty)
        {
            var name = GetProject(this);
            Text = name;
            IsVisible = !string.IsNullOrEmpty(name);
            ToolTip.SetTip(this, IsVisible ? $"Project: {name}" : null);
        }
    }
}
