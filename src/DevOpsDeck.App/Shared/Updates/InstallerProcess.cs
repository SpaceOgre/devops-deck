using System.ComponentModel;
using System.Diagnostics;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The new version's exe as the installer, started while the app still runs: the app closes only after the installer has said
/// that it is ready, and the installer does something only after the app's word. Its input ends when the app's process does.
/// </summary>
/// <param name="input">Where the app's word goes.</param>
/// <param name="process">The process, or null in a test.</param>
internal sealed class InstallerProcess(TextWriter input, Process? process = null)
{
    /// <summary>Only the app starts itself with it. By hand it does nothing: it waits for the app's word.</summary>
    public const string Argument = "--install-update";

    /// <summary>What the installer says once it has found its work.</summary>
    public const string Ready = "ready";

    /// <summary>The app's word, as the last thing it does.</summary>
    public const string Go = "go";

    /// <summary>How long it may take to be ready: a scanner reads all of a new program at its first start.</summary>
    public static readonly TimeSpan ReadyLimit = TimeSpan.FromMinutes(1);

    // Its input would end with this object, before the process does.
    private static InstallerProcess? _wentOn;

    /// <summary>Starts version <paramref name="to"/>'s exe from its folder in <paramref name="program"/>; null when it did not get ready.</summary>
    public static Task<InstallerProcess?> StartAsync(string program, string to, CancellationToken cancellationToken) =>
        StartAsync(program, to, ReadyLimit, cancellationToken);

    /// <summary>The same, with a limit of its own.</summary>
    internal static async Task<InstallerProcess?> StartAsync(string program, string to, TimeSpan readyLimit, CancellationToken cancellationToken)
    {
        Process? process = null;
        try
        {
            process = Process.Start(new ProcessStartInfo(Path.Combine(program, AppFiles.FolderOf(to), AppFiles.Exe), [Argument])
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                WorkingDirectory = program,
            })!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(readyLimit);
            if (await process.StandardOutput.ReadLineAsync(limit.Token) == Ready)
            {
                return new InstallerProcess(process.StandardInput, process);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            // Not there, blocked, or silent.
        }

        End(process);
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    /// <summary>It goes to work once this process is gone. False when it is no longer there.</summary>
    /// <param name="messages">What this start was asked for (<c>Shell/InstanceMessage</c>), for the version that stays.</param>
    public bool LetGo(IReadOnlyList<string>? messages = null)
    {
        try
        {
            if (process?.HasExited == true)
            {
                return false;
            }

            input.WriteLine(Go);
            foreach (var message in messages ?? [])
            {
                input.WriteLine(message);
            }

            input.Flush();
            _wentOn = this;
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>It ends without having done anything.</summary>
    public void Cancel()
    {
        try
        {
            input.Dispose();
        }
        catch (IOException)
        {
            // It is gone already.
        }

        End(process);
    }

    private static void End(Process? process)
    {
        try
        {
            process?.Kill();
            process?.WaitForExit();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // It ended by itself.
        }

        process?.Dispose();
    }
}
