using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>The pieces of a detail pane, in the full gallery and alone as <c>--gallery details</c>.</summary>
public partial class DetailPiecesView : UserControl
{
    public DetailPiecesView()
    {
        InitializeComponent();
        var samples = new DetailPaneSamplesViewModel();
        DataContext = samples;
        foreach (var entries in new[] { samples.Votes, samples.GivenVotes, samples.AutoCompleteOn, samples.States, samples.OpenMore })
        {
            var menu = new MenuFlyoutPresenter { HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var item in ActionMenu.Items(entries))
            {
                menu.Items.Add(item);
            }

            Menus.Children.Add(menu);
        }
    }
}
