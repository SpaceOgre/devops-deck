using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>
/// Code colours without a view: which fence names get colours, how TextMate scopes map to our few kinds, and what the
/// tokenizer keeps (whole lines, state across lines, the cap).
/// </summary>
public class CodeTokenizerTests
{
    // For every test here: the first use of a grammar compiles its expressions, which took more than the app's 5 s on a
    // machine busy with other builds and turned the line plain. What the grammar produces is checked in full; the app's
    // limit is unchanged (The_app_keeps_its_five_second_line_limit).
    private static readonly TimeSpan _generousLineTimeLimit = TimeSpan.FromMinutes(2);

    [Test]
    [Arguments("cs", "csharp")]
    [Arguments("csharp", "csharp")]
    [Arguments("C#", "csharp")]
    [Arguments("CS", "csharp")]
    [Arguments("ts", "typescript")]
    [Arguments("typescript", "typescript")]
    [Arguments("tsx", "typescriptreact")]
    [Arguments("js", "javascript")]
    [Arguments("javascript", "javascript")]
    [Arguments("jsx", "javascriptreact")]
    [Arguments("json", "json")]
    [Arguments("yaml", "yaml")]
    [Arguments("yml", "yaml")]
    [Arguments("xml", "xml")]
    [Arguments("html", "html")]
    [Arguments("sql", "sql")]
    [Arguments("bash", "shellscript")]
    [Arguments("sh", "shellscript")]
    [Arguments("powershell", "powershell")]
    [Arguments("ps1", "powershell")]
    [Arguments("pwsh", "powershell")]
    [Arguments("diff", "diff")]
    [Arguments("dockerfile", "dockerfile")]
    [Arguments("Docker", "dockerfile")]
    public async Task Fence_names_and_aliases_map_to_a_grammar(string name, string id)
    {
        await Assert.That(CodeLanguages.IdOf(name)).IsEqualTo(id);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("  ")]
    [Arguments("ini")]
    [Arguments("python")]
    [Arguments("text")]
    [Arguments("c")]
    public async Task No_name_or_another_language_gets_no_colours(string? name)
    {
        await Assert.That(CodeLanguages.IdOf(name)).IsNull();
    }

    [Test]
    [Arguments("Dockerfile", "dockerfile")]
    [Arguments("build/export/DOCKERFILE", "dockerfile")]
    [Arguments("Containerfile", "dockerfile")]
    [Arguments("containerfile", "dockerfile")]
    [Arguments("Dockerfile.prod", "dockerfile")]
    [Arguments("docker/dockerfile.Release-Arm64", "dockerfile")]
    [Arguments("api.Dockerfile", "dockerfile")]
    [Arguments("Dockerfile.cs", "csharp")]
    [Arguments("Dockerfile.sh", "shellscript")]
    [Arguments("Dockerfile.yml", "yaml")]
    [Arguments("Dockerfile.md", null)]
    [Arguments("Dockerfile.txt", null)]
    [Arguments("Dockerfile.py", null)]
    [Arguments("Dockerfile.", null)]
    [Arguments("Dockerfiles", null)]
    [Arguments("MyDockerfile", null)]
    [Arguments("compose.docker", null)]
    [Arguments("Makefile", null)]
    [Arguments("Dockerfile.dockerignore", null)]
    [Arguments("docker/Dockerfile.patch", null)]
    public async Task A_file_s_language_goes_by_its_extension_and_a_Dockerfile_by_its_name(string path, string? id)
    {
        await Assert.That(CodeLanguages.IdOfPath(path)).IsEqualTo(id);
    }

