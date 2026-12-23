using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// Emoji in colour: which graphemes the Markdown pass gives the emoji font (<see cref="EmojiPresentationExtension"/>),
/// that code and plain symbols keep their text font, that copying gives the text as written, and, on Windows (where
/// Segoe UI Emoji is a system font), which font Skia really draws them with, in Markdown and in <c>Font.Ui</c> text.
/// </summary>
public class EmojiTests
{
    private static readonly string[] _uiSamples = ["👍", "1️⃣", "#️⃣", "🎉", "Plain"];

    private const string Sample = "Tried it ✅ 👍🏽 👨‍👩‍👧 🇸🇪 1️⃣ #️⃣ ❤️ ⚠️ :tada: and © → ★ ✓ 1 #";

    [Test]
    [Arguments("👍")]
    [Arguments("👍🏽")]
    [Arguments("👨‍👩‍👧")]
    [Arguments("🇸🇪")]
    [Arguments("1️⃣")]
    [Arguments("#️⃣")]
    [Arguments("❤️")]
    [Arguments("⚠️")]
    [Arguments("©️")]
    [Arguments("✅")]
    [Arguments("⭐")]
    [Arguments("⌛")]
    [Arguments("🎉")]
    public async Task An_emoji_grapheme_is_an_emoji(string grapheme) =>
        await Assert.That(EmojiPresentationExtension.IsEmoji(grapheme)).IsTrue();

    [Test]
    [Arguments("a")]
    [Arguments("1")]
    [Arguments("#")]
    [Arguments("©")]
    [Arguments("→")]
    [Arguments("★")]
    [Arguments("✓")]
    [Arguments("❤")]
    [Arguments("❤︎")]
    [Arguments("é")]
    [Arguments("")]
    public async Task Text_and_text_presentation_symbols_are_not(string grapheme) =>
        await Assert.That(EmojiPresentationExtension.IsEmoji(grapheme)).IsFalse();

    [Test]
    public async Task Parts_keep_every_character_and_group_neighbouring_emoji()
    {
        var parts = EmojiPresentationExtension.Parts("Hi 👍🏽🎉 there ❤️!");

        await Assert.That(string.Concat(parts.Select(p => p.Text))).IsEqualTo("Hi 👍🏽🎉 there ❤️!");
        await Assert.That(parts.Select(p => p.IsEmoji)).IsEquivalentTo([false, true, false, true, false]);
        await Assert.That(parts[1].Text).IsEqualTo("👍🏽🎉");
        await Assert.That(EmojiPresentationExtension.Parts("plain → text © 2026")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task Markdown_gives_emoji_their_own_inline_outside_code_and_shortcodes_too()
    {
        var document = Markdig.Markdown.Parse("Done ✅ :tada: `code ✅` and *still ❤️*\n\n```\nblock ✅\n```", MarkdownText.Pipeline);

        var emoji = document.Descendants<EmojiTextInline>().Select(e => e.Text).ToList();
        await Assert.That(emoji).IsEquivalentTo(["✅", "🎉", "❤️"]);
        await Assert.That(document.Descendants<CodeInline>().Single().Content).IsEqualTo("code ✅");
    }

    [Test]
    public async Task Emoji_draw_in_the_emoji_font_and_copy_as_written()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            var view = new MarkdownView { Markdown = Sample + "\n\n# Heading 🎉\n\n| a 👍 | b |\n|---|---|\n| ⚠️ | x |\n\n> quote ❤️\n\n- item ✅" };
            var window = new Window { Width = 800, Height = 600, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();
            Dispatcher.UIThread.RunJobs();
            var viewer = view.GetVisualDescendants().OfType<MarkdownViewer>().Single();
            var emoji = (FontFamily)Application.Current!.FindResource("Font.Emoji")!;
            var runs = view.GetVisualDescendants().OfType<TextBlock>()
                .SelectMany(t => (IEnumerable<Avalonia.Controls.Documents.Inline>?)t.Inlines ?? [])
                .OfType<Run>()
                .Where(r => r.FontFamily == emoji)
                .Select(r => r.Text)
                .ToList();
            var fonts = Shaped(view).Where(s => s.Text.Any(char.IsSurrogate) || s.Text.Contains('️', StringComparison.Ordinal))
                .Select(s => s.Family).Distinct().ToList();
            viewer.SelectAll();
            var copied = viewer.SelectedText;
            window.Close();
            return (runs, fonts, copied);
        });

        await Assert.That(seen.runs).Contains("✅");
        await Assert.That(seen.runs).Contains("❤️");
        await Assert.That(seen.runs).Contains("⚠️");
        await Assert.That(seen.runs).Contains("🎉");
        await Assert.That(seen.runs).Contains("1️⃣");
        await Assert.That(seen.copied).Contains("Tried it ✅ 👍🏽 👨‍👩‍👧 🇸🇪 1️⃣ #️⃣ ❤️ ⚠️ 🎉 and © → ★ ✓ 1 #");
        if (OperatingSystem.IsWindows())
        {
            await Assert.That(string.Join(",", seen.fonts)).IsEqualTo("Segoe UI Emoji");
        }
    }

    [Test]
    public async Task Ui_text_falls_back_to_the_colour_emoji_font_before_the_system_font()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var families = await HeadlessApp.RunAsync(() =>
        {
            var ui = (FontFamily)Application.Current!.FindResource("Font.Ui")!;
            var found = new Dictionary<string, string>();
            foreach (var text in _uiSamples)
            {
                var layout = new TextLayout(text, new Typeface(ui), 13, Brushes.Black);
                found[text] = string.Join(",", layout.TextLines.SelectMany(l => l.TextRuns).OfType<ShapedTextRun>().Select(r => r.GlyphRun.GlyphTypeface.FamilyName).Distinct());
            }

            return Task.FromResult(found);
        });

        // A keycap went to Segoe UI (monochrome) before the emoji font was in Font.Ui's list.
        await Assert.That(families["👍"]).IsEqualTo("Segoe UI Emoji");
        await Assert.That(families["1️⃣"]).IsEqualTo("Segoe UI Emoji");
        await Assert.That(families["#️⃣"]).IsEqualTo("Segoe UI Emoji");
        await Assert.That(families["🎉"]).IsEqualTo("Segoe UI Emoji");
        await Assert.That(families["Plain"]).IsEqualTo("Inter");
    }

    private static IEnumerable<(string Text, string Family)> Shaped(Control root) =>
        root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.TextLayout is not null)
            .SelectMany(t => t.TextLayout.TextLines)
            .SelectMany(l => l.TextRuns)
            .OfType<ShapedTextRun>()
            .Select(r => (r.Text.ToString(), r.GlyphRun.GlyphTypeface.FamilyName));
}
