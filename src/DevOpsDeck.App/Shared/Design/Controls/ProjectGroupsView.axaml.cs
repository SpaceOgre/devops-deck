using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>A page's rows over several projects (<see cref="ProjectGroups"/>). A "Show more" row that j/k stopped on takes the keyboard.</summary>
public partial class ProjectGroupsView : UserControl
{
    private ProjectGroups? _groups;

    public ProjectGroupsView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _groups?.StoppedOnMore -= OnStoppedOnMore;
        _groups = DataContext as ProjectGroups;
        _groups?.StoppedOnMore += OnStoppedOnMore;
    }

    private void OnStoppedOnMore(object? sender, MoreStopEventArgs e)
    {
        if (this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => ReferenceEquals(b.Tag, e.Row)) is { } button)
        {
            button.Focus(NavigationMethod.Directional);
            button.BringIntoView();
        }
    }
}
