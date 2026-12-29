using System.Globalization;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Tests.Shared.Items;

/// <summary>What Copy id copies, on the computer and the phone.</summary>
public sealed class CopiedIdTests
{
    [Test]
    public async Task The_number_alone_without_marks_or_grouping_whatever_the_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            await Assert.That(CopiedId.Of(4809)).IsEqualTo("4809");
            await Assert.That(CopiedId.Of(1234567)).IsEqualTo("1234567");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
