using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// The find box of a text viewer (the job log's <see cref="LogView"/> and the diff viewer): a text box, the count
/// ("3 of 12", <see cref="CountText"/>), a match case box (<see cref="ShowsMatchCase"/>) and previous / next buttons.
/// In the box Enter and F3 ask for the next place (<see cref="NextRequested"/>), Shift+Enter and Shift+F3 the previous
/// one, and Esc gives the keyboard back (<see cref="Escaped"/>); typing is the box's, so no single-key action runs from
/// it. What is searched and how is its owner's (<c>TextSearch</c>).
/// </summary>
[TemplatePart(PartText, typeof(TextBox))]
[TemplatePart(PartPrevious, typeof(Button))]
[TemplatePart(PartNext, typeof(Button))]
public sealed class FindBox : TemplatedControl
{
    public const string PartText = "PART_Text";
    public const string PartPrevious = "PART_Previous";
    public const string PartNext = "PART_Next";

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<FindBox, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> CountTextProperty =
        AvaloniaProperty.Register<FindBox, string?>(nameof(CountText));

    public static readonly StyledProperty<bool> MatchCaseProperty =
        AvaloniaProperty.Register<FindBox, bool>(nameof(MatchCase), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> ShowsMatchCaseProperty =
        AvaloniaProperty.Register<FindBox, bool>(nameof(ShowsMatchCase), true);

    public static readonly StyledProperty<string?> PlaceholderProperty =
        AvaloniaProperty.Register<FindBox, string?>(nameof(Placeholder));

    private TextBox? _text;
    private Button? _previous;
    private Button? _next;

    /// <summary>Asks for the next place (Enter, F3, the next button).</summary>
    public event EventHandler? NextRequested;

    /// <summary>Asks for the previous place (Shift+Enter, Shift+F3, the previous button).</summary>
    public event EventHandler? PreviousRequested;

    /// <summary>Esc in the box: its owner gives the keyboard back (and may close it).</summary>
    public event EventHandler? Escaped;

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? CountText
    {
        get => GetValue(CountTextProperty);
        set => SetValue(CountTextProperty, value);
    }

    /// <summary>Whether case counts (off: <c>Retry</c> finds <c>retry</c>).</summary>
    public bool MatchCase
    {
        get => GetValue(MatchCaseProperty);
        set => SetValue(MatchCaseProperty, value);
    }

    /// <summary>Whether the box offers the match case box (the job log does not).</summary>
    public bool ShowsMatchCase
    {
        get => GetValue(ShowsMatchCaseProperty);
        set => SetValue(ShowsMatchCaseProperty, value);
    }

    public string? Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    /// <summary>The text box, once the template is applied (tests).</summary>
    public TextBox? Box => _text;

    /// <summary>Puts the keyboard in the box, its text selected.</summary>
    public void FocusText()
    {
        _text?.Focus(NavigationMethod.Tab);
        _text?.SelectAll();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _text?.KeyDown -= OnTextKeyDown;
        _previous?.Click -= OnPrevious;
        _next?.Click -= OnNext;

        _text = e.NameScope.Find<TextBox>(PartText);
        _previous = e.NameScope.Find<Button>(PartPrevious);
        _next = e.NameScope.Find<Button>(PartNext);

        _text?.KeyDown += OnTextKeyDown;
        _previous?.Click += OnPrevious;
        _next?.Click += OnNext;
    }

    private void OnTextKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Enter, KeyModifiers.None):
            case (Key.F3, KeyModifiers.None):
                NextRequested?.Invoke(this, EventArgs.Empty);
                break;
            case (Key.Enter, KeyModifiers.Shift):
            case (Key.F3, KeyModifiers.Shift):
                PreviousRequested?.Invoke(this, EventArgs.Empty);
                break;
            case (Key.Escape, KeyModifiers.None):
                Escaped?.Invoke(this, EventArgs.Empty);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // Esc on the match case box or a button (the text box's own handler takes it there first): the same as in the box.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (!e.Handled && (e.Key, e.KeyModifiers) == (Key.Escape, KeyModifiers.None))
        {
            Escaped?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void OnPrevious(object? sender, RoutedEventArgs e) => PreviousRequested?.Invoke(this, EventArgs.Empty);

    private void OnNext(object? sender, RoutedEventArgs e) => NextRequested?.Invoke(this, EventArgs.Empty);
}
