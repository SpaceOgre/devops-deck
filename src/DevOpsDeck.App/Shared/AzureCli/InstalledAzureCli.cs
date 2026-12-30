using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>
/// Runs the Azure CLI of this computer: <c>az account get-access-token</c>, and <c>az login</c> in a window of its own when the
/// person presses for it (<see cref="SignInAsync"/>). It installs nothing. Its arguments are constants and a tenant id written
/// from a <see cref="Guid"/>, since on Windows it is a script that goes through <c>cmd.exe</c>. For a token: no window, no
/// input, a limit on what is read and on the time, and its processes are ended when the time is up or nobody waits for them
/// any more. What it wrote is read once and thrown away.
/// </summary>
/// <param name="find">Where it is, asked before every run: it may be installed while the app is open.</param>
/// <param name="limit">How long it may take.</param>
/// <param name="window">How the window to sign in is shown; the tests hide it.</param>
internal sealed class InstalledAzureCli(Func<string?> find, TimeSpan limit, ProcessWindowStyle window = ProcessWindowStyle.Normal) : IAzureCli
{
    /// <summary>Azure DevOps, as Microsoft names it for this command
    /// (<see href="https://learn.microsoft.com/azure/devops/cli/entra-tokens"/>).</summary>
    public const string Resource = "499b84ac-1321-427f-aa17-267ca6975798";

    /// <summary>It is a Python program that may refresh its own sign-in first: seconds, on a slow computer many.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private const int MostBytes = 64 * 1024;

    // A process it leaves behind (it sends its own usage data that way) may hold the output open after it has ended.
    private static readonly TimeSpan _lastWords = TimeSpan.FromSeconds(2);

    private readonly TaskCompletionSource _mayStart = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Lets it be started, once the window has drawn its first frame. Who asks before that waits.</summary>
    public void Allow() => _mayStart.TrySetResult();

    public async Task<AzureCliAnswer> AskAsync(AdoOrganization organization, Guid? tenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        await _mayStart.Task.WaitAsync(cancellationToken);
        return await Task.Run(() => RunAsync(organization, tenant, cancellationToken), cancellationToken);
    }

    public async Task<AzureCliWindow> SignInAsync(AzureCliLogin login, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(login);
        await _mayStart.Task.WaitAsync(cancellationToken);
        return await Task.Run(() => OpenAsync(login, cancellationToken), cancellationToken);
    }

    /// <summary>How the window is started on Windows. Internal for the tests.</summary>
    internal static ProcessStartInfo WindowOf(string az, AzureCliLogin login) => new()
    {
        // The shell gives a console program a window of its own, whatever the app was started from.
        UseShellExecute = true,
        FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"),
        WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System),

