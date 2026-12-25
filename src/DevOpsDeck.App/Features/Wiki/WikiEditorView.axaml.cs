using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// A wiki page being written. Its keys: Ctrl+S saves, Ctrl+B and Ctrl+I format, Ctrl+Shift+P goes between the text and how it
/// will look where one shows, Tab and Shift+Tab move selected list lines in and out and leave the box everywhere else, Esc closes (the text is kept). The text and how it will look stand beside each other in a page of
/// <c>Size.WikiEditor.BothFrom</c>.
/// </summary>
public partial class WikiEditorView : UserControl
{
    private WikiEditor? _editor;

    public WikiEditorView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _editor?.PropertyChanged -= OnEditorChanged;
        _editor?.GoToHeading -= OnGoToHeading;
        _editor = DataContext as WikiEditor;
        _editor?.PropertyChanged += OnEditorChanged;
        _editor?.GoToHeading += OnGoToHeading;
        Place();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FocusText();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Place();
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WikiEditor.IsPreviewing))
        {
            Place();
            if (_editor is { IsPreviewing: false })
            {
                FocusText();
            }
        }
    }

    private void OnGoToHeading(object? sender, int index) => Look.ScrollToHeading(index);

    // It is drawn first: a control that is not shown yet takes no focus.
    private void FocusText() => Dispatcher.UIThread.Post(() => EntryBox.Focus(), DispatcherPriority.Input);

    private void Place()
    {
        var both = this.TryFindResource("Size.WikiEditor.BothFrom", out var from) && from is double least && Bounds.Width >= least;
        Sides.IsVisible = !both;
        LookHeading.IsVisible = both;
        WriteSide.IsVisible = both || _editor?.IsPreviewing != true;
        LookSide.IsVisible = both || _editor?.IsPreviewing == true;
        Grid.SetColumnSpan(WriteSide, both ? 1 : 2);
        Grid.SetColumn(LookSide, both ? 1 : 0);
        Grid.SetColumnSpan(LookSide, both ? 1 : 2);

        // The buttons go under the title, which is then never cut.
        Grid.SetRow(Buttons, both ? 0 : 1);
        Grid.SetColumn(Buttons, both ? 1 : 0);
        Grid.SetColumnSpan(Buttons, both ? 1 : 2);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_editor is not { } editor)
        {
            return;
        }

        editor.Owner.Notice = null;
        e.Handled = (e.Key, e.KeyModifiers) switch
        {
            (Key.S, KeyModifiers.Control) => editor.StartAction(WikiActions.Save.Name),
            (Key.Escape, KeyModifiers.None) => editor.StartAction(WikiActions.Close.Name),
            (Key.B, KeyModifiers.Control) => Format(MarkdownFormat.Bold),
            (Key.I, KeyModifiers.Control) => Format(MarkdownFormat.Italic),
            (Key.P, KeyModifiers.Control | KeyModifiers.Shift) => Turn(editor),
            (Key.Tab, KeyModifiers.None) => Indent(isOut: false),
            (Key.Tab, KeyModifiers.Shift) => Indent(isOut: true),
            _ => false,
        };
    }

    private bool Turn(WikiEditor editor)
    {
        editor.IsPreviewing = Sides.IsVisible && !editor.IsPreviewing;
        return true;
    }

    private void OnFormatClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MarkdownFormat format })
        {
            Format(format);
        }
    }

    // As if it was typed: Ctrl+Z takes it back.
    private bool Format(MarkdownFormat format)
    {
        if (!WriteSide.IsVisible)
        {
            return true;
        }

        var (start, end) = EntryBox.SelectionStart == EntryBox.SelectionEnd ? (EntryBox.CaretIndex, EntryBox.CaretIndex) : (EntryBox.SelectionStart, EntryBox.SelectionEnd);
        Make(MarkdownEdits.Apply(format, EntryBox.Text ?? string.Empty, start, end));
        return true;
    }

    private bool Indent(bool isOut)
    {
        if (!EntryBox.IsFocused || MarkdownEdits.Indent(EntryBox.Text ?? string.Empty, EntryBox.SelectionStart, EntryBox.SelectionEnd, isOut) is not { } edit)
        {
            return false;
        }

        Make(edit);
        return true;
    }

    private void Make(TextEdit edit)
    {
        EntryBox.Focus();
        EntryBox.SelectionStart = edit.Start;
        EntryBox.SelectionEnd = edit.Start + edit.Length;
        EntryBox.SelectedText = edit.With;
        EntryBox.CaretIndex = edit.SelectEnd;
        EntryBox.SelectionStart = edit.SelectStart;
        EntryBox.SelectionEnd = edit.SelectEnd;
    }
}
