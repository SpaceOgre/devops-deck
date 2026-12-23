using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Shared.Design;

public class FileTypeTests
{
    // The tones of the change marks M, A, D and R.
    private static readonly string[] _marks = ["Running", "Succeeded", "Failed", "Waiting"];

    [Test]
    [Arguments("Program.cs", FileKind.CSharp)]
    [Arguments("Lib.fs", FileKind.CSharp)]
    [Arguments("Module.vb", FileKind.CSharp)]
    [Arguments("y.razor.cs", FileKind.CSharp)]
    [Arguments("app.ts", FileKind.TypeScript)]
    [Arguments("Page.TSX", FileKind.TypeScript)]
    [Arguments("app.js", FileKind.TypeScript)]
    [Arguments("app.jsx", FileKind.TypeScript)]
    [Arguments("App.vue", FileKind.TypeScript)]
    [Arguments("MainWindow.axaml", FileKind.Markup)]
    [Arguments("Page.XAML", FileKind.Markup)]
    [Arguments("index.html", FileKind.Markup)]
    [Arguments("Index.cshtml", FileKind.Markup)]
    [Arguments("Index.razor", FileKind.Markup)]
    [Arguments("site.css", FileKind.Style)]
    [Arguments("site.scss", FileKind.Style)]
    [Arguments("site.less", FileKind.Style)]
    [Arguments("app.json", FileKind.Config)]
    [Arguments("x.schema.json", FileKind.Config)]
    [Arguments("ci.yaml", FileKind.Config)]
    [Arguments("ci.yml", FileKind.Config)]
    [Arguments("data.xml", FileKind.Config)]
    [Arguments("app.config", FileKind.Config)]
    [Arguments("x.toml", FileKind.Config)]
    [Arguments("x.ini", FileKind.Config)]
    [Arguments(".editorconfig", FileKind.Config)]
    [Arguments(".gitignore", FileKind.Config)]
    [Arguments("Texts.resx", FileKind.Config)]
    [Arguments("App.csproj", FileKind.Project)]
    [Arguments("App.fsproj", FileKind.Project)]
    [Arguments("App.vbproj", FileKind.Project)]
    [Arguments("Directory.Build.props", FileKind.Project)]
    [Arguments("Directory.Build.targets", FileKind.Project)]
    [Arguments("App.sln", FileKind.Project)]
    [Arguments("App.slnx", FileKind.Project)]
    [Arguments("package.json", FileKind.Project)]
    [Arguments("Global.JSON", FileKind.Project)]
    [Arguments("NuGet.config", FileKind.Project)]
    [Arguments("nuget.CONFIG", FileKind.Project)]
    [Arguments("schema.sql", FileKind.Sql)]
    [Arguments("build.ps1", FileKind.Script)]
    [Arguments("build.sh", FileKind.Script)]
    [Arguments("build.cmd", FileKind.Script)]
    [Arguments("build.bat", FileKind.Script)]
    [Arguments("Dockerfile", FileKind.Script)]
    [Arguments("dockerfile", FileKind.Script)]
    [Arguments("main.tf", FileKind.Script)]
    [Arguments("main.bicep", FileKind.Script)]
    [Arguments("README.md", FileKind.Text)]
    [Arguments("notes.txt", FileKind.Text)]
    [Arguments("index.rst", FileKind.Text)]
    [Arguments("guide.adoc", FileKind.Text)]
    [Arguments("logo.PNG", FileKind.Image)]
    [Arguments("a.jpg", FileKind.Image)]
    [Arguments("a.jpeg", FileKind.Image)]
    [Arguments("a.gif", FileKind.Image)]
    [Arguments("a.svg", FileKind.Image)]
    [Arguments("a.webp", FileKind.Image)]
    [Arguments("a.ico", FileKind.Image)]
    [Arguments("a.avif", FileKind.Image)]
    [Arguments("a.bmp", FileKind.Image)]
    [Arguments("x.py", FileKind.Code)]
    [Arguments("x.java", FileKind.Code)]
    [Arguments("x.go", FileKind.Code)]
    [Arguments("x.rs", FileKind.Code)]
    [Arguments("x.c", FileKind.Code)]
    [Arguments("x.cpp", FileKind.Code)]
    [Arguments("x.h", FileKind.Code)]
    [Arguments("Main.kt", FileKind.Code)]
    [Arguments("App.swift", FileKind.Code)]
    [Arguments("tool.rb", FileKind.Code)]
    [Arguments("index.php", FileKind.Code)]
    [Arguments("api.proto", FileKind.Code)]
    [Arguments("LICENSE", FileKind.Other)]
    [Arguments("data.bin", FileKind.Other)]
    [Arguments(".env", FileKind.Other)]
    [Arguments("trailing.", FileKind.Other)]
    [Arguments("", FileKind.Other)]
    public async Task A_name_gets_its_kind(string name, FileKind kind)
    {
        await Assert.That(FileType.Of(name).Kind).IsEqualTo(kind);
    }

    [Test]
    public async Task Every_kind_has_words_an_icon_and_a_colour_of_its_own()
    {
        var types = FileType.All;

        await Assert.That(types.Select(t => t.Kind)).IsEquivalentTo(Enum.GetValues<FileKind>());
        await Assert.That(types.All(t => FileType.For(t.Kind) == t)).IsTrue();
        await Assert.That(types.All(t => t.Name.Length > 0)).IsTrue();
        await Assert.That(types.Select(t => t.Icon).Distinct().Count()).IsEqualTo(types.Count);
        // Every kind's colour is its own but other program code's, which takes the neutral one on purpose.
        await Assert.That(types.Where(t => t.Kind != FileKind.Code).Select(t => t.Token).Distinct().Count()).IsEqualTo(types.Count - 1);
        await Assert.That(FileType.For(FileKind.Code).Token).IsEqualTo(FileType.For(FileKind.Other).Token);
    }

    // The change marks (M, A, D, R) stay the strongest mark on a row: no file colour is one of theirs.
    [Test]
    [Arguments("Dark")]
    [Arguments("Light")]
    public async Task No_file_colour_is_a_change_marks_colour(string theme)
    {
        var colours = TokenContrastTests.LoadColours(theme);
        var marks = _marks.Select(s => colours[$"Status.{s}.Foreground"]);
        var kinds = FileType.All.Select(t => colours[t.Token]).Distinct().ToList();

        await Assert.That(kinds.Intersect(marks, StringComparer.OrdinalIgnoreCase)).IsEmpty();
        await Assert.That(kinds.Count).IsEqualTo(11);
    }
}