        // When it fails the window stays, so that the person can read why.
        Arguments = $"/d /s /c \"\"{az}\" {string.Join(' ', login.Arguments)} || pause\"",
    };

    /// <summary>What Terminal runs on a Mac: a script that removes itself first. Internal for the tests.</summary>
    internal static string ScriptOf(string az, AzureCliLogin login) =>
        $"#!/bin/sh\nrm -f \"$0\"\nexec '{az.Replace("'", "'\\''", StringComparison.Ordinal)}' {string.Join(' ', login.Arguments)}\n";

    /// <summary>How it is started. Internal for the tests: nothing but constants and the tenant is in it.</summary>
    internal static ProcessStartInfo StartOf(string az, Guid? tenant)
    {
        string[] arguments = ["account", "get-access-token", "--resource", Resource, "--output", "json", "--only-show-errors"];
        if (tenant is { } id)
        {
            arguments = [.. arguments, "--tenant", id.ToString("D")];
        }

        var start = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.System) : "/",
        };
        if (OperatingSystem.IsWindows() && !az.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            // /d: no AutoRun of the registry; /s: exactly the outer quotes go, so the path keeps its own.
            start.FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            start.Arguments = $"/d /s /c \"\"{az}\" {string.Join(' ', arguments)}\"";
        }
        else
        {
            start.FileName = az;
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
        }

        return start;
    }

    private async Task<AzureCliWindow> OpenAsync(AzureCliLogin login, CancellationToken cancellationToken)
    {
        try
        {
            if (await Task.Run(find, cancellationToken).WaitAsync(limit, cancellationToken) is not { } az)
            {
                return AzureCliWindow.NotOpened;
            }

            if (OperatingSystem.IsMacOS())
            {
                return await OpenTerminalAsync(ScriptOf(az, login), cancellationToken) ? AzureCliWindow.EndNotSeen : AzureCliWindow.NotOpened;
            }

            if (!OperatingSystem.IsWindows())
            {
                return AzureCliWindow.NotOpened;
            }

            var start = WindowOf(az, login);
            start.WindowStyle = window;
            using var process = Process.Start(start);
            if (process is null)
            {
                return AzureCliWindow.NotOpened;
            }

            // The person takes the time they need.
            await process.WaitForExitAsync(cancellationToken);
            return AzureCliWindow.Closed;
        }
        catch (Exception ex) when (ex is TimeoutException or Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return AzureCliWindow.NotOpened;
        }
    }

    // Terminal opens a file, not a command. Its folder is the person's own.
    private async Task<bool> OpenTerminalAsync(string script, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        var file = Path.Combine(Path.GetTempPath(), $"devopsdeck-{Guid.NewGuid():N}.command");
        using (var stream = new FileStream(file, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
        }))
        {
            stream.Write(Encoding.UTF8.GetBytes(script));
        }

        return await HandOverAsync(new ProcessStartInfo("/usr/bin/open", ["-a", "Terminal", file]) { UseShellExecute = false }, file, limit, cancellationToken);
    }

    /// <summary>
    /// Runs what opens <paramref name="file"/>, which removes itself once it runs; when that fails nothing ever runs it, so it
    /// is removed here. Internal for the tests.
    /// </summary>
    internal static async Task<bool> HandOverAsync(ProcessStartInfo opener, string file, TimeSpan limit, CancellationToken cancellationToken)
    {
        var isOpened = false;
        try
        {
            using var open = Process.Start(opener);
            if (open is not null)
            {
                await open.WaitForExitAsync(cancellationToken).WaitAsync(limit, cancellationToken);
                isOpened = open.ExitCode == 0;
            }

            return isOpened;
        }
        finally
        {
            if (!isOpened)
            {
                File.Delete(file);
            }
        }
    }

    private async Task<AzureCliAnswer> RunAsync(AdoOrganization organization, Guid? tenant, CancellationToken cancellationToken)
    {
        string? az;
        try
        {
            // A folder that does not answer is not waited for longer than the Azure CLI itself.
            az = await Task.Run(find, cancellationToken).WaitAsync(limit, cancellationToken);
        }
        catch (TimeoutException)
        {
            return new AzureCliProblem.TookTooLong();
        }

        if (az is null)
        {
            return new AzureCliProblem.NotInstalled();
        }

        Process process;
        try
        {
            process = Process.Start(StartOf(az, tenant))!;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new AzureCliProblem.NotUnderstood();
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(limit);
        var output = new AzureCliText(MostBytes);
        var errors = new AzureCliText(MostBytes);
        var read = Task.CompletedTask;
        using (stop.Token.Register(() => End(process)))
        {
            try
            {
                process.StandardInput.Close();
                read = Task.WhenAll(output.ReadAsync(process.StandardOutput.BaseStream), errors.ReadAsync(process.StandardError.BaseStream));
                await process.WaitForExitAsync(stop.Token);
                await Task.WhenAny(read, Task.Delay(_lastWords, stop.Token));
                stop.Token.ThrowIfCancellationRequested();
                return output.IsCut
                    ? new AzureCliProblem.NotUnderstood()
                    : AzureCliReply.Read(process.ExitCode, output.Bytes, Encoding.Latin1.GetString(errors.Bytes), organization, tenant);
            }
            catch (OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return new AzureCliProblem.TookTooLong();
            }
            catch (IOException)
            {
                // It ended before its input was closed.
                return new AzureCliProblem.NotUnderstood();
            }
            finally
            {
                End(process);

                // A process it left behind may still write: nothing of that is kept.
                output.End();
                errors.End();
                _ = CloseAsync(process, read);
            }
        }
    }

    // Closing a stream waits for a read that is on its way, for as long as a process left behind keeps the other end open: so
    // the reads end first, and nobody waits for this.
    private static async Task CloseAsync(Process process, Task read)
    {
        await read;
        process.Dispose();
    }

    private static void End(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // It has ended by itself meanwhile.
        }
    }
}
