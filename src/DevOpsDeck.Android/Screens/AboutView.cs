using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>What the app is: its version, its pages on GitHub, its licences and what leaves the phone.</summary>
internal sealed class AboutView : ScreenView
{
    internal AboutView(Shell shell, Phone.PhoneApp app)
    {
        var environment = app.Environment;
        var title = Ui.Text("About", TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(title, 1);
        var header = Ui.Column(0, Ui.BackButton(app.Back), Ui.Padded(title));
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);

        var name = Centred(Ui.Text(AboutWords.Name, TextSize.Heading, bold: true));
        AutomationProperties.SetHeadingLevel(name, 2);
        var build = environment.Build;
        var version = Centred(Ui.Text(build.CommitText is { } commit ? $"{build.Title} · {commit}" : build.Title));
        var head = Ui.Column(Sizes.SmallGap, Ui.Logo(Sizes.AboutLogo), name, version, Centred(Ui.Small(AboutWords.Unofficial, "Text.Secondary")));

        var chevron = () => (Control)Ui.Icon("Icon.ChevronRight", Sizes.SmallIcon, "Text.Muted");
        var copy = $"version, commit, Android, phone model";
        var rows = Ui.Column(
            0,
            new Border { Child = head, Padding = new Avalonia.Thickness(Sizes.Edge, Sizes.Gap, Sizes.Edge, Sizes.Edge), BorderThickness = new Avalonia.Thickness(0, 0, 0, 1) }
                .Token(Border.BorderBrushProperty, "Border.Subtle"),
            Row(AboutWords.WhatIsNew, AboutWords.OnGitHub, chevron(), () => shell.OpenInBrowser(ProjectAddresses.WhatIsNew(build.Version, isRelease: false))),
            Row(AboutWords.SourceCode, AboutWords.SourceCodeUnder, chevron(), () => shell.OpenInBrowser(ProjectAddresses.Repository)),
            Row(AboutWords.Report, AboutWords.ReportUnder, chevron(), () => shell.OpenInBrowser(ProjectAddresses.NewIssue)),
            Row(AboutWords.Licences, AboutWords.LicencesUnder, chevron(), () => shell.Navigation.Push(new LicencesScreen())),
            Row(AboutWords.Copy, copy, null, () => MainActivity.Current?.Copy($"{AboutWords.Name} version details", environment.VersionDetails)),
            Ui.Section(AboutWords.LeavesPhone),
            Ui.Padded(Ui.Column(Sizes.SmallGap, Ui.Text(AboutWords.PhoneSends), Ui.Small(AboutWords.PhoneAlso)), Sizes.IconGap, Sizes.Edge));
        rows.MaxWidth = Sizes.Reading;
        Children.Add(new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }.At(row: 1));
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is AboutScreen;

    private static Control Row(string title, string under, Control? right, Action tap)
    {
        under = char.ToLowerInvariant(under[0]) + under[1..];
        return Ui.Setting(title, under, right, $"{title}, {under}", tap);
    }

    private static TextBlock Centred(TextBlock text)
    {
        text.TextAlignment = TextAlignment.Center;
        text.HorizontalAlignment = HorizontalAlignment.Center;
        return text;
    }
}
