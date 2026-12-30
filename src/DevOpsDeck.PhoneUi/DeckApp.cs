using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi;

/// <summary>The Avalonia application: the design, and a new <see cref="Shell"/> for every activity Android makes.</summary>
public sealed partial class DeckApp : Application
{
    private MarkdownStyles? _markdown;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // A text's height is known when it is laid out, not some frames later: nothing under it moves.
        MarkdownView.BuildsEverything = true;
        SetFontScale(Host.Device.Window.FontScale);
    }

    /// <summary>Follows Android's font size. The activity is made anew when it changes, so everything is drawn with it.</summary>
    internal void SetFontScale(double factor)
    {
        if (!PhoneType.Apply(this, factor))
        {
            return;
        }

        if (_markdown is not null)
        {
            Styles.Remove(_markdown);
        }

        Styles.Add(_markdown = new MarkdownStyles());
    }

    /// <summary>
    /// Draws everything anew, for an app that has one view for as long as it runs: a changed text size is drawn with it.
    /// </summary>
    internal void Redraw()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            single.MainView = InsetShell();
        }
    }

    // In a border: Avalonia keeps what is drawn clear of the status bar and the home bar by the padding of the view it is
    // given, and the shell, a grid, has none.
    private static Border InsetShell() => new Border { Child = new Shell(Host.App) }.Token(Border.BackgroundProperty, "Surface.Panel");

    public override void OnFrameworkInitializationCompleted()
    {
        // Android asks for a view for each activity; iOS has one.
        if (ApplicationLifetime is IActivityApplicationLifetime activities)
        {
            activities.MainViewFactory = static () => new Shell(Host.App);
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            single.MainView = InsetShell();
        }

        base.OnFrameworkInitializationCompleted();
    }
}

/// <summary>The Markdown styles with the sizes of now.</summary>
public sealed partial class MarkdownStyles : Styles
{
    public MarkdownStyles() => AvaloniaXamlLoader.Load(this);
}
