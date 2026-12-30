using System.Diagnostics;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.AzureCli;

/// <summary>
/// Finding and running the Azure CLI, always with an invented one in a folder of the test's own: the folders of the computer
/// are never looked in, so the real one is never started.
/// </summary>
public class InstalledAzureCliTests
{
    private const string Token = """{ "accessToken": "eyJ0.fake", "expires_on": 1798535100, "tenant": "0a1b2c3d-0000-4000-8000-0000000000aa" }""";

    private static readonly Guid _tenant = Guid.Parse("0a1b2c3d-0000-4000-8000-0000000000aa");
    private static readonly AdoOrganization _organization = AdoOrganization.Parse("https://dev.azure.com/sample-org");
    private static readonly TimeSpan _long = TimeSpan.FromHours(1);

    [Test]
    public async Task It_is_asked_for_a_token_and_for_nothing_else()
    {
        using var az = new InventedAz("""@echo %*> "%~dp0args.txt" """, """echo "$*" > "$here/args.txt" """, Token);

        var with = await az.AskAsync(_tenant);
        await Assert.That(((AzureCliToken)with.Value!).Value).IsEqualTo("eyJ0.fake");
        await Assert.That(az.Read("args.txt")).IsEqualTo(
            "account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --output json --only-show-errors --tenant 0a1b2c3d-0000-4000-8000-0000000000aa");

        await az.AskAsync(null);
        await Assert.That(az.Read("args.txt")).IsEqualTo("account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --output json --only-show-errors");
    }

