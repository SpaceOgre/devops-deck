using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.PhoneUi;

/// <summary>The Avalonia application: the design with a phone's sizes, and the trial's one view.</summary>
public sealed partial class DeckApp : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // A text's height is known when it is laid out, not some frames later: nothing under it moves.
        MarkdownView.BuildsEverything = true;

        Resources["FontSize.Small"] = 13d;
        Resources["FontSize.Base"] = 15d;
        Resources["FontSize.Large"] = 17d;
        Resources["FontSize.Heading"] = 22d;
        Resources["ControlContentThemeFontSize"] = 15d;
        // The app's default font (AppDelegate) and what it falls back to by character: no list of fonts by name, as the
        // desktop has. Menlo comes with iOS.
        Resources["Font.Ui"] = FontFamily.Default;
        Resources["Font.Emoji"] = FontFamily.Default;
        Resources["Font.Mono"] = new FontFamily("Menlo");
        Styles.Add(new MarkdownStyles());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime lifetime)
        {
            lifetime.MainView = new TrialView(Trial.Start);
        }

        base.OnFrameworkInitializationCompleted();
    }
}

/// <summary>The Markdown styles with the sizes of now.</summary>
public sealed partial class MarkdownStyles : Styles
{
    public MarkdownStyles() => AvaloniaXamlLoader.Load(this);
}
