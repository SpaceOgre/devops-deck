using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>The fields of a new tag; a kind of tag's own view gives it the field its name is chosen in.</summary>
public partial class TagFormView : UserControl
{
    /// <summary>The label of the name's row: <c>Version</c>, <c>Name</c>.</summary>
    public static readonly StyledProperty<string> NameLabelProperty = AvaloniaProperty.Register<TagFormView, string>(nameof(NameLabel), "Name");

    /// <summary>The control the name is chosen or typed in.</summary>
    public static readonly StyledProperty<Control?> NameFieldProperty = AvaloniaProperty.Register<TagFormView, Control?>(nameof(NameField));

    /// <summary>The control the repository is chosen in; null where it is given.</summary>
    public static readonly StyledProperty<Control?> RepositoryFieldProperty = AvaloniaProperty.Register<TagFormView, Control?>(nameof(RepositoryField));

    public TagFormView()
    {
        InitializeComponent();
        // The list that had the focus is gone: back to the button that opened it.
        Chooser.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && !Chooser.IsVisible && IsLoaded)
            {
                Dispatcher.UIThread.Post(() => CommitButton.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
            }
        };
    }

    public string NameLabel
    {
        get => GetValue(NameLabelProperty);
        set => SetValue(NameLabelProperty, value);
    }

    public Control? RepositoryField
    {
        get => GetValue(RepositoryFieldProperty);
        set => SetValue(RepositoryFieldProperty, value);
    }

    public Control? NameField
    {
        get => GetValue(NameFieldProperty);
        set => SetValue(NameFieldProperty, value);
    }
}
