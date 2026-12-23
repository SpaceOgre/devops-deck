using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Tests.Connection;

public sealed class PastedTokenTests
{
    private const string Token = "an-invented-token-for-this-test";

    [Test]
    [Arguments(null, "a", false)]
    [Arguments("", "abc", false)]
    [Arguments("abc", "abcd", false)]
    [Arguments(Token, "", false)]
    [Arguments(null, Token, true)]
    [Arguments("", Token, true)]
    [Arguments("abc", "abc" + Token, true)]
    public async Task Much_text_at_once_was_not_typed(string? before, string? after, bool cameAtOnce) =>
        await Assert.That(PastedToken.CameAtOnce(before, after)).IsEqualTo(cameAtOnce);

    /// <summary>Only the token itself is taken off the clipboard, never something else that is on it.</summary>
    [Test]
    [Arguments(Token, Token, true)]
    [Arguments(Token + "\n", Token, true)]
    [Arguments("a shopping list", Token, false)]
    [Arguments("token", Token, false)]
    [Arguments("", Token, false)]
    [Arguments(null, Token, false)]
    [Arguments(Token, null, false)]
    public async Task Only_the_token_in_the_field_is_taken_off(string? clipboard, string? field, bool isStillOn) =>
        await Assert.That(PastedToken.IsStillOn(clipboard, field)).IsEqualTo(isStillOn);
}