    [Test]
    [Arguments("source.cs,keyword.control.cs", SyntaxKind.Keyword)]
    [Arguments("source.cs,storage.modifier.cs", SyntaxKind.Keyword)]
    [Arguments("source.json,string.quoted.double.json", SyntaxKind.StringLiteral)]
    [Arguments("source.json,string.quoted.double.json,punctuation.definition.string.begin.json", SyntaxKind.StringLiteral)]
    [Arguments("source.json,meta.structure.dictionary.json,support.type.property-name.json", SyntaxKind.Function)]
    [Arguments("source.cs,comment.block.cs,punctuation.definition.comment.cs", SyntaxKind.Comment)]
    [Arguments("source.cs,constant.numeric.decimal.cs", SyntaxKind.Number)]
    [Arguments("source.ts,entity.name.type.ts", SyntaxKind.Type)]
    [Arguments("source.ts,meta.function-call.ts,entity.name.function.ts", SyntaxKind.Function)]
    [Arguments("source.cs,keyword.operator.assignment.cs", SyntaxKind.Punctuation)]
    [Arguments("source.ts,keyword.operator.new.ts", SyntaxKind.Keyword)]
    [Arguments("source.yaml,entity.name.tag.yaml", SyntaxKind.Function)]
    [Arguments("text.xml,meta.tag.xml,entity.name.tag.localname.xml", SyntaxKind.Keyword)]
    [Arguments("source.diff,markup.inserted.diff,punctuation.definition.inserted.diff", SyntaxKind.Added)]
    [Arguments("source.diff,markup.deleted.diff", SyntaxKind.Removed)]
    [Arguments("source.powershell,variable.other.readwrite.powershell,punctuation.definition.variable.powershell", SyntaxKind.Plain)]
    [Arguments("source.cs,keywords-not-a-scope.cs", SyntaxKind.Plain)]
    [Arguments("source.cs", SyntaxKind.Plain)]
    public async Task Scopes_map_to_a_few_kinds(string scopes, SyntaxKind kind)
    {
        await Assert.That(SyntaxScopes.KindOf(scopes.Split(','))).IsEqualTo(kind);
    }

    [Test]
    [Arguments("cs", "public sealed class Retry { }", SyntaxKind.Keyword)]
    [Arguments("ts", "const attempts: number = 5;", SyntaxKind.Number)]
    [Arguments("tsx", "const a = <Badge count={2} />;", SyntaxKind.Keyword)]
    [Arguments("js", "function retry() { return 'done'; }", SyntaxKind.StringLiteral)]
    [Arguments("jsx", "const a = <span>{count}</span>;", SyntaxKind.Keyword)]
    [Arguments("json", "{ \"maxAttempts\": 5 }", SyntaxKind.Function)]
    [Arguments("yml", "maxAttempts: 5 # retries", SyntaxKind.Comment)]
    [Arguments("xml", "<Retry Count=\"5\" />", SyntaxKind.Keyword)]
    [Arguments("html", "<a href=\"https://example.com\">x</a>", SyntaxKind.Function)]
    [Arguments("sql", "SELECT Id FROM Exports WHERE Id = 5", SyntaxKind.Keyword)]
    [Arguments("bash", "echo \"retry\" # once", SyntaxKind.Comment)]
    [Arguments("pwsh", "Get-ChildItem -Filter '*.log'", SyntaxKind.StringLiteral)]
    [Arguments("diff", "+    MaxRetryAttempts = 5,", SyntaxKind.Added)]
    [Arguments("dockerfile", "FROM alpine AS build", SyntaxKind.Keyword)]
    [Arguments("docker", "# one stage", SyntaxKind.Comment)]
    public async Task Every_language_gets_colours(string name, string line, SyntaxKind expected)
    {
        var tokenizer = new CodeTokenizer(_generousLineTimeLimit);
        var language = CodeLanguages.IdOf(name)!;

        var tokenised = tokenizer.Tokenize(language, [line]);
        var found = tokenizer.Find(language, null, line);

        await Assert.That(tokenised).IsTrue();
        await Assert.That(found).IsNotNull();
        await Assert.That(found!.Tokens.Select(t => t.Kind)).Contains(expected);
        await Assert.That(found.Tokens.Sum(t => t.Length)).IsEqualTo(line.Length);
    }

    [Test]
    public async Task The_app_keeps_its_five_second_line_limit() =>
        await Assert.That(CodeTokenizer.LineTimeLimit).IsEqualTo(TimeSpan.FromSeconds(5));

    [Test]
    public async Task A_line_goes_on_from_the_state_the_line_before_ended_in()
    {
        var tokenizer = new CodeTokenizer(_generousLineTimeLimit);
        string[] lines = ["/* a comment", "   that goes on */ var x = 1;"];

        tokenizer.Tokenize("csharp", lines);
        var first = tokenizer.Find("csharp", null, lines[0]);
        var second = tokenizer.Find("csharp", first, lines[1]);
        var alone = tokenizer.Find("csharp", null, lines[1]);

        await Assert.That(second).IsNotNull();
        await Assert.That(second!.Tokens[0].Kind).IsEqualTo(SyntaxKind.Comment);
        await Assert.That(second.Tokens.Select(t => t.Kind)).Contains(SyntaxKind.Keyword);
        // The second line is kept after the first only: found from another state, it was never tokenised.
        await Assert.That(alone).IsNull();
    }

