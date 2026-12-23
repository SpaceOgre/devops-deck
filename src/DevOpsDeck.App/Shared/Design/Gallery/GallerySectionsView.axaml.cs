using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>The gallery page with only the sections feature slices add (<c>--gallery rows</c>).</summary>
public partial class GallerySectionsView : UserControl
{
    public GallerySectionsView() => InitializeComponent();

    /// <summary>Adds a section a feature slice draws; see <see cref="GalleryView.AddSection"/>.</summary>
    public void AddSection(string title, string note, Control content) => Sections.Children.Add(GalleryView.Section(title, note, content));
}
