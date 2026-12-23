using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// What stands inside a button of an action: an icon, its text (or a shorter one), its key and a menu's arrow, as much of it
/// as <see cref="Form"/> says. With less room than that the text is cut with an ellipsis and the rest stays.
/// </summary>
internal sealed class ActionFace : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        StackPanel.SpacingProperty.AddOwner<ActionFace>();

    private readonly TextBlock _text = NewText();
    private readonly KeyHint _keys = new() { IsVisible = false };
    private TextBlock? _quietKeys;
    private TextBlock? _short;
    private Control? _leading;
    private GlyphIcon? _arrow;
    private ActionForm _form;

    static ActionFace()
    {
        AffectsMeasure<ActionFace>(SpacingProperty);
    }

    public ActionFace()
    {
        Children.Add(_text);
        Children.Add(_keys);
        Bind(SpacingProperty, this.GetResourceObservable("Space.2"));
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public string? Text
    {
        get => _text.Text;
        set => _text.Text = value;
    }

    /// <summary>The text of <see cref="ActionForm.Compact"/>; null: the whole text.</summary>
    public string? ShortText
    {
        get => _short?.Text;
        set
        {
            if (_short is null && value is not null)
            {
                _short = NewText();
                Children.Add(_short);
            }

            _short?.Text = value;
        }
    }

    public string? Keys
    {
        get => _keys.Keys;
        set
        {
            _keys.Keys = value;
            ShowKeys();
        }
    }

    /// <summary>The key as small muted text instead of a chip: in a row of buttons.</summary>
    public bool HasQuietKeys
    {
        get => _quietKeys is not null;
        set
        {
            if (value && _quietKeys is null)
            {
                _quietKeys = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
                _quietKeys.Classes.Add("key");
                Children.Add(_quietKeys);
                ShowKeys();
            }
        }
    }

    public Control? Leading
    {
        get => _leading;
        set
        {
            if (_leading is not null)
            {
                _ = Children.Remove(_leading);
            }

            _leading = value;
            if (value is not null)
            {
                Children.Insert(0, value);
            }
        }
    }

    /// <summary>The button opens a menu.</summary>
    public bool HasArrow
    {
        get => _arrow is not null;
        set
        {
            if (value == HasArrow)
            {
                return;
            }

            if (_arrow is not null)
            {
                _ = Children.Remove(_arrow);
                _arrow = null;
                return;
            }

            _arrow = new GlyphIcon();
            _arrow.Bind(GlyphIcon.DataProperty, _arrow.GetResourceObservable("Icon.ChevronDown"));
            Children.Add(_arrow);
        }
    }

    public ActionForm Form
    {
        get => _form;
        set
        {
            if (_form != value)
            {
                _form = value;
                InvalidateMeasure();
            }
        }
    }

    /// <summary>Its whole text can be read: not shortened, left out or cut.</summary>
    public bool ShowsWholeText => Parts(Form).Contains(_text) && !_text.TextLayout.TextLines.Any(line => line.HasCollapsed);

    /// <summary>The width it needs in <paramref name="form"/>; valid once measured.</summary>
    public double WidthIn(ActionForm form)
    {
        var widths = Parts(form).Select(p => p.DesiredSize.Width).Where(w => w > 0).ToList();
        return widths.Sum() + (Math.Max(0, widths.Count - 1) * Spacing);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
        }

        var needed = WidthIn(Form);
        var width = Math.Min(needed, availableSize.Width);
        var parts = Parts(Form).ToList();
        if (width < needed && parts.OfType<TextBlock>().FirstOrDefault(t => t != _quietKeys) is { } text)
        {
            text.Measure(new Size(Math.Max(0, text.DesiredSize.Width - (needed - width)), double.PositiveInfinity));
        }

        return new Size(width, parts.Select(p => p.DesiredSize.Height).DefaultIfEmpty().Max());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var parts = Parts(Form).ToList();
        var x = 0.0;
        foreach (var part in parts.Where(p => p.DesiredSize.Width > 0))
        {
            var size = part.DesiredSize;
            part.Clip = null;
            part.Arrange(new Rect(x, 0, size.Width, finalSize.Height));
            x += size.Width + Spacing;
        }

        // What the form leaves out keeps its place in the tree (its width is asked for) and draws nothing.
        foreach (var child in Children.Except(parts))
        {
            child.Clip = new RectangleGeometry(default);
            child.Arrange(default);
        }

        return finalSize;
    }

    private IEnumerable<Control> Parts(ActionForm form)
    {
        if (_leading is not null)
        {
            yield return _leading;
        }

        if (form != ActionForm.Icon || _leading is null)
        {
            yield return form is ActionForm.Compact or ActionForm.Icon && !string.IsNullOrEmpty(_short?.Text) ? _short! : _text;
        }

        if (form == ActionForm.Full)
        {
            yield return _quietKeys ?? (Control)_keys;
        }

        if (_arrow is not null)
        {
            yield return _arrow;
        }
    }

    private void ShowKeys()
    {
        var hasKeys = !string.IsNullOrEmpty(_keys.Keys);
        _keys.IsVisible = hasKeys && _quietKeys is null;
        _quietKeys?.Text = _keys.Keys;
        _quietKeys?.IsVisible = hasKeys;
    }

    private static TextBlock NewText() => new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
}
