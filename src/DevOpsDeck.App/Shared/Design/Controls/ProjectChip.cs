using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The project a row is of, as an outlined badge: nothing until something around it says which
/// (<see cref="ProjectProperty"/>, which a list of one project's rows sets for all of them), so the same row says no project
/// on a page of one. <see cref="HiddenProperty"/> takes the chips away where all the rows shown are of one project, which
/// the rows still name.
/// </summary>
public class ProjectChip : Badge
{
    /// <summary>The project's name, for every chip inside the element it is set on; null: none shows.</summary>
    public static readonly AttachedProperty<string?> ProjectProperty =
        AvaloniaProperty.RegisterAttached<ProjectChip, Control, string?>("Project", inherits: true);

    /// <summary>Hides every chip inside the element it is set on.</summary>
    public static readonly AttachedProperty<bool> HiddenProperty =
        AvaloniaProperty.RegisterAttached<ProjectChip, Control, bool>("Hidden", inherits: true);

    public ProjectChip()
    {
        Tone = BadgeTone.Draft;
        TextTrimming = TextTrimming.CharacterEllipsis;
        IsVisible = false;
    }

    public static string? GetProject(Control element) => element?.GetValue(ProjectProperty);

    public static void SetProject(Control element, string? value) => element?.SetValue(ProjectProperty, value);

    public static bool GetHidden(Control element) => element?.GetValue(HiddenProperty) ?? false;

    public static void SetHidden(Control element, bool value) => element?.SetValue(HiddenProperty, value);

    protected override Type StyleKeyOverride => typeof(Badge);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ProjectProperty || change.Property == HiddenProperty)
        {
            var name = GetProject(this);
            Text = name;
            IsVisible = !GetHidden(this) && !string.IsNullOrEmpty(name);
            ToolTip.SetTip(this, IsVisible ? $"Project: {name}" : null);
        }
    }
}
