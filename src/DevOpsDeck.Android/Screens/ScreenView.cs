using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>One screen: a header that stays, a body and a footer.</summary>
internal abstract class ScreenView : Grid
{
    // What a part was drawn from, by its name: the same again keeps the control, with its pictures and its state.
    private readonly Dictionary<string, (object?[] From, Control Drawn)> _parts = [];

    protected ScreenView() => RowDefinitions = new RowDefinitions("Auto,*,Auto");

    /// <summary>The places at the bottom are shown under it.</summary>
    internal virtual bool ShowsPlaces => true;

    /// <summary>Whether <paramref name="screen"/> is this one, maybe with another tab.</summary>
    internal abstract bool IsOf(Screen screen);

    /// <summary>Shows what <paramref name="screen"/> says: its tab, its choice.</summary>
    internal virtual void Show(Screen screen)
    {
    }

    /// <summary>It is on top now, or the app came back to it: reads what is not there or old.</summary>
    internal virtual void Opened()
    {
    }

    /// <summary>Android's back gesture under way: it follows the finger a little (0 to 1).</summary>
    internal virtual void Follow(double progress) => RenderTransform = progress <= 0 ? null : new TranslateTransform(progress * 80, 0);

    /// <summary>It left the stack.</summary>
    internal virtual void Closed()
    {
    }

    /// <summary>The control for a part of the screen, drawn again only when what it is drawn from is another.</summary>
    protected Control Part(string name, object?[] from, Func<Control> draw)
    {
        if (_parts.TryGetValue(name, out var known) && known.From.SequenceEqual(from))
        {
            return known.Drawn;
        }

        var drawn = draw();
        _parts[name] = (from, drawn);
        return drawn;
    }

    /// <summary>
    /// A list's rows as parts of this screen, of which only those near the screen are drawn: a list that may be long.
    /// </summary>
    /// <param name="scroll">What the list is in.</param>
    /// <param name="height">About how high a row is.</param>
    protected RowsPanel<LazyPart> LazyRows(ScrollViewer scroll, double height) =>
        new(scroll, row => Part(row.Name, row.From, row.Draw), (_, _) => height, row => row.Name, (row, time) => row.Again(time));

    /// <summary>Puts <paramref name="parts"/> in <paramref name="panel"/>, touching only what is another.</summary>
    internal static void Fill(Panel panel, params IReadOnlyList<Control> parts)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            if (i < panel.Children.Count && ReferenceEquals(panel.Children[i], parts[i]))
            {
                continue;
            }

            (parts[i].Parent as Panel)?.Children.Remove(parts[i]);
            if (i < panel.Children.Count)
            {
                panel.Children[i] = parts[i];
            }
            else
            {
                panel.Children.Add(parts[i]);
            }
        }

        while (panel.Children.Count > parts.Count)
        {
            panel.Children.RemoveAt(panel.Children.Count - 1);
        }
    }

    /// <summary>A column that scrolls and reads again when it is pulled down, with lines no longer than a page's.</summary>
    /// <param name="refresh">What pulling it down reads.</param>
    /// <param name="word">What its <see cref="ScrollHandle"/> says while held.</param>
    protected static (Control Whole, StackPanel Content) Scrolled(Func<Task> refresh, Func<ScrollViewer, string?>? word = null)
    {
        // With a background a finger hits it where nothing is drawn: a screen with nothing on it is pulled down too.
        var content = new StackPanel { MaxWidth = Sizes.Reading, Background = Brushes.Transparent };
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        // A finger touches what it sees. A long text that takes the focus under it would scroll itself into view, and the
        // link that was touched would be somewhere else when the finger is lifted.
        var isTouched = false;
        content.AddHandler(PointerPressedEvent, (_, _) => isTouched = true, RoutingStrategies.Tunnel);
        content.AddHandler(PointerReleasedEvent, (_, _) => Dispatcher.UIThread.Post(() => isTouched = false), RoutingStrategies.Tunnel);
        content.AddHandler(PointerCaptureLostEvent, (_, _) => isTouched = false, RoutingStrategies.Direct | RoutingStrategies.Bubble);
        content.AddHandler(RequestBringIntoViewEvent, (_, e) => e.Handled |= isTouched);
        // The handle is beside what is pulled down, not in it: a drag of the handle is never a pull.
        var pulled = Pulled(content: scroll, refresh);
        var handle = ScrollHandle.Over(pulled, scroll);
        handle.Word = word;
        return (handle, content);
    }

    /// <summary>What stands under the screen, above each other, or null for nothing. A part may be in the panel before.</summary>
    protected static Control? Stacked(IReadOnlyList<Control> parts)
    {
        foreach (var part in parts)
        {
            (part.Parent as Panel)?.Children.Remove(part);
        }

        return parts.Count == 0 ? null : Ui.Column(0, [.. parts]);
    }

    protected static Control Pulled(Control content, Func<Task> refresh)
    {
        var container = new RefreshContainer { Content = content };
        container.RefreshRequested += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            // The sign stays long enough to be seen, also when the answer is quick.
            await Task.WhenAll(refresh(), Task.Delay(400));
            deferral.Complete();
        };
        return container;
    }

    /// <summary>
    /// What went wrong, as a banner; the token's failure is red, the rest amber. Where another token helps, it opens the
    /// step for one.
    /// </summary>
    protected static Control TroubleBanner(Trouble trouble, string? more = null)
    {
        var text = more is null ? trouble.Text : $"{trouble.Text} {more}";
        var action = trouble.Kind is TroubleKind.TokenRefused or TroubleKind.MissingScope ? Ui.Secondary("Paste a new token", Host.App.PasteNewToken) : null;
        if (trouble.Kind != TroubleKind.TokenRefused)
        {
            return Ui.Banner(text, "Waiting", action, icon: trouble.Kind == TroubleKind.NoNetwork ? "Icon.Phone.NoNetwork" : null);
        }

        var end = text.IndexOf(". ", StringComparison.Ordinal) + 1;
        return Ui.Banner(text[(end + 1)..], "Failed", action, text[..end], "Icon.Phone.Key");
    }

    /// <summary>Said beside what is there when an answer takes long.</summary>
    protected Control Slow() => Part("slow", [], () =>
    {
        var line = Line("Azure DevOps is slow to answer, still reading");
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        return line;
    });

    /// <summary>What stands between a place's header and its content: what went wrong, and that an answer takes long.</summary>
    protected IReadOnlyList<Control> Says(bool isSlow, Control? trouble) => [.. new[] { trouble, isSlow ? Slow() : null }.OfType<Control>()];

    /// <summary>A quiet line where content is not there: it is being read, or there is none.</summary>
    protected static Control Line(string text)
    {
        var line = Ui.Padded(Ui.Text(text, colour: "Text.Muted"), Sizes.IconGap, Sizes.IconGap);
        line.VerticalAlignment = VerticalAlignment.Top;
        return line;
    }
}
