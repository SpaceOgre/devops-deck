using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>The fields of a new tag; a kind of tag's own view gives it the field its name is chosen in.</summary>
public partial class TagFormView : UserControl
{
    /// <summary>The label of the name's row: <c>Version</c>, <c>Name</c>.</summary>
    public static readonly StyledProperty<string> NameLabelProperty = AvaloniaProperty.Register<TagFormView, string>(nameof(NameLabel), "Name");

    /// <summary>The control the name is chosen or typed in.</summary>
    public static readonly StyledProperty<Control?> NameFieldProperty = AvaloniaProperty.Register<TagFormView, Control?>(nameof(NameField));

    public TagFormView() => InitializeComponent();

    public string NameLabel
    {
        get => GetValue(NameLabelProperty);
        set => SetValue(NameLabelProperty, value);
    }

    public Control? NameField
    {
        get => GetValue(NameFieldProperty);
        set => SetValue(NameFieldProperty, value);
    }
}