    [Test]
    public async Task A_block_over_the_line_cap_is_not_tokenised()
    {
        var tokenizer = new CodeTokenizer(_generousLineTimeLimit);
        var lines = Enumerable.Repeat("var x = 1;", CodeTokenizer.MaxLines + 1).ToList();

        var tokenised = tokenizer.Tokenize("csharp", lines);

        await Assert.That(tokenised).IsFalse();
        await Assert.That(tokenizer.Find("csharp", null, lines[0])).IsNull();
        await Assert.That(CodeTokenizer.IsWithinCap(lines.Take(CodeTokenizer.MaxLines).ToList())).IsTrue();
    }

    [Test]
    public async Task A_block_over_the_character_cap_is_not_tokenised()
    {
        var tokenizer = new CodeTokenizer(_generousLineTimeLimit);
        var line = new string('x', 400);
        var lines = Enumerable.Repeat(line, (CodeTokenizer.MaxChars / 400) + 1).ToList();

        await Assert.That(CodeTokenizer.IsWithinCap(lines)).IsFalse();
        await Assert.That(tokenizer.Tokenize("csharp", lines)).IsFalse();
    }

    [Test]
    public async Task A_line_over_the_length_cap_stays_plain_and_the_next_goes_on()
    {
        var tokenizer = new CodeTokenizer(_generousLineTimeLimit);
        var tooLong = "var s = \"" + new string('x', CodeTokenizer.MaxLineLength) + "\";";
        string[] lines = [tooLong, "var y = 2;"];

        tokenizer.Tokenize("csharp", lines);
        var first = tokenizer.Find("csharp", null, tooLong);
        var second = tokenizer.Find("csharp", first, lines[1]);

        await Assert.That(first!.Tokens).IsEquivalentTo([new SyntaxToken(tooLong.Length, SyntaxKind.Plain)]);
        await Assert.That(second!.Tokens.Select(t => t.Kind)).Contains(SyntaxKind.Keyword);
    }

    [Test]
    public async Task Lines_already_kept_are_not_tokenised_again()
    {
        var tokenizer = new CodeTokenizer(_generousLineTimeLimit);
        string[] lines = ["var x = 1;", "var y = 2;"];

        var first = tokenizer.Tokenize("csharp", lines);
        var chars = tokenizer.CachedChars;
        var line = tokenizer.Find("csharp", null, lines[0]);
        var again = tokenizer.Tokenize("csharp", lines);

        await Assert.That(first).IsTrue();
        await Assert.That(again).IsTrue();
        await Assert.That(tokenizer.CachedChars).IsEqualTo(chars);
        await Assert.That(tokenizer.Find("csharp", null, lines[0])).IsSameReferenceAs(line);
    }

    [Test]
    public async Task Runs_join_tokens_of_one_kind_across_line_ends()
    {
        IReadOnlyList<SyntaxToken>[] lines =
        [
            [new(3, SyntaxKind.Keyword), new(1, SyntaxKind.Plain), new(4, SyntaxKind.Comment)],
            [new(5, SyntaxKind.Comment)],
            [],
            [new(2, SyntaxKind.Comment), new(1, SyntaxKind.Plain)],
        ];

        await Assert.That(CodeTokenizer.RunsOf(lines)).IsEqualTo(4);
    }

    [Test]
    public async Task A_block_whose_colours_take_too_many_runs_is_not_kept()
    {
        var tokenizer = new CodeTokenizer(_generousLineTimeLimit);
        var lines = Enumerable.Range(0, 300).Select(i => $"var r{i} = Run(\"job\", {i}); // try").ToList();

        var kept = tokenizer.Tokenize("csharp", lines, CodeColours.MaxRuns);
        var comments = Enumerable.Range(0, 1_000).Select(i => $"// line {i}").ToList();
        var commentsKept = tokenizer.Tokenize("csharp", comments, CodeColours.MaxRuns);

        await Assert.That(kept).IsFalse();
        await Assert.That(tokenizer.Find("csharp", null, lines[0])).IsNull();
        // Long but of one colour: few runs, so coloured.
        await Assert.That(commentsKept).IsTrue();
    }
}
