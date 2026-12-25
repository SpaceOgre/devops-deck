using Avalonia;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>Changed lines in a dialog.</summary>
public partial class ChangedLinesView : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<ChangedLine>?> LinesProperty =
        AvaloniaProperty.Register<ChangedLinesView, IReadOnlyList<ChangedLine>?>(nameof(Lines));

    public ChangedLinesView() => InitializeComponent();

    public IReadOnlyList<ChangedLine>? Lines
    {
        get => GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == LinesProperty)
        {
            Rows.ItemsSource = Lines;
        }
    }
}
