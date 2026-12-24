using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Tests.Shared.Updates;

public sealed class UpdateVersionTests
{
    // Semantic Versioning's own example, with a number too long for an int and the releases around it.
    private static readonly string[] _inOrder =
    [
        "0.9.0", "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11",
        "1.0.0-beta.99999999999999999999", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.2.0", "1.10.0-rc.1", "1.10.0", "2.0.0",
    ];

    [Test]
    public async Task Versions_are_ordered_by_number_and_a_prerelease_is_below_its_release()
    {
        foreach (var (i, left) in _inOrder.Index())
        {
            foreach (var (j, right) in _inOrder.Index())
            {
                await Assert.That(Math.Sign(Parse(left).CompareTo(Parse(right)))).IsEqualTo(Math.Sign(i - j)).Because($"{left} and {right}");
            }
        }
    }

    [Test]
    [Arguments("")]
    [Arguments(null)]
    [Arguments("1.2")]
    [Arguments("v1.2.3")]
    [Arguments("1.2.3.4")]
    [Arguments("01.2.3")]
    [Arguments("1.2.3-")]
    [Arguments("1.2.3-rc..1")]
    [Arguments("1.2.3-rc.01")]
    [Arguments("1.2.3+build")]
    [Arguments("1.2.3 ")]
    [Arguments("1.2.3\n")]
    [Arguments("1.2.3-../x")]
    [Arguments("1.2.99999999999")]
    [Arguments("١.2.3")]
    public async Task Another_form_is_no_version(string? text) =>
        await Assert.That(UpdateVersion.TryParse(text, out _)).IsFalse();

    [Test]
    public async Task A_version_is_written_as_it_was_read()
    {
        foreach (var text in _inOrder)
        {
            await Assert.That(Parse(text).ToString()).IsEqualTo(text);
        }
    }

    private static UpdateVersion Parse(string text) =>
        UpdateVersion.TryParse(text, out var version) ? version : throw new ArgumentException(text);
}
