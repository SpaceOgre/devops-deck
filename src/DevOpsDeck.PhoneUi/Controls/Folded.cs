using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>A long text shown from its start to a height, with a button that opens the rest.</summary>
internal sealed class Folded : StackPanel
{
    private readonly Cut _clip;
    private readonly Button _open;

    internal Folded(Control content)
    {
        _clip = new Cut { Child = content, ClipToBounds = true };
        _open = Ui.Flat(Ui.Text("Show all", colour: "Text.Accent"), Open);
        _open.Padding = new Thickness(0, Sizes.Gap);
        _open.IsVisible = false;
        _clip.IsCutChanged += cut => _open.IsVisible = cut;
        Children.Add(_clip);
        Children.Add(_open);
    }

    /// <summary>Shows all of it, from now on.</summary>
    internal void Open()
    {
        _clip.IsOpen = true;
        _open.IsVisible = false;
    }

    private sealed class Cut : Decorator
    {
        // Folding less than this away would cost more room than it saves.
        private const double Slack = 80;

        private bool _isCut;

        internal event Action<bool>? IsCutChanged;

        internal bool IsOpen
        {
            get;
            set
            {
                field = value;
                InvalidateMeasure();
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            Child!.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            var wanted = Child.DesiredSize;
            var cut = !IsOpen && wanted.Height > Sizes.Folded + Slack;
            if (cut != _isCut)
            {
                _isCut = cut;
                // The button is measured with this: not while measuring.
                Dispatcher.UIThread.Post(() => IsCutChanged?.Invoke(cut));
            }

            return cut ? new Size(wanted.Width, Sizes.Folded) : wanted;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Child!.Arrange(new Rect(0, 0, finalSize.Width, Math.Max(finalSize.Height, Child.DesiredSize.Height)));
            return finalSize;
        }
    }
}
