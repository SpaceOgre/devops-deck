using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Shared.Design.Gallery;

public partial class GalleryView : UserControl
{
    public GalleryView()
    {
        InitializeComponent();
        ActualThemeVariantChanged += (_, _) => ShowTheme();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ShowTheme();

        // Real keyboard focus on one sample, so the gallery shows the focus ring of a Fluent-templated control too.
        FocusedSample.Focus(NavigationMethod.Tab);
        FocusedSample.ClearSelection();
        FocusedSample.CaretIndex = FocusedSample.Text?.Length ?? 0;
    }

    /// <summary>
    /// Adds a section a feature slice draws (its rows, which the gallery cannot reference), above the composite. Called by
    /// the app's composition root (App.axaml.cs).
    /// </summary>
    public void AddSection(string title, string note, Control content) => SliceSections.Children.Add(Section(title, note, content));

    /// <summary>A gallery section: its header (title and note) above the content.</summary>
    internal static Control Section(string title, string note, Control content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var section = new StackPanel { Spacing = (double)Application.Current!.FindResource("Space.2")! };
        section.Children.Add(new SectionHeader { Title = title, Count = note });
        section.Children.Add(content);
        return section;
    }

    private void ShowTheme() => ThemeBadge.Text = ActualThemeVariant == ThemeVariant.Light ? "Light" : "Dark";
}
