using System.ComponentModel;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.MyWork;

public partial class MyWorkView : UserControl
{
    public MyWorkView()
    {
        InitializeComponent();
        ListPaneSplitter.Attach(Panes, Splitter, () => Page?.ListPane);

        // One selection across the page: j/k and the arrows move across approvals, pull requests, pipeline runs and
        // work items in the list, or the link cursor in the detail pane; the other keys start the action of whichever is
        // selected (each slice maps its own), in either pane.
        ListKeyboard.Attach(this, () => Page, () => Page is { } page ? MyWorkKeyboard.MapFor(page) : new PaneKeyMap(null, null, []), ListFrame, DetailFrame);
    }

    private MyWorkViewModel? _ordered;

    private MyWorkViewModel? Page => DataContext as MyWorkViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _ordered?.PropertyChanged -= OnPageChanged;
        _ordered = Page;
        _ordered?.PropertyChanged += OnPageChanged;
        OrderBlocks();
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MyWorkViewModel.Blocks))
        {
            OrderBlocks();
        }
    }

    // The blocks in the user's order (Settings › Pages), under the connection; one that is off stays where it is, hidden.
    private void OrderBlocks()
    {
        if (Page is not { } page)
        {
            return;
        }

        var at = 1;
        foreach (var key in page.Blocks)
        {
            Control? block = key switch
            {
                HomeBlocks.Approvals => ApprovalsBlock,
                HomeBlocks.PullRequests => PullRequestsBlock,
                HomeBlocks.Runs => RunsBlock,
                HomeBlocks.WorkItems => WorkItemsBlock,
                _ => null,
            };
            if (block is not null)
            {
                var from = Blocks.Children.IndexOf(block);
                if (from != at)
                {
                    Blocks.Children.Move(from, at);
                }

                at++;
            }
        }
    }
}
