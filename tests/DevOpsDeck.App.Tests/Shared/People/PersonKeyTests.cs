using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Tests.Shared.People;

public class PersonKeyTests
{
    [Test]
    [Arguments("Robin Sample", "RS")]
    [Arguments("robin sample", "RS")]
    [Arguments("Robin", "R")]
    [Arguments("Noor van der Sample", "NS")]
    [Arguments("  Ivo   Sample  ", "IS")]
    [Arguments("Åsa Örn", "ÅÖ")]
    [Arguments("[Sample Project]\\Release approvers", "SA")]
    [Arguments("orders-api CI", "OC")]
    [Arguments("", "?")]
    [Arguments("  ", "?")]
    [Arguments("--- ...", "?")]
    [Arguments(null, "?")]
    public async Task Initials_are_the_first_letters_of_the_first_and_last_word(string? name, string expected)
    {
        await Assert.That(PersonKey.InitialsOf(name)).IsEqualTo(expected);
    }

    [Test]
    public async Task Only_a_person_with_a_descriptor_has_a_picture()
    {
        var id = Guid.Parse("5A3C1E00-0000-4000-8000-000000000011");
        const string Descriptor = "aad.Tm9vcg==";

        await Assert.That(PersonKey.Of(id, "Noor Sample", descriptor: Descriptor).HasPicture).IsTrue();
        await Assert.That(PersonKey.Of(id, "Noor Sample").Id).IsEqualTo("5a3c1e00-0000-4000-8000-000000000011");
        await Assert.That(PersonKey.Of(id, "Noor Sample").HasPicture).IsFalse();
        await Assert.That(PersonKey.Of(null, "Noor Sample", descriptor: Descriptor).HasPicture).IsTrue();
        await Assert.That(PersonKey.Of(id, "Release approvers", isGroup: true, descriptor: "vssgp.UmVs").HasPicture).IsFalse();
        await Assert.That(PersonKey.Of(id, "Noor Sample", descriptor: " ").HasPicture).IsFalse();
        await Assert.That(PersonKey.NameOnly("Noor Sample").HasPicture).IsFalse();
    }

    [Test]
    public async Task The_cache_id_is_the_id_else_the_descriptor_as_sent()
    {
        await Assert.That(new PersonKey("5A3C1E00-0000-4000-8000-000000000011", "N", Descriptor: "aad.Tm9v").CacheId)
            .IsEqualTo("5a3c1e00-0000-4000-8000-000000000011");
        await Assert.That(new PersonKey(null, "N", Descriptor: " aad.Tm9vQQ ").CacheId).IsEqualTo("aad.Tm9vQQ");
        await Assert.That(new PersonKey("5a3c1e00-0000-4000-8000-000000000011", "N").CacheId).IsNull();
    }
}
