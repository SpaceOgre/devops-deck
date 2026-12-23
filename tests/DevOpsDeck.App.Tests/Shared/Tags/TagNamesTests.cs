using DevOpsDeck.App.Shared.Tags;

namespace DevOpsDeck.App.Tests.Shared.Tags;

public class TagNamesTests
{
    [Test]
    public async Task A_field_is_split_on_semicolons_keeping_order_case_spaces_and_letters()
    {
        await Assert.That(TagNames.Parse("Backend; Needs design;Överföring ;; ")).IsEquivalentTo(
            ["Backend", "Needs design", "Överföring"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(TagNames.Parse(null)).IsEmpty();
    }

    [Test]
    public async Task Another_case_is_the_same_tag()
    {
        await Assert.That(TagNames.Same("ÖVERFÖRING", "Överföring")).IsTrue();
        await Assert.That(TagNames.Same("Export", "Exports")).IsFalse();
    }

    [Test]
    [Arguments("a,b", "A tag cannot contain a comma or a semicolon.")]
    [Arguments("a;b", "A tag cannot contain a comma or a semicolon.")]
    [Arguments("a\tb", "A tag cannot contain control or formatting characters.")]
    [Arguments("  ", "A tag needs a name.")]
    public async Task A_name_Azure_DevOps_refuses_is_said(string name, string problem) =>
        await Assert.That(TagNames.Problem(name)).IsEqualTo(problem);

    [Test]
    public async Task A_name_has_at_most_400_characters()
    {
        await Assert.That(TagNames.Problem(new string('a', 400))).IsNull();
        await Assert.That(TagNames.Problem(new string('a', 401))).IsEqualTo("A tag has at most 400 characters.");
        await Assert.That(TagNames.Problem("Needs design å ä ö")).IsNull();
    }

    [Test]
    public async Task The_dialog_s_text_warns_about_a_leading_at_sign()
    {
        await Assert.That(TagNames.CreateConsequence("@soon", "!4821", "pull request")).EndsWith("A tag that starts with @ cannot be used in queries.");
        await Assert.That(TagNames.CreateConsequence("soon", "!4821", "pull request")).DoesNotContain("@");
    }
}
