using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>A scrolling list of rows, with optional headers or other content in the same viewport.</summary>
public sealed class VirtualizedListBox : ListBox
{
    public static readonly StyledProperty<Type?> SelectableItemTypeProperty =
        AvaloniaProperty.Register<VirtualizedListBox, Type?>(nameof(SelectableItemType));

    static VirtualizedListBox()
    {
        ItemsPanelProperty.OverrideDefaultValue<VirtualizedListBox>(new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()));
        ScrollViewer.HorizontalScrollBarVisibilityProperty.OverrideDefaultValue<VirtualizedListBox>(ScrollBarVisibility.Disabled);
    }

    /// <summary>The type of selectable rows. Other items use a plain presenter. Null makes every item selectable.</summary>
    public Type? SelectableItemType
    {
        get => GetValue(SelectableItemTypeProperty);
        set => SetValue(SelectableItemTypeProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ListBox);

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        if (IsNonSelectable(item))
        {
            recycleKey = typeof(ContentPresenter);
            return true;
        }

        return base.NeedsContainerOverride(item, index, out recycleKey);
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) =>
        IsNonSelectable(item) ? new ContentPresenter() : base.CreateContainerForItemOverride(item, index, recycleKey);

    private bool IsNonSelectable(object? item) => SelectableItemType is { } type && !type.IsInstanceOfType(item);
}
