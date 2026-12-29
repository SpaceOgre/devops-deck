using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>One side of the Plan view (<see cref="PlanSide"/>): its list, its chooser and where a dragged story lands.</summary>
public partial class PlanSideView : UserControl
{
    private PlanSide? _side;
    private PlanDrop? _drop;

    public PlanSideView()
    {
        InitializeComponent();
        List.LayoutUpdated += (_, _) => PlaceLine();
    }

    public ListBox Stories => List;

    public PlanSide? Side => DataContext as PlanSide;

    /// <summary>Where the drop line stands, or null for none.</summary>
    public PlanDrop? Drop
    {
        get => _drop;
        set
        {
            _drop = value;
            PlaceLine();
        }
    }

    /// <summary>Marks the side as where dragged stories would go.</summary>
    public void SetDropTarget(bool value)
    {
        Frame.Classes.Set("drop", value);
        DropFrame.IsVisible = value;
    }

    /// <summary>The choice of the open chooser under the pointer, or null.</summary>
    public PlanChoice? ChoiceUnder(PointerEventArgs at)
    {
        ArgumentNullException.ThrowIfNull(at);
        // A long list is cut off by the side: a name scrolled or cut out of sight takes nothing.
        if (!Chooser.IsVisible || !new Rect(ChooserScroll.Bounds.Size).Contains(at.GetPosition(ChooserScroll)))
        {
            return null;
        }

        return Chooser.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.DataContext is PlanChoice && new Rect(b.Bounds.Size).Contains(at.GetPosition(b)))
            ?.DataContext as PlanChoice;
    }

    public bool IsOverChooserButton(PointerEventArgs at) => new Rect(ChooserButton.Bounds.Size).Contains(at.GetPosition(ChooserButton));

    public bool IsOver(PointerEventArgs at) => IsEffectivelyVisible && new Rect(Bounds.Size).Contains(at.GetPosition(this));

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _side?.PropertyChanged -= OnSideChanged;
        _side = Side;
        _side?.PropertyChanged += OnSideChanged;
        Frame.Classes.Set("active", _side?.IsActive == true);
    }

    private void OnSideChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlanSide.IsActive))
        {
            Frame.Classes.Set("active", _side?.IsActive == true);
        }
    }

    private void PlaceLine()
    {
        var row = _drop is null ? null : _side?.Rows.FirstOrDefault(r => r.Id == _drop.RowId);
        RowDrag.PlaceLine(DropLine, List, row, _drop?.Below == true);
    }
}
