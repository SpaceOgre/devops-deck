using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Threading;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>A question that fills the screen, with a bar, what it says, names to type, and its buttons at the bottom.</summary>
internal abstract class QuestionView : ScreenView
{
    private readonly StackPanel _scrolled = new();

    // The bar and the buttons are among what scrolls: with the keyboard up and large text they leave the field no room.
    private bool _isLow;

    protected QuestionView()
    {
        Children.Add(Header);
        _scrolled.Children.Add(Body);
        Children.Add(new ScrollViewer { Content = _scrolled, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }.At(row: 1));
        Children.Add(Footer.At(row: 2));

        // The keyboard comes up after the field has the cursor, and takes the room it was in.
        SizeChanged += (_, _) => Dispatcher.UIThread.Post(Fit, DispatcherPriority.Background);
    }

    internal override bool ShowsPlaces => false;

    protected Border Header { get; } = new();

    protected Border Footer { get; } = new();

    protected StackPanel Body { get; } = new() { MaxWidth = Sizes.Reading };

    protected void Fit()
    {
        var isLow = Bounds.Height > 0 && Bounds.Height - Header.DesiredSize.Height - Footer.DesiredSize.Height < Sizes.FieldRoom;
        if (isLow != _isLow)
        {
            _isLow = isLow;
            var (from, to) = isLow ? (Children, _scrolled.Children) : (_scrolled.Children, Children);
            from.RemoveAll([Header, Footer]);
            to.Insert(0, Header);
            to.Add(Footer);
        }

        // After that has its place: the words over the field too, when there is room for them.
        Dispatcher.UIThread.Post(() =>
        {
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox box)
            {
                (box.Parent as Control)?.BringIntoView();
                box.BringIntoView();
            }
        }, DispatcherPriority.Background);
    }

    protected static TextBlock Said(string before, string bold, string after)
    {
        var words = Ui.Text(string.Empty);
        words.Inlines!.AddRange([new Run(before), new Run(bold) { FontWeight = FontWeight.SemiBold }, new Run(after)]);
        return words;
    }

    /// <summary>A name to type.</summary>
    /// <param name="name">The name.</param>
    /// <param name="typed">Another letter was typed.</param>
    protected static Border Box(DeployName name, Action typed)
    {
        // The keyboard is asked to suggest and to learn nothing.
        var box = Ui.Quiet(Ui.Field($"The name of the environment, {name.Name}, to go on"));
        box.PlaceholderText = "Name of the environment";
        TextInputOptions.SetReturnKeyType(box, TextInputReturnKeyType.Done);
        box.Text = name.Typed;
        var wrong = Ui.Small(string.Empty, "Status.Failed.Foreground");
        AutomationProperties.SetLiveSetting(wrong, AutomationLiveSetting.Polite);
        Tell();
        box.TextChanged += (_, _) =>
        {
            if (name.Typed != (box.Text ?? string.Empty))
            {
                name.Typed = box.Text ?? string.Empty;
                Tell();
                typed();
            }
        };
        box.LostFocus += (_, _) => Left();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Left();
            }
        };
        return Ui.Padded(Ui.Column(Sizes.SmallGap, Said("Type ", name.Name, " to go on"), box, wrong), Sizes.Gap);

        void Left()
        {
            name.Leave();
            Tell();
            if (wrong.IsVisible)
            {
                // Once it has its place, which may be under the buttons.
                Dispatcher.UIThread.Post(() => wrong.BringIntoView(), DispatcherPriority.Background);
            }
        }

        void Tell() => (wrong.Text, wrong.IsVisible) = (name.Problem ?? string.Empty, name.Problem is not null);
    }
}
