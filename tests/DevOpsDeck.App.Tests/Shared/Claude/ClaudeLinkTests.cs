using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Claude;

namespace DevOpsDeck.App.Tests.Shared.Claude;

/// <summary>Links are only built and recorded here: nothing is opened.</summary>
public class ClaudeLinkTests
{
    private static readonly string _folder = OperatingSystem.IsWindows() ? "D:\\src\\orders-api" : "/Users/alex/src/orders-api";

    private static readonly string _folderEscaped = Uri.EscapeDataString(_folder);

    [Test]
    public async Task Each_route_has_its_exact_form()
    {
        await Assert.That(ClaudeLink.Build(ClaudeRoute.Desktop, "Hi there", _folder)).IsEqualTo($"claude://code/new?q=Hi%20there&folder={_folderEscaped}");
        await Assert.That(ClaudeLink.Build(ClaudeRoute.Terminal, "Hi there", _folder)).IsEqualTo($"claude-cli://open?q=Hi%20there&cwd={_folderEscaped}");
        await Assert.That(ClaudeLink.Build(ClaudeRoute.VsCode, "Hi there", _folder)).IsEqualTo("vscode://anthropic.claude-code/open?prompt=Hi%20there");
        await Assert.That(ClaudeLink.Build(ClaudeRoute.Desktop, "Hi")).IsEqualTo("claude://code/new?q=Hi");
    }

    [Test]
    [Arguments(ClaudeRoute.Desktop)]
    [Arguments(ClaudeRoute.Terminal)]
    [Arguments(ClaudeRoute.VsCode)]
    public async Task Line_breaks_letters_and_link_characters_reach_the_other_side_unchanged(ClaudeRoute route)
    {
        const string prompt = "å ä ö Å\nsecond line\ttab 100% #1 a&b=c+d ?x=y \"quoted\" 'single' ../.. \\ / 😀 %41 &folder=C:\\other";

        var link = ClaudeLink.Build(route, prompt, _folder);

        await Assert.That(ClaudeLink.IsOurs(route, link)).IsTrue();
        await Assert.That(ClaudeLink.ToUri(link).AbsoluteUri).IsEqualTo(link);
        await Assert.That(link).Contains("%C3%A5%20%C3%A4%20%C3%B6");
        await Assert.That(link).Contains("%0Asecond%20line%09tab");
        await Assert.That(link.Any(c => c is ' ' or '"' or '\n' or '#' or '+')).IsFalse();
        // One query with the prompt, and at most the folder: nothing in the text adds a parameter.
        var query = link[(link.IndexOf('?', StringComparison.Ordinal) + 1)..];
        var parameters = query.Split('&');
        await Assert.That(parameters.Length).IsEqualTo(route == ClaudeRoute.VsCode ? 1 : 2);
        await Assert.That(Uri.UnescapeDataString(parameters[0][(parameters[0].IndexOf('=', StringComparison.Ordinal) + 1)..])).IsEqualTo(prompt);
    }

    [Test]
    [Arguments(ClaudeRoute.Desktop)]
    [Arguments(ClaudeRoute.Terminal)]
    [Arguments(ClaudeRoute.VsCode)]
    public async Task Control_and_direction_characters_travel_only_escaped(ClaudeRoute route)
    {
        var link = ClaudeLink.Build(route, "a\u0000b\u202Ec\u001Bd\re");

        await Assert.That(ClaudeLink.IsOurs(route, link)).IsTrue();
        await Assert.That(link).Contains("a%00b%E2%80%AEc%1Bd%0De");
    }

    [Test]
    public async Task A_long_text_fits_up_to_the_limit_and_no_further()
    {
        // å is six characters in a link.
        var fits = ClaudeLink.Build(ClaudeRoute.Desktop, new string('å', 4_990), _folder);
        var tooLong = ClaudeLink.Build(ClaudeRoute.Desktop, new string('å', 5_000), _folder);

        await Assert.That(fits.Length).IsLessThanOrEqualTo(ClaudeLink.MaxLength);
        await Assert.That(ClaudeLink.IsOurs(ClaudeRoute.Desktop, fits)).IsTrue();
        await Assert.That(tooLong.Length).IsGreaterThan(ClaudeLink.MaxLength);
        await Assert.That(ClaudeLink.IsOurs(ClaudeRoute.Desktop, tooLong)).IsFalse();
    }

    [Test]
    public async Task The_budgets_are_the_desktop_app_s_and_the_others()
    {
        await Assert.That(ClaudeLink.Budget(ClaudeRoute.Desktop)).IsEqualTo(12_000);
        await Assert.That(ClaudeLink.Budget(ClaudeRoute.Terminal)).IsEqualTo(4_500);
        await Assert.That(ClaudeLink.Budget(ClaudeRoute.VsCode)).IsEqualTo(4_500);
    }