    [Test]
    public async Task It_has_no_window_no_input_and_does_not_work_in_the_apps_folder()
    {
        using var az = new InventedAz("""
            @cd > "%~dp0where.txt"
            @set answer=nothing
            @set /p answer=
            @echo %answer%> "%~dp0answer.txt"
            """, """
            pwd > "$here/where.txt"
            read answer || answer=nothing
            echo "$answer" > "$here/answer.txt"
            """, Token);

        // Without the end of its input it would wait for an answer until the limit.
        await Assert.That((await az.AskAsync(null, Wait.Limit)).Value).IsTypeOf<AzureCliToken>();

        await Assert.That(az.Read("answer.txt")).IsEqualTo("nothing");
        await Assert.That(az.Read("where.txt")).IsEqualTo(OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.System) : "/", StringComparison.OrdinalIgnoreCase);
        var start = InstalledAzureCli.StartOf(az.Path, null);
        await Assert.That(start.CreateNoWindow && start.RedirectStandardInput && !start.UseShellExecute).IsTrue();
        await Assert.That(Path.IsPathFullyQualified(start.FileName)).IsTrue();
    }

    [Test]
    public async Task Signing_in_opens_a_window_and_waits_until_it_has_closed()
    {
        using var az = new InventedAz("""@echo %*> "%~dp0args.txt" """, """echo "$*" > "$here/args.txt" """);
        var cli = new InstalledAzureCli(() => az.Path, _long, ProcessWindowStyle.Hidden);
        cli.Allow();
        if (!OperatingSystem.IsWindows())
        {
            // Terminal is not opened by a test: only the script is looked at.
            await Assert.That(InstalledAzureCli.ScriptOf("/it's/az", new AzureCliLogin(null))).IsEqualTo("#!/bin/sh\nrm -f \"$0\"\nexec '/it'\\''s/az' login --allow-no-subscriptions\n");
            return;
        }

        await Assert.That(await cli.SignInAsync(new AzureCliLogin(_tenant), CancellationToken.None)).IsEqualTo(AzureCliWindow.Closed);
        await Assert.That(az.Read("args.txt")).IsEqualTo("login --allow-no-subscriptions --tenant 0a1b2c3d-0000-4000-8000-0000000000aa");

        await cli.SignInAsync(new AzureCliLogin(null), CancellationToken.None);
        await Assert.That(az.Read("args.txt")).IsEqualTo("login --allow-no-subscriptions");

        var start = InstalledAzureCli.WindowOf(az.Path, new AzureCliLogin(null));
        await Assert.That(start.UseShellExecute && !start.RedirectStandardOutput && start.WindowStyle == ProcessWindowStyle.Normal).IsTrue();
        await Assert.That(Path.IsPathFullyQualified(start.FileName)).IsTrue();
    }

    [Test]
    [Arguments(0, true)]
    [Arguments(1, false)]
    public async Task A_script_that_could_not_be_handed_over_is_not_left_behind(int exitCode, bool isOpened)
    {
        using var opener = new InventedAz($"@exit /b {exitCode}", $"exit {exitCode}");
        opener.Write("sign-in.command", "");
        var start = new ProcessStartInfo(opener.Path) { UseShellExecute = false, CreateNoWindow = true };

        await Assert.That(await InstalledAzureCli.HandOverAsync(start, opener.File("sign-in.command"), _long, CancellationToken.None)).IsEqualTo(isOpened);

        // One that was handed over removes itself.
        await Assert.That(File.Exists(opener.File("sign-in.command"))).IsEqualTo(isOpened);
    }

    [Test]
    public async Task No_longer_waiting_for_the_window_leaves_it_open()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var az = new InventedAz("""
            @echo open> "%~dp0open.txt"
            :again
            @ping -n 2 127.0.0.1 >nul
            @if not exist "%~dp0stop.txt" goto again
            @echo done> "%~dp0done.txt"
            """, "");
        var cli = new InstalledAzureCli(() => az.Path, _long, ProcessWindowStyle.Hidden);
        cli.Allow();
        using var stop = new CancellationTokenSource();
        var waiting = cli.SignInAsync(new AzureCliLogin(null), stop.Token);
        await Wait.UntilAsync(() => File.Exists(az.File("open.txt")));

        await stop.CancelAsync();
        await Assert.That(() => waiting).Throws<OperationCanceledException>();

        az.Write("stop.txt", "");
        await Wait.UntilAsync(() => File.Exists(az.File("done.txt")));
    }

    [Test]
    public async Task Without_an_azure_cli_no_window_opens()
    {
        var cli = new InstalledAzureCli(() => null, _long, ProcessWindowStyle.Hidden);
        cli.Allow();

        await Assert.That(await cli.SignInAsync(new AzureCliLogin(null), CancellationToken.None)).IsEqualTo(AzureCliWindow.NotOpened);
    }

    [Test]
    public async Task What_it_says_when_it_fails_is_read_and_goes_no_further()
    {
        using var az = new InventedAz("@echo zz-its-own-words-zz run 'az login' 1>&2\r\n@exit /b 1", "echo zz-its-own-words-zz run 'az login' >&2; exit 1");

        var answer = await az.AskAsync(_tenant);

        await Assert.That(answer.Value).IsEqualTo(new AzureCliProblem.NotSignedIn(null));
    }

    [Test]
    public async Task An_answer_without_end_is_read_to_a_limit()
    {
        // Cut at the limit it is a whole answer still: only the limit tells that there was more.
        using var az = new InventedAz("", "", Token.PadRight(200_000));
        using var under = new InventedAz("", "", Token.PadRight(60_000));

        await Assert.That((await az.AskAsync(null)).Value).IsEqualTo(new AzureCliProblem.NotUnderstood());
        await Assert.That((await under.AskAsync(null)).Value).IsTypeOf<AzureCliToken>();
    }

    [Test]
    public async Task A_program_it_leaves_behind_with_its_output_open_is_not_waited_for()
    {
        // It goes on until the test says stop, so waiting for it would end at the limit.
        using var az = new InventedAz(
            """@start "" /b cmd /d /c call "%~dp0left.cmd" """, """(while [ ! -f "$here/stop.txt" ]; do sleep 1; done) &""", Token);
        az.Write("left.cmd", "@echo off\r\n:again\r\nif exist \"%~dp0stop.txt\" exit\r\nping -n 2 127.0.0.1 >nul\r\ngoto again\r\n");
        try
        {
            await Assert.That((await az.AskAsync(null, Wait.Limit)).Value).IsTypeOf<AzureCliToken>();
        }
        finally
        {
            az.Write("stop.txt", "");
        }
    }

    [Test]
    public async Task What_comes_after_the_end_is_not_kept()
    {
        var pipe = new System.IO.Pipelines.Pipe();
        var text = new AzureCliText(100);
        var reading = text.ReadAsync(pipe.Reader.AsStream());
        await pipe.Writer.WriteAsync("first"u8.ToArray());
        await Wait.UntilAsync(() => text.Bytes.Length == 5);

        text.End();
        await Assert.That(text.Bytes.Length).IsEqualTo(0);
        await pipe.Writer.WriteAsync("eyJ0.late"u8.ToArray());
        await reading.WaitAsync(Wait.Limit);

        await Assert.That(text.Bytes.Length).IsEqualTo(0);
    }

    [Test]
    public async Task One_that_takes_too_long_is_ended_with_what_it_started()
    {
        using var az = InventedAz.ThatHangs();

        await Assert.That((await az.AskAsync(null, TimeSpan.FromSeconds(1))).Value).IsEqualTo(new AzureCliProblem.TookTooLong());

        await Wait.UntilAsync(az.HasLetGo);
    }

    [Test]
    public async Task One_nobody_waits_for_any_more_is_ended_with_what_it_started()
    {
        using var az = InventedAz.ThatHangs();
        using var stop = new CancellationTokenSource();
        var asking = az.AskAsync(null, cancellationToken: stop.Token);
        await Wait.UntilAsync(() => File.Exists(az.File("held.txt")));

        await stop.CancelAsync();

        await Assert.That(() => asking).Throws<OperationCanceledException>();
        await Wait.UntilAsync(az.HasLetGo);
    }

    [Test]
    public async Task It_is_not_looked_for_before_the_window_is_up()
    {
        var looked = 0;
        var cli = new InstalledAzureCli(
            () =>
            {
                looked++;
                return null;
            },
            _long);

        var asking = cli.AskAsync(_organization, null, CancellationToken.None);
        await Assert.That(asking.IsCompleted).IsFalse();
        await Assert.That(looked).IsEqualTo(0);

        cli.Allow();
        await Assert.That((await asking).Value).IsEqualTo(new AzureCliProblem.NotInstalled());
        await Assert.That(looked).IsEqualTo(1);
    }

    [Test]
    public async Task It_is_found_only_in_whole_folders_and_the_first_wins()
    {
        using var az = new InventedAz("", "");
        using var other = new InventedAz("", "");
        var folder = Path.GetDirectoryName(az.Path)!;

        await Assert.That(new AzureCliFinder([az.File("no-such-folder"), $"\"{folder}\"", Path.GetDirectoryName(other.Path)!]).Find()).IsEqualTo(az.Path);
        await Assert.That(new AzureCliFinder([az.File("no-such-folder")]).Find()).IsNull();
    }

    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments(".")]
    [Arguments("tools")]
    [Arguments(@"tools\cli")]
    [Arguments(@"\\server\share")]
    [Arguments("//server/share")]
    [Arguments(@"\/server\share")]
    [Arguments(@"/\server\share")]
    [Arguments(@"\\?\UNC\server\share")]
    [Arguments("\"//server/share\"")]
    public async Task A_folder_that_is_not_a_whole_one_of_this_computer_is_not_even_looked_in(string folder)
    {
        List<string> looked = [];
        var finder = new AzureCliFinder([folder], path =>
        {
            looked.Add(path);
            return true;
        });

        await Assert.That(finder.Find()).IsNull();
        await Assert.That(looked).IsEmpty();
    }

    [Test]
    [Arguments(DriveType.Network, false)]
    [Arguments(DriveType.Fixed, true)]
    public async Task A_mapped_network_drive_is_left_out(DriveType drive, bool isFound)
    {
        var folder = OperatingSystem.IsWindows() ? @"Z:\cli" : "/cli";

        var found = new AzureCliFinder([folder], _ => true, _ => drive).Find();

        await Assert.That(found is not null).IsEqualTo(isFound || !OperatingSystem.IsWindows());
    }

    [Test]
    public async Task A_folder_that_does_not_answer_is_not_waited_for_for_ever()
    {
        using var never = new ManualResetEventSlim();
        var cli = new InstalledAzureCli(
            () =>
            {
                never.Wait();
                return null;
            },
            TimeSpan.FromMilliseconds(50));
        cli.Allow();

        await Assert.That((await cli.AskAsync(_organization, null, CancellationToken.None)).Value).IsEqualTo(new AzureCliProblem.TookTooLong());
        never.Set();
    }

    [Test]
    [Arguments("100% sure")]
    [Arguments("a^b")]
    [Arguments("a!b")]
    public async Task A_folder_whose_name_means_something_to_the_shell_is_left_out(string name)
    {
        using var az = new InventedAz("", "", folder: name);

        await Assert.That(new AzureCliFinder([Path.GetDirectoryName(az.Path)!]).Find()).IsEqualTo(OperatingSystem.IsWindows() ? null : az.Path);
    }

    [Test]
    [Arguments("a & b (x86)")]
    [Arguments("a 'b', c=d;e")]
    public async Task It_runs_from_a_folder_with_an_unusual_name(string name)
    {
        using var az = new InventedAz("", "", Token, name);

        await Assert.That((await az.AskAsync(null)).Value).IsTypeOf<AzureCliToken>();
    }

    // An az of the test's own: the lines given, then what it prints.
    private sealed class InventedAz : IDisposable
    {
        private readonly TempFolder _root = new();
        private readonly string _folder;

        public InventedAz(string windows, string others, string prints = "", string folder = "cli")
        {
            _folder = _root.File(folder);
            Directory.CreateDirectory(_folder);
            Path = File(OperatingSystem.IsWindows() ? "az.cmd" : "az");
            Write("prints.txt", prints);
            Write(
                System.IO.Path.GetFileName(Path),
                OperatingSystem.IsWindows()
                    ? $"{windows.ReplaceLineEndings("\r\n")}\r\n@type \"%~dp0prints.txt\"\r\n"
                    : $"#!/bin/sh\nhere=$(dirname \"$0\")\n{others.ReplaceLineEndings("\n")}\ncat \"$here/prints.txt\"\n");
            if (!OperatingSystem.IsWindows())
            {
                System.IO.File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        public string Path { get; }

        // It waits for a program of its own, which keeps a file open.
        public static InventedAz ThatHangs() => new("""@ping -n 600 127.0.0.1 > "%~dp0held.txt" """, """sleep 600 > "$here/held.txt" """);

        public string File(string name) => System.IO.Path.Combine(_folder, name);

        public string Read(string name) => System.IO.File.ReadAllText(File(name)).Trim();

        public void Write(string name, string text) => System.IO.File.WriteAllText(File(name), text);

        // Whether the programs it started have ended, by a file they keep open. Checked on Windows only: elsewhere an open file
        // can be opened again, so there these tests say nothing about the process tree.
        public bool HasLetGo()
        {
            if (!OperatingSystem.IsWindows())
            {
                return true;
            }

            try
            {
                using var held = new FileStream(File("held.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        public async Task<AzureCliAnswer> AskAsync(Guid? tenant, TimeSpan? limit = null, CancellationToken cancellationToken = default)
        {
            var cli = new InstalledAzureCli(() => Path, limit ?? _long);
            cli.Allow();
            return await cli.AskAsync(_organization, tenant, cancellationToken);
        }

        public void Dispose() => _root.Dispose();
    }
}
