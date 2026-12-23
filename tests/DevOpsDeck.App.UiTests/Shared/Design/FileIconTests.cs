using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>The theme's side of the file kind mapping: <c>FileIcon</c> draws each kind's shape and colour.</summary>
public class FileIconTests
{
    [Test]
    [Arguments("Dark")]
    [Arguments("Light")]
    public async Task Each_kind_draws_its_own_shape_and_colour_and_muted_greys_it(string theme)
    {
        var variant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var wrong = await HeadlessApp.RunAsync(() =>
        {
            var icon = new FileIcon();
            var window = new Window { Width = 200, Height = 100, RequestedThemeVariant = variant, Content = new StackPanel { Children = { icon } } };
            window.Show();
            try
            {
                var found = new List<string>();
                var muted = Colour("Text.Muted", variant);
                // Every kind on the one control, as a virtualised tree row reuses it.
                foreach (var type in FileType.All)
                {
                    icon.Kind = type.Kind;
                    window.UpdateLayout();
                    if (!ReferenceEquals(icon.Data, Resource(type.Icon, variant)))
                    {
                        found.Add($"{type.Kind}: not {type.Icon}");
                    }

                    if ((icon.Foreground as ISolidColorBrush)?.Color != Colour(type.Token, variant))
                    {
                        found.Add($"{type.Kind}: not {type.Token}");
                    }

                    icon.Classes.Add("muted");
                    if ((icon.Foreground as ISolidColorBrush)?.Color != muted)
                    {
                        found.Add($"{type.Kind}: not greyed");
                    }

                    icon.Classes.Remove("muted");
                    if (icon.Bounds.Size != new Size(16, 16))
                    {
                        found.Add($"{type.Kind}: {icon.Bounds.Size}, not an icon's size");
                    }
                }

                return Task.FromResult(found);
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(wrong).IsEmpty();
    }

    private static object? Resource(string key, ThemeVariant theme) =>
        Application.Current!.TryGetResource(key, theme, out var value) ? value : null;

    private static Color Colour(string key, ThemeVariant theme) => ((ISolidColorBrush)Resource(key, theme)!).Color;
}