    [Test]
    [Arguments(ClaudeRoute.Desktop, "claude://code/new?q=a&folder=%5C%5Cserver%5Cshare")]
    [Arguments(ClaudeRoute.Desktop, "claude://code/new?q=a&folder=..%2Fx")]
    [Arguments(ClaudeRoute.Desktop, "claude://code/new?q=a&folder=relative")]
    [Arguments(ClaudeRoute.Desktop, "claude://code/new?q=a&file=x")]
    [Arguments(ClaudeRoute.Desktop, "claude://code/new?q=a&q=b")]
    [Arguments(ClaudeRoute.Desktop, "claude://code/new?q=a b")]
    [Arguments(ClaudeRoute.Desktop, "claude://code/new?q=a#b")]
    [Arguments(ClaudeRoute.Desktop, "claude://code/open?q=a")]
    [Arguments(ClaudeRoute.Desktop, "claude://settings/new?q=a")]
    [Arguments(ClaudeRoute.Desktop, "claude-cli://open?q=a")]
    [Arguments(ClaudeRoute.Terminal, "claude-cli://open?q=a&repo=x")]
    [Arguments(ClaudeRoute.Terminal, "claude-cli://open/?q=a")]
    [Arguments(ClaudeRoute.VsCode, "vscode://anthropic.claude-code/open?prompt=a&session=1")]
    [Arguments(ClaudeRoute.VsCode, "vscode://file/D:/a.cs")]
    [Arguments(ClaudeRoute.VsCode, "vscode://ms-python.python/open?prompt=a")]
    [Arguments(ClaudeRoute.Desktop, "https://code/new?q=a")]
    public async Task No_other_address_passes_the_check(ClaudeRoute route, string link)
    {
        await Assert.That(ClaudeLink.IsOurs(route, link)).IsFalse();
    }

    [Test]
    [Arguments("")]
    [Arguments("src")]
    [Arguments("\\\\server\\share")]
    [Arguments("//server/share")]
    public async Task A_folder_that_is_not_allowed_is_left_out(string folder)
    {
        await Assert.That(ClaudeLink.IsFolderAllowed(folder)).IsFalse();
        await Assert.That(ClaudeLink.Build(ClaudeRoute.Desktop, "a", folder)).IsEqualTo("claude://code/new?q=a");
    }

    [Test]
    public async Task A_folder_with_dots_up_or_invisible_characters_is_not_allowed()
    {
        await Assert.That(ClaudeLink.IsFolderAllowed(Path.Combine(_folder, "..", "other"))).IsFalse();
        await Assert.That(ClaudeLink.IsFolderAllowed(_folder + "\u202E")).IsFalse();
        await Assert.That(ClaudeLink.IsFolderAllowed(_folder + "\n")).IsFalse();
        await Assert.That(ClaudeLink.IsFolderAllowed(_folder + " å&#%")).IsTrue();
    }

    [Test]
    public async Task The_launcher_opens_a_checked_link_and_only_that()
    {
        var opened = new List<Uri>();
        var launcher = new EditorLauncher(
            new MemoryCheckoutFiles(),
            uri =>
            {
                opened.Add(uri);
                return Task.FromResult(true);
            },
            () => true,
            _ => throw new InvalidOperationException("nothing is started"),
            _ => true);
        var link = ClaudeLink.Build(ClaudeRoute.Terminal, "a\nb", _folder);

        await Assert.That(await launcher.OpenClaudeAsync(ClaudeRoute.Terminal, link)).IsTrue();
        await Assert.That(await launcher.OpenClaudeAsync(ClaudeRoute.Desktop, link)).IsFalse();
        await Assert.That(await launcher.OpenClaudeAsync(ClaudeRoute.Terminal, "claude-cli://open?q=a&repo=x")).IsFalse();

        await Assert.That(opened.Single().AbsoluteUri).IsEqualTo(link);
    }

    [Test]
    public async Task A_route_exists_when_its_scheme_is_registered()
    {
        var launcher = new EditorLauncher(
            new MemoryCheckoutFiles(), _ => Task.FromResult(true), () => false, _ => true, scheme => scheme == "claude-cli");

        await Assert.That(launcher.HasClaude(ClaudeRoute.Desktop)).IsFalse();
        await Assert.That(launcher.HasClaude(ClaudeRoute.Terminal)).IsTrue();
        await Assert.That(launcher.HasClaude(ClaudeRoute.VsCode)).IsFalse();
    }
}
