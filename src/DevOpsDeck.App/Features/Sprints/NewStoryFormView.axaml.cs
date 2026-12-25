using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// The content of the New user story dialog (<see cref="NewStoryForm"/>). Ctrl+Shift+P switches the description between
/// Write and Preview, as in the message dialogs; the preview shows no images and opens no links.
/// </summary>
public partial class NewStoryFormView : UserControl
{
    private NewStoryForm? _form;

    public NewStoryFormView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _form?.PropertyChanged -= OnFormChanged;
        _form = DataContext as NewStoryForm;
        _form?.PropertyChanged += OnFormChanged;
        ShowPreview();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_form is { IsChoosing: true } form && e.Key == Key.P && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            form.IsPreviewing = !form.IsPreviewing;
            e.Handled = true;
        }
    }

    private void OnFormChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NewStoryForm.IsPreviewing))
        {
            ShowPreview();
        }
    }

    // Built only while it shows, so typing renders nothing.
    private void ShowPreview()
    {
        Preview.Children.Clear();
        if (_form is { IsPreviewing: true } form)
        {
            Preview.Children.Add(new MarkdownView { Markdown = form.DescriptionMentions.Sent, Mentions = form.DescriptionMentions.Preview });
        }
    }
}
