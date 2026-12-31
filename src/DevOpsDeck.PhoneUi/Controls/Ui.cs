using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>What the screens are made of. Every colour and text size is one of the design's tokens and follows the theme.</summary>
internal static class Ui
{
    internal static readonly CultureInfo English = CultureInfo.InvariantCulture;

    /// <summary>Sets a property from a token and follows it.</summary>
    internal static T Token<T>(this T target, AvaloniaProperty property, string key)
        where T : StyledElement
    {
        target.Bind(property, Application.Current!.GetResourceObservable(key));
        return target;
    }

    internal static T At<T>(this T control, int column = 0, int row = 0)
        where T : Control
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        return control;
    }

    internal static T Named<T>(this T control, string name)
        where T : Control
    {
        AutomationProperties.SetName(control, name);
        return control;
    }

    internal static TextBlock Text(string text, string size = TextSize.Base, string colour = "Text.Primary", bool bold = false, bool wrap = true) =>
        AsText(new TextBlock { Text = text }, size, colour, bold, wrap);

    internal static T AsText<T>(T block, string size, string colour, bool bold = false, bool wrap = true)
        where T : TextBlock
    {
        block.FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal;
        block.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        block.TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis;
        block.VerticalAlignment = VerticalAlignment.Center;
        return block.Token(TextBlock.FontSizeProperty, size).Token(TextBlock.ForegroundProperty, colour);
    }

    /// <summary>The title of a page that shows one thing: a heading to a screen reader, of which a part can be selected.</summary>
    internal static TextBlock Title(string text, string size = TextSize.Heading)
    {
        var title = TextSelection.In(Text(text, size, bold: true));
        AutomationProperties.SetHeadingLevel(title, 1);
        return title;
    }

    internal static TextBlock Small(string text, string colour = "Text.Muted", bool bold = false) => Text(text, TextSize.Small, colour, bold);

    /// <summary>A design icon: 1.5 px round strokes on a 16 x 16 grid, scaled.</summary>
    internal static Viewbox Icon(string key, double size = Sizes.Icon, string colour = "Text.Secondary", IBrush? brush = null, bool isFilled = false)
    {
        var path = new Avalonia.Controls.Shapes.Path
        {
            Width = 16,
            Height = 16,
            StrokeThickness = 1.5,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        };
        path.Token(Avalonia.Controls.Shapes.Path.DataProperty, key);
        if (isFilled)
        {
            path.Token(Avalonia.Controls.Shapes.Shape.FillProperty, colour);
        }

        if (brush is null)
        {
            path.Token(Avalonia.Controls.Shapes.Shape.StrokeProperty, colour);
        }
        else
        {
            path.Stroke = brush;
        }

        return new Viewbox { Width = size, Height = size, Child = path, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>The app's icon as Android's start picture has it. Its colours are the icon's own, in both themes.</summary>
    internal static Control Logo(double size = Sizes.Logo)
    {
        var picture = new Panel { Width = 16, Height = 16 };
        foreach (var part in new[] { "Back", "Front" })
        {
            picture.Children.Add(new Avalonia.Controls.Shapes.Path()
                .Token(Avalonia.Controls.Shapes.Path.DataProperty, $"Phone.Logo.{part}").Token(Avalonia.Controls.Shapes.Shape.FillProperty, $"Phone.Logo.{part}.Colour"));
        }

        return new Viewbox { Width = size, Height = size, Child = picture, HorizontalAlignment = HorizontalAlignment.Center };
    }

    internal static Viewbox StatusIcon(StatusKind status, double size = Sizes.Icon) =>
        Icon($"Icon.{status}", size, $"Status.{status}.Foreground");

    internal static StackPanel Row(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        panel.Children.AddRange(children);
        return panel;
    }

    /// <summary>Parts beside each other that go to the next line when they do not fit.</summary>
    internal static WrapPanel Wrapped(params Control[] children)
    {
        var panel = new WrapPanel { ItemSpacing = Sizes.Gap, LineSpacing = Sizes.SmallGap };
        panel.Children.AddRange(children);
        return panel;
    }

    internal static StackPanel Column(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        panel.Children.AddRange(children);
        return panel;
    }

    internal static Border Padded(Control content, double top = 0, double bottom = Sizes.Gap) =>
        new() { Child = content, Padding = new Thickness(Sizes.Edge, top, Sizes.Edge, bottom) };

    internal static Border Badge(string text, string tone, bool wrap = true) => new Border
    {
        CornerRadius = new CornerRadius(Sizes.SmallRadius),
        Padding = new Thickness(Sizes.Gap, 2),
        Child = Text(text, TextSize.Small, $"Status.{tone}.Foreground", wrap: wrap),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Left,
    }.Token(Border.BackgroundProperty, $"Status.{tone}.Background");

    internal static Border Badge(string text, StatusKind status, bool wrap = true) => Badge(text, status.ToString(), wrap);

    /// <summary>A person with their name; the name is cut before it makes the row wider.</summary>
    internal static Control Person(Phone.Connection.PersonPictures? pictures, App.Shared.People.PersonKey person, string? after = null) =>
        Person(pictures, person, Small(after is null ? person.Name : $"{person.Name}, {after}", "Text.Secondary"));

    /// <summary>A person's picture with <paramref name="words"/> about them.</summary>
    internal static Control Person(Phone.Connection.PersonPictures? pictures, App.Shared.People.PersonKey person, TextBlock words) =>
        new DockPanel
        {
            HorizontalSpacing = 6,
            Children =
            {
                new Avatar(person, pictures),
                words,
            },
        };

    /// <summary>A name with its value. The name goes over the value when both do not fit beside each other.</summary>
    internal static Control Pair(string name, Control value, double width = Sizes.FactName)
    {
        var words = Text(name, colour: "Text.Secondary");
        words.MinWidth = width;
        return new WrapPanel { ItemSpacing = Sizes.IconGap, LineSpacing = 2, Children = { words, value } };
    }

    /// <summary>A button without a frame, as large as a finger needs.</summary>
    internal static Button Flat(Control content, Action run, string? name = null)
    {
        var button = new Button
        {
            Content = content,
            Background = Brushes.Transparent,
            BorderThickness = default,
            Padding = new Thickness(Sizes.IconGap, Sizes.Gap),
            MinHeight = Sizes.Touch,
            MinWidth = Sizes.Touch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        if (name is not null)
        {
            button.Named(name);
        }

        button.Click += (_, _) => run();
        return button;
    }

    /// <summary>The one thing a screen is for, at its bottom.</summary>
    internal static Button Primary(string text, Action run, bool isEnabled = true, string? icon = null, bool isDanger = false)
    {
        // The colour is on the content: the theme's own pressed colour would be behind white words.
        var on = !isEnabled ? "Text.Muted" : isDanger ? "Text.OnDanger" : "Text.OnAccent";
        var words = Text(text, colour: on, bold: true);
        Control content = words;
        if (icon is not null)
        {
            // Beside each other, and the words on more lines in the largest text.
            var sign = Icon(icon, Sizes.ButtonIcon, on);
            words.VerticalAlignment = VerticalAlignment.Center;
            content = Beside(sign, words);
            sign.VerticalAlignment = VerticalAlignment.Center;
            sign.Margin = default;
        }

        content.HorizontalAlignment = HorizontalAlignment.Center;
        var shape = new Border { Child = content, CornerRadius = new CornerRadius(Sizes.Radius), MinHeight = Sizes.Touch, Padding = new Thickness(Sizes.IconGap, Sizes.Gap) }
            .Token(Border.BackgroundProperty, !isEnabled ? "Surface.Pressed" : isDanger ? "Danger" : "Accent");
        var button = Framed(shape, run, text);
        button.IsEnabled = isEnabled;
        button.Padding = default;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    internal static Button Secondary(string text, Action run, string colour = "Text.Primary", string? icon = null)
    {
        var words = Text(text, colour: colour);
        Control content = words;
        if (icon is not null)
        {
            // In the middle of its words, also in the largest text.
            var sign = Icon(icon, colour: "Text.Accent");
            words.VerticalAlignment = VerticalAlignment.Center;
            content = Beside(sign, words);
            sign.VerticalAlignment = VerticalAlignment.Center;
            sign.Margin = default;
        }

        var button = Framed(content, run, text);
        button.BorderThickness = new Thickness(1);
        return button.Token(Button.BackgroundProperty, "Surface.Raised").Token(Button.BorderBrushProperty, "Border.Strong");
    }

    internal static Button BackButton(Action back)
    {
        var button = Flat(Icon("Icon.Back", Sizes.BarIcon, "Text.Primary"), back, "Back");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(Sizes.SmallGap, Sizes.SmallGap, 0, 0);
        return button;
    }

    internal static TextBox Field(string name) => AsField(new TextBox(), name);

    /// <summary>A text field a finger can hit.</summary>
    internal static T AsField<T>(T box, string name)
        where T : TextBox
    {
        box.MinHeight = Sizes.Touch;
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.CornerRadius = new CornerRadius(Sizes.Radius);
        return box.Token(TextBox.FontSizeProperty, TextSize.Base).Token(TextBox.PlaceholderForegroundProperty, "Text.Secondary").Named(name);
    }

    /// <summary>A field for something to look for: the keyboard is asked to learn nothing from it.</summary>
    internal static TextBox Filter(string name, string text, Action<string> type)
    {
        var box = Quiet(Field(name));
        box.PlaceholderText = name;
        box.Text = text;
        box.TextChanged += (_, _) => type(box.Text ?? string.Empty);
        return box;
    }

    /// <summary>What is typed in <paramref name="box"/> stays there: no undo, and nothing for the keyboard to learn.</summary>
    internal static TextBox Quiet(TextBox box)
    {
        box.IsUndoEnabled = false;
        TextInputOptions.SetContentType(box, TextInputContentType.Search);
        TextInputOptions.SetReturnKeyType(box, TextInputReturnKeyType.Search);
        TextInputOptions.SetIsSensitive(box, true);
        TextInputOptions.SetShowSuggestions(box, false);
        TextInputOptions.SetAutoCapitalization(box, false);
        return box;
    }

    /// <summary>
    /// A field for sentences on several lines. The keyboard helps with them (suggestions, capital letters) and is asked to
    /// learn nothing, as in a search.
    /// </summary>
    internal static TextBox Prose(TextBox box)
    {
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.VerticalContentAlignment = VerticalAlignment.Top;
        box.MinHeight = Sizes.Writing;
        box.Padding = new Thickness(Sizes.IconGap);
        TextInputOptions.SetMultiline(box, true);
        TextInputOptions.SetReturnKeyType(box, TextInputReturnKeyType.Return);
        TextInputOptions.SetIsSensitive(box, true);
        TextInputOptions.SetShowSuggestions(box, true);
        TextInputOptions.SetAutoCapitalization(box, true);
        return box;
    }

    /// <summary>One of a few, in a list that opens.</summary>
    internal static ComboBox Picker<T>(string name, IReadOnlyList<T> choices, T? chosen, Func<T, string> text, Action<T> choose)
    {
        // The names themselves, not the values: a screen reader reads what is in the box.
        var start = chosen is null ? -1 : Enumerable.Range(0, choices.Count).FirstOrDefault(i => Equals(choices[i], chosen), -1);
        var box = new ComboBox
        {
            ItemsSource = choices.Select(text).ToList(),
            SelectedIndex = start,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((item, _) => item is null ? null : Text(item)),
            MinHeight = Sizes.Touch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(Sizes.Radius),
        };
        box.ContainerPrepared += (_, e) =>
        {
            e.Container.MinHeight = Sizes.Touch;
            (e.Container as ComboBoxItem)?.VerticalContentAlignment = VerticalAlignment.Center;
        };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex is >= 0 and var index && index != start)
            {
                choose(choices[index]);
            }
        };
        return box.Token(ComboBox.PlaceholderForegroundProperty, "Text.Secondary").Named(name);
    }

    /// <summary>A row of Settings: its name, what it does, and what is at its right.</summary>
    internal static Control Setting(string title, string? under, Control? right, string name, Action? tap, string colour = "Text.Primary")
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.IconGap };
        var words = Column(2, Text(title, colour: colour));
        words.VerticalAlignment = VerticalAlignment.Center;
        if (under is not null)
        {
            words.Children.Add(Small(under));
        }

        grid.Children.Add(words);
        if (right is not null)
        {
            right.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(right.At(column: 1));
        }

        return RowOf(grid, name, tap);
    }

    /// <summary>A setting that is on or off: the whole row is the switch.</summary>
    internal static Control Switch(string title, string under, bool isOn, Action toggle) =>
        Setting(title, under, SwitchPicture(isOn), $"{title}, {under}, {(isOn ? "on" : "off")}", toggle);

    private static Border SwitchPicture(bool isOn) => new Border
    {
        Width = Sizes.Switch * 2,
        Height = Sizes.Switch,
        CornerRadius = new CornerRadius(Sizes.Switch / 2),
        BorderThickness = new Thickness(1.5),
        Child = new Border
        {
            Width = Sizes.Switch - 8,
            Height = Sizes.Switch - 8,
            CornerRadius = new CornerRadius(Sizes.Switch / 2),
            Margin = new Thickness(2, 0),
            HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        }.Token(Border.BackgroundProperty, isOn ? "Text.OnAccent" : "Text.Muted"),
    }.Token(Border.BackgroundProperty, isOn ? "Accent" : "Surface.Panel").Token(Border.BorderBrushProperty, isOn ? "Accent" : "Text.Muted");

    /// <summary>An icon and words beside it, the icon at the first line.</summary>
    internal static Control Beside(Control icon, Control words)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = Sizes.IconGap };
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 0, 0);
        grid.Children.Add(icon);
        grid.Children.Add(words.At(column: 1));
        return grid;
    }

    private static Button Framed(Control content, Action run, string name)
    {
        var button = Flat(content, run, name);
        button.CornerRadius = new CornerRadius(Sizes.Radius);
        return button;
    }

    /// <summary>A row of a list: an icon, a title, a second line under it, and what a tap does.</summary>
    internal static Control ListRow(Control? icon, Control title, Control? second, string name, Action? tap)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        if (icon is not null)
        {
            icon.Margin = new Thickness(0, 2, Sizes.IconGap, 0);
            icon.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(icon);
        }

        grid.Children.Add((second is null ? Column(0, title) : Column(5, title, second)).At(column: 1));
        return RowOf(grid, name, tap);
    }

    /// <summary>Any content as a row with the line under it, the screen's width.</summary>
    internal static Control RowOf(Control content, string name, Action? tap)
    {
        var line = new Border
        {
            Child = content,
            Padding = new Thickness(Sizes.Edge, Sizes.IconGap),
            MinHeight = Sizes.Touch,
            BorderThickness = new Thickness(0, 0, 0, 1),
        }.Token(Border.BorderBrushProperty, "Border.Subtle");
        return Tappable(line, name, tap);
    }

    /// <summary>A row the whole width that a tap does something with; with none it is only the row.</summary>
    internal static Control Tappable(Control line, string name, Action? tap)
    {
        if (tap is null)
        {
            return line;
        }

        var button = Flat(line, tap, name);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = default;
        button.CornerRadius = default;
        return button;
    }

    /// <summary>A heading over rows, with their number.</summary>
    /// <param name="name">The heading.</param>
    /// <param name="beside">What is said beside it, or null.</param>
    /// <param name="way">A button at the end of the line, or null.</param>
    internal static Control Section(string name, string? beside = null, Control? way = null)
    {
        var row = Wrapped(Small(name, "Text.Secondary", bold: true));
        if (beside is not null)
        {
            row.Children.Add(Small(beside));
        }

        AutomationProperties.SetHeadingLevel(row, 2);
        Control line = row;
        if (way is not null)
        {
            row.VerticalAlignment = VerticalAlignment.Center;
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.IconGap };
            grid.Children.Add(row);
            grid.Children.Add(way.At(column: 1));
            line = grid;
        }

        return new Border { Child = line, Padding = new Thickness(Sizes.Edge, 18, Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }

    /// <summary>Words with a line under the chosen one.</summary>
    internal static Control Tabs(IReadOnlyList<string> names, int chosen, Action<int> choose)
    {
        // The largest font sizes make three words wider than a phone: the last goes to a line of its own.
        var row = new WrapPanel { Margin = new Thickness(Sizes.SmallGap, 0) };
        for (var i = 0; i < names.Count; i++)
        {
            var index = i;
            var isChosen = i == chosen;
            var tab = Flat(Text(names[i], colour: isChosen ? "Text.Primary" : "Text.Muted", bold: true), () => choose(index), isChosen ? $"{names[i]}, shown" : names[i]);
            var line = new Border { Child = tab, BorderThickness = new Thickness(0, 0, 0, Sizes.TabLine), BorderBrush = Brushes.Transparent };
            row.Children.Add(isChosen ? line.Token(Border.BorderBrushProperty, "Text.Accent") : line);
        }

        return new Border { Child = row, BorderThickness = new Thickness(0, 0, 0, 1) }.Token(Border.BorderBrushProperty, "Border.Subtle");
    }

    /// <summary>A list's tabs with the Filter button at their end.</summary>
    internal static Control TabsAndFilter(IReadOnlyList<string> names, int chosen, Action<int> choose, bool isFiltered, Action filter)
    {
        var colour = isFiltered ? "Text.Accent" : "Text.Secondary";
        var button = Flat(Row(6, Icon("Icon.Filter", colour: colour), Text("Filter", colour: colour)), filter, isFiltered ? "Filter, on" : "Filter");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(Tabs(names, chosen, choose));
        grid.Children.Add(new Border { Child = button, BorderThickness = new Thickness(0, 0, 0, 1) }.Token(Border.BorderBrushProperty, "Border.Subtle").At(column: 1));
        return grid;
    }

    /// <summary>What is filtered by, above the list: each with a tap to take it away.</summary>
    internal static Control RemovableChips(IEnumerable<(string Label, Action Remove)> chips)
    {
        var drawn = chips.Select(c =>
        {
            var shape = new Border
            {
                Child = Row(6, Small(c.Label, "Text.Primary"), Icon("Icon.Close", Sizes.SmallIcon)),
                Padding = new Thickness(Sizes.IconGap, 6),
                CornerRadius = new CornerRadius(Sizes.Edge),
            }.Token(Border.BackgroundProperty, "Surface.Selected");
            var chip = Flat(shape, c.Remove, $"{c.Label}, remove this filter");
            chip.Padding = new Thickness(0, Sizes.SmallGap);
            return (Control)chip;
        });
        return Padded(Wrapped([.. drawn]), Sizes.SmallGap, 0);
    }

    /// <summary>Two or three ways to look at the same thing, as wide as the screen.</summary>
    internal static Control Segments(IReadOnlyList<string> names, int chosen, Action<int> choose)
    {
        var row = new UniformGrid { Rows = 1 };
        for (var i = 0; i < names.Count; i++)
        {
            var index = i;
            var isChosen = i == chosen;
            var button = Flat(Text(names[i], colour: isChosen ? "Text.Primary" : "Text.Secondary", bold: isChosen), () => choose(index), isChosen ? $"{names[i]}, shown" : names[i]);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.CornerRadius = default;
            var shape = new Border { Child = button };
            row.Children.Add(isChosen ? shape.Token(Border.BackgroundProperty, "Surface.Selected") : shape);
        }

        return new Border { Child = row, CornerRadius = new CornerRadius(Sizes.Radius), BorderThickness = new Thickness(1), ClipToBounds = true }
            .Token(Border.BorderBrushProperty, "Border.Strong");
    }

    /// <summary>A rounded choice of a few (Open, All).</summary>
    internal static Control Chip(string text, bool chosen, Action choose)
    {
        var shape = new Border
        {
            Child = Small(text, chosen ? "Text.Primary" : "Text.Secondary", bold: chosen),
            Padding = new Thickness(Sizes.IconGap, 6),
            CornerRadius = new CornerRadius(Sizes.Edge),
            BorderThickness = new Thickness(1),
        }.Token(Border.BorderBrushProperty, chosen ? "Text.Accent" : "Border.Strong").Token(Border.BackgroundProperty, chosen ? "Surface.Selected" : "Surface.Panel");
        var button = Flat(shape, choose, chosen ? $"{text}, shown" : text);
        button.Padding = new Thickness(0, Sizes.SmallGap);
        return button;
    }

    /// <summary>How wide a word of the bar at the bottom is as the one shown, which is the widest it gets.</summary>
    internal static double WidthInBar(string word) => WidthOf(word, TextSize.InBar, FontWeight.SemiBold);

    /// <summary>How wide a small text is on one line.</summary>
    internal static double SmallWidth(string text) => WidthOf(text, TextSize.Small, FontWeight.Normal);

    /// <summary>How wide a text of the normal size is on one line.</summary>
    internal static double BaseWidth(string text) => WidthOf(text, TextSize.Base, FontWeight.Normal);

    /// <summary>How wide "1 of 45" is between two arrows.</summary>
    internal static double NumberWidth(string text) => WidthOf(text, TextSize.Number, FontWeight.Normal);

    private static double WidthOf(string text, string key, FontWeight weight) => new FormattedText(
        text, English, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: weight),
        Application.Current!.TryGetResource(key, null, out var size) && size is double points ? points : 13, Brushes.Black).Width;

    /// <summary>A rounded choice of many: what is chosen, and a sheet with the others behind it.</summary>
    internal static Control Opener(string text, string what, Action open)
    {
        // A long name is cut before the sign that says that there are others.
        var name = Text(text, TextSize.Small, wrap: false);
        var sign = Icon("Icon.ChevronDown", Sizes.SmallIcon);
        DockPanel.SetDock(sign, Dock.Right);
        var shape = new Border
        {
            Child = new DockPanel { HorizontalSpacing = Sizes.Gap, Children = { sign, name } },
            Padding = new Thickness(Sizes.IconGap, 6),
            CornerRadius = new CornerRadius(Sizes.Radius),
            BorderThickness = new Thickness(1),
        }.Token(Border.BorderBrushProperty, "Border.Strong").Token(Border.BackgroundProperty, "Surface.Panel");
        var button = Flat(shape, open, $"{text}, choose {what}");
        button.Padding = new Thickness(0, Sizes.SmallGap);
        return button;
    }

    /// <summary>A message over the content, in a status's colours.</summary>
    /// <param name="text">What it says.</param>
    /// <param name="tone">The status whose colours it has.</param>
    /// <param name="action">What can be done, under the text.</param>
    /// <param name="lead">Bold words before the text.</param>
    /// <param name="icon">Another icon than the tone's.</param>
    internal static Control Banner(string text, string tone, Control? action = null, string? lead = null, string? icon = null)
    {
        var words = Text(lead is null ? text : string.Empty, colour: "Text.Primary");
        if (lead is not null)
        {
            words.Inlines!.Add(new Avalonia.Controls.Documents.Run(lead) { FontWeight = FontWeight.SemiBold });
            words.Inlines.Add(" " + text);
        }

        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
        var picture = Icon(icon ?? (tone == "Failed" ? "Icon.Failed" : "Icon.Waiting"), colour: $"Status.{tone}.Foreground");
        picture.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(picture);
        grid.Children.Add((action is null ? (Control)words : Column(Sizes.Gap, words, action)).At(column: 1));
        return new Border { Child = grid, Padding = new Thickness(Sizes.Edge, Sizes.IconGap) }.Token(Border.BackgroundProperty, $"Status.{tone}.Background");
    }

    internal static string Count(int number) => number.ToString(English);
}
