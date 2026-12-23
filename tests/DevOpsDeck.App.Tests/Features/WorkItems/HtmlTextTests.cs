using DevOpsDeck.App.Features.WorkItems;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

public class HtmlTextTests
{
    [Test]
    public async Task Tags_go_blocks_break_lines_and_entities_decode()
    {
        var text = HtmlText.ToPlainText("<div>Show the reference &amp; <b>sort</b> it.</div><div>Second&nbsp;line<br>third</div>");

        await Assert.That(text).IsEqualTo("Show the reference & sort it.\n\nSecond line\nthird");
    }

    [Test]
    public async Task List_items_get_bullets()
    {
        var text = HtmlText.ToPlainText("<p>Steps:</p><ul><li>One</li><li>Two</li></ul>");

        await Assert.That(text).IsEqualTo("Steps:\n\n• One\n• Two");
    }

    [Test]
    public async Task Scripts_styles_and_comments_leave_nothing_behind()
    {
        var text = HtmlText.ToPlainText("<style>p{color:red}</style><!-- note --><p>Kept</p><script>alert('x')</script><SCRIPT>more</SCRIPT>");

        await Assert.That(text).IsEqualTo("Kept");
    }

    [Test]
    public async Task Empty_or_broken_html_gives_readable_text()
    {
        await Assert.That(HtmlText.ToPlainText(null)).IsEqualTo(string.Empty);
        await Assert.That(HtmlText.ToPlainText("   ")).IsEqualTo(string.Empty);
        await Assert.That(HtmlText.ToPlainText("plain text, no tags")).IsEqualTo("plain text, no tags");
        await Assert.That(HtmlText.ToPlainText("1 &lt; 2 <b>bold")).IsEqualTo("1 < 2 bold");
        await Assert.That(HtmlText.ToPlainText("cut off <a href=")).IsEqualTo("cut off");
    }

    [Test]
    public async Task Links_keep_their_text_only()
    {
        await Assert.That(HtmlText.ToPlainText("See <a href=\"https://example.test/spec\">the spec</a>.")).IsEqualTo("See the spec.");
    }
}
