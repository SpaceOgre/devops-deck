using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Controls;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>What the renderers of one <see cref="MarkdownView"/> read from it while it renders.</summary>
internal interface IMarkdownRenderHost
{
    IMarkdownMentions? Mentions { get; }

    ICommand? MentionCommand { get; }

    ICommand? MentionBrowserCommand { get; }

    /// <summary>A brush for text a person coloured: readable on the theme's surfaces, and following the theme.</summary>
    IBrush TextBrush(HexColour colour);

    /// <summary>Whether the section starting at <paramref name="start"/> is open: as the user left it, else as written.</summary>
    bool IsDetailsOpen(int start, bool startsOpen);

    /// <summary>The user opened or closed the section starting at <paramref name="start"/>; kept while the text is the same.</summary>
    void DetailsToggled(int start, bool isOpen);
}

/// <summary>
/// Our renderers for the blocks and inlines MarkView does not know: <see cref="DetailsSection"/> as a
/// <see cref="MarkdownDetails"/>, <see cref="MentionInline"/> as a <see cref="MentionChip"/> (or its text) and
/// <see cref="PersonMentionInline"/> as a <see cref="PersonMention"/>, <see cref="EmojiTextInline"/> as a run in the
/// colour emoji font (<c>Font.Emoji</c>) and <see cref="ColourSpanInline"/> as a span in its colour.
/// </summary>
internal sealed class MarkdownRenderersExtension(IMarkdownRenderHost host) : IMarkViewExtension
{
    public void Register(AvaloniaRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        renderer.ObjectRenderers.Add(new DetailsSectionRenderer(host));
        renderer.ObjectRenderers.Add(new MentionRenderer(host));
        renderer.ObjectRenderers.Add(new PersonMentionRenderer(host));
        renderer.ObjectRenderers.Add(new EmojiTextRenderer());
        renderer.ObjectRenderers.Add(new ColourSpanRenderer(host));
    }
}

internal sealed class DetailsSectionRenderer(IMarkdownRenderHost host) : AvaloniaObjectRenderer<DetailsSection>
{
    protected override void Write(AvaloniaRenderer renderer, DetailsSection obj)
    {
        var start = obj.Span.Start;
        var summary = obj.Summary;
        var inlines = new InlineCollection();
        renderer.Push(inlines);
        if (obj.Label?.Inline is { } label)
        {
            foreach (var inline in label)
            {
                if (inline is DetailsSummaryText text)
                {
                    renderer.WriteInline(new Run(text.Text));
                }
                else
                {
                    renderer.Write(inline);
                }
            }
        }
        else
        {
            renderer.WriteInline(new Run(summary));
        }

        renderer.Pop();
        var details = new MarkdownDetails
        {
            Summary = summary,
            SummaryInlines = inlines,
            IsExpanded = host.IsDetailsOpen(start, obj.StartsOpen),
        };
        details.PropertyChanged += (_, e) =>
        {
            if (e.Property == MarkdownDetails.IsExpandedProperty)
            {
                host.DetailsToggled(start, details.IsExpanded);
            }
        };
        // The row copies as its summary; the body's blocks are selectable and copy as text, as any other.
        MarkdownSelection.SetCopyText(details, summary);
        renderer.Push(details.Body);
        foreach (var block in obj)
        {
            if (block != obj.Label)
            {
                renderer.Write(block);
            }
        }
        renderer.Pop();
        renderer.WriteBlock(details.Section);
    }
}

internal sealed class MentionRenderer(IMarkdownRenderHost host) : AvaloniaObjectRenderer<MentionInline>
{
    protected override void Write(AvaloniaRenderer renderer, MentionInline obj)
    {
        if (host.Mentions?.Find(obj.Kind, obj.Id) is { } mention)
        {
            // Centred on the line, not sitting on its baseline: the chip is taller than the text. Selected and copied, it
            // is the mention as written (#4102), not nothing.
            var chip = new MentionChip
            {
                Mention = mention,
                Command = host.MentionCommand,
                BrowserCommand = host.MentionBrowserCommand,
                CommandParameter = mention,
            };
            MarkdownSelection.SetCopyText(chip, mention.Written);
            renderer.WriteInline(new InlineUIContainer(chip) { BaselineAlignment = BaselineAlignment.Center });
        }
        else
        {
            renderer.WriteInline(new Run(obj.Text));
        }
    }
}

internal sealed class PersonMentionRenderer(IMarkdownRenderHost host) : AvaloniaObjectRenderer<PersonMentionInline>
{
    protected override void Write(AvaloniaRenderer renderer, PersonMentionInline obj)
    {
        // Always a control, known or not: an unknown person shows "@unknown user" with the id as tooltip, never the raw
        // id. Selected and copied, a known person is "@Name"; an unknown one its mention as written, so nothing is lost.
        var person = host.Mentions?.FindPerson(obj.Id);
        var chip = new PersonMention { Person = person, Id = obj.Id };
        MarkdownSelection.SetCopyText(chip, person?.Text ?? obj.Text);
        renderer.WriteInline(new InlineUIContainer(chip) { BaselineAlignment = BaselineAlignment.Center });
    }
}

/// <summary>The words of a coloured <c>span</c>; of two nested ones the inner colour is seen.</summary>
internal sealed class ColourSpanRenderer(IMarkdownRenderHost host) : AvaloniaObjectRenderer<ColourSpanInline>
{
    protected override void Write(AvaloniaRenderer renderer, ColourSpanInline obj)
    {
        var span = new Span { Foreground = host.TextBrush(obj.Colour) };
        renderer.Push(span.Inlines);
        renderer.WriteChildren(obj);
        renderer.Pop();
        renderer.WriteInline(span);
    }
}

/// <summary>
/// An emoji run (<see cref="EmojiTextInline"/>) in <c>Font.Emoji</c>, at the size of the text around it.
/// <para>
/// A line with an emoji is a little taller than one without (17.4 px against 15.7 at 13 px): Avalonia makes a line as
/// tall as the largest ascent, descent and line gap of its fonts, and the colour emoji fonts have a line gap Inter has
/// not. Drawing the emoji smaller barely helps (11.7 px still gives 17.3), and a fixed <c>LineHeight</c> on Markdown text
/// moves the baseline of a line that holds a mention chip so that its text is drawn over the next line; so neither is
/// done. A line with a chip is taller for the same reason.
/// </para>
/// </summary>
internal sealed class EmojiTextRenderer : AvaloniaObjectRenderer<EmojiTextInline>
{
    // The token, read once; the same names if the app's resources are not there.
    private static readonly Lazy<FontFamily> _emoji = new(() =>
        Application.Current?.TryFindResource("Font.Emoji", out var value) == true && value is FontFamily family
            ? family
            : new FontFamily("Segoe UI Emoji, Apple Color Emoji, Noto Color Emoji"));

    protected override void Write(AvaloniaRenderer renderer, EmojiTextInline obj) =>
        renderer.WriteInline(new Run(obj.Text) { FontFamily = _emoji.Value });
}
