using System.Diagnostics;
using DevOpsDeck.App.Shared.Checkouts;

namespace DevOpsDeck.App.Tests.Shared.Checkouts;

/// <summary>Nothing here starts a program or opens a link: both are recorded.</summary>
public class EditorLauncherTests
{
    private static readonly string _program = Path.Combine(Path.GetTempPath(), "tools", "editor.exe");

    private sealed class Recording
    {
        public List<Uri> Links { get; } = [];

        public List<ProcessStartInfo> Starts { get; } = [];

        public EditorLauncher Launcher(bool vsCode = true)
        {
            var files = new MemoryCheckoutFiles();
            files.AddFile(_program, "");
            return new EditorLauncher(
                files,
                uri =>
                {
                    Links.Add(uri);
                    return Task.FromResult(true);
                },
                () => vsCode,
                info =>
                {
                    Starts.Add(info);
                    return true;
                });
        }
    }

    [Test]
    [Arguments("D:\\src\\orders-api\\a.cs", 42, "vscode://file/D:/src/orders-api/a.cs:42:1")]
    [Arguments("D:\\my src\\C#\\100%\\å ä ö.cs", null, "vscode://file/D:/my%20src/C%23/100%25/%C3%A5%20%C3%A4%20%C3%B6.cs")]
    [Arguments("D:\\src\\a?b&c=d.cs", 7, "vscode://file/D:/src/a%3Fb%26c%3Dd.cs:7:1")]
    [Arguments("/Users/alex/src/a b.cs", 3, "vscode://file/Users/alex/src/a%20b.cs:3:1")]
    public async Task The_vscode_link_is_exact(string path, int? line, string expected)
    {
        var link = VsCodeLink.Build(path, line);

        await Assert.That(link).IsEqualTo(expected);
        await Assert.That(VsCodeLink.IsOurs(link)).IsTrue();
        await Assert.That(new Uri(link).AbsoluteUri).IsEqualTo(expected);
    }

    [Test]
    [Arguments("vscode://ms-python.python/run?x=1")]
    [Arguments("vscode://file/D:/a.cs?windowId=_blank")]
    [Arguments("vscode://file/D:/a.cs#x")]
    [Arguments("vscode://user@file/D:/a.cs")]
    [Arguments("https://file/D:/a.cs")]
    [Arguments("vscode-insiders://file/D:/a.cs")]
    public async Task No_other_address_passes_the_check(string link)
    {
        await Assert.That(VsCodeLink.IsOurs(link)).IsFalse();
    }

    [Test]
    public async Task VsCode_gets_the_checked_link_and_nothing_is_started()
    {
        var recording = new Recording();

        var result = await recording.Launcher().OpenAsync(EditorChoice.Default, new EditorTarget("D:\\src\\a b.cs", "D:\\src", 5));

        await Assert.That(result.Started).IsTrue();
        await Assert.That(recording.Links.Single().AbsoluteUri).IsEqualTo("vscode://file/D:/src/a%20b.cs:5:1");
        await Assert.That(recording.Starts).IsEmpty();
    }

    [Test]
    public async Task Without_vscode_it_says_so()
    {
        var recording = new Recording();

        var result = await recording.Launcher(vsCode: false).OpenAsync(EditorChoice.Default, new EditorTarget("D:\\src\\a.cs", "D:\\src"));

        await Assert.That(result.Started).IsFalse();
        await Assert.That(result.Problem).Contains("VS Code was not found");
        await Assert.That(recording.Links).IsEmpty();
    }

    [Test]
    public async Task A_program_gets_each_argument_as_an_item_with_no_shell()
    {
        var recording = new Recording();
        var choice = new EditorChoice(EditorKind.Program, _program, ["-g", "{file}:{line}:{column}", "--folder={folder}"]);
        var file = Path.Combine(Path.GetTempPath(), "a \"b\" & {line}.cs");

        var result = await recording.Launcher().OpenAsync(choice, new EditorTarget(file, "D:\\src", 12, 3));

        await Assert.That(result.Started).IsTrue();
        var start = recording.Starts.Single();
        await Assert.That(start.UseShellExecute).IsFalse();
        await Assert.That(start.FileName).IsEqualTo(_program);
        await Assert.That(start.Arguments).IsEmpty();
        await Assert.That(string.Join('|', start.ArgumentList)).IsEqualTo($"-g|{file}:12:3|--folder=D:\\src");
    }

    [Test]
    public async Task No_arguments_is_the_file_and_a_folder_is_the_folder_alone()
    {
        var file = new EditorTarget("D:\\src\\a.cs", "D:\\src");
        var folder = new EditorTarget("D:\\src", "D:\\src");

        await Assert.That(string.Join('|', EditorProgram.Arguments(null, file))).IsEqualTo("D:\\src\\a.cs");
        await Assert.That(string.Join('|', EditorProgram.Arguments(["-g", "{file}:{line}"], folder))).IsEqualTo("D:\\src");
    }

    [Test]
    [Arguments("a.cmd")]
    [Arguments("a.bat")]
    [Arguments("a.BAT.")]
    [Arguments("a.ps1")]
    [Arguments("a.vbs")]
    [Arguments("a.lnk")]
    [Arguments("a.js")]
    [Arguments("cmd.exe")]
    [Arguments("pwsh.exe")]
    [Arguments("wscript.exe")]
    public async Task Scripts_and_shells_are_refused(string name)
    {
        var files = new MemoryCheckoutFiles();
        var program = Path.Combine(Path.GetTempPath(), "tools", name);
        files.AddFile(program, "");

        await Assert.That(EditorProgram.Problem(program, files)).IsNotNull();

        var recording = new Recording();
        var result = await recording.Launcher().OpenAsync(new EditorChoice(EditorKind.Program, program), new EditorTarget("D:\\a.cs", "D:\\"));
        await Assert.That(result.Started).IsFalse();
        await Assert.That(recording.Starts).IsEmpty();
    }

    [Test]
    public async Task A_program_needs_a_full_path_and_to_exist()
    {
        var files = new MemoryCheckoutFiles();

        await Assert.That(EditorProgram.Problem(null, files)).IsEqualTo("Choose the program.");
        await Assert.That(EditorProgram.Problem("editor.exe", files)).IsEqualTo("The program needs its full path.");
        await Assert.That(EditorProgram.Problem(_program, files)).IsEqualTo("The program was not found.");
    }

    [Test]
    public async Task The_fixture_launcher_only_records()
    {
        var launcher = new ConsoleEditorLauncher();

        var result = await launcher.OpenAsync(EditorChoice.Default, new EditorTarget("D:\\src\\a.cs", "D:\\src", 2));
        await launcher.OpenAsync(new EditorChoice(EditorKind.Program, _program, ["{file}"]), new EditorTarget("D:\\src\\a.cs", "D:\\src"));

        await Assert.That(result.Started).IsTrue();
        await Assert.That(string.Join('\n', launcher.Opened)).IsEqualTo($"would open vscode://file/D:/src/a.cs:2:1\nwould start {_program} [D:\\src\\a.cs]");
    }
}
