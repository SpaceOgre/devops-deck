using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>
/// Runs the Azure CLI of this computer: <c>az account get-access-token</c> and nothing else. It never signs in, installs or
/// changes anything. Its arguments are constants and a tenant id written from a <see cref="Guid"/>, since on Windows it is a
/// script that goes through <c>cmd.exe</c>. No window, no input, a limit on what is read and on the time, and its processes
/// are ended when the time is up or nobody waits for them any more. What it wrote is read once and thrown away.
/// </summary>
/// <param name="find">Where it is, asked before every run: it may be installed while the app is open.</param>
/// <param name="limit">How long it may take.</param>
internal sealed class InstalledAzureCli(Func<string?> find, TimeSpan limit) : IAzureCli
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

    private async Task<AzureCliAnswer> RunAsync(AdoOrganization organization, Guid? tenant, CancellationToken cancellationToken)
    {
        if (find() is not { } az)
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
        var output = new Written();
        var errors = new Written();
        using (process)
        using (stop.Token.Register(() => End(process)))
        {
            try
            {
                process.StandardInput.Close();
                var read = Task.WhenAll(output.ReadAsync(process.StandardOutput.BaseStream), errors.ReadAsync(process.StandardError.BaseStream));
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
                output.Clear();
                errors.Clear();
            }
        }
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

    // What one of its streams wrote, up to the limit; the rest is read and dropped, so it never waits for a reader.
    private sealed class Written
    {
        private readonly byte[] _bytes = new byte[MostBytes];
        private volatile int _length;
        private volatile bool _isCut;

        public ReadOnlySpan<byte> Bytes => _bytes.AsSpan(0, _length);

        public bool IsCut => _isCut;

        public async Task ReadAsync(Stream from)
        {
            byte[]? rest = null;
            try
            {
                while (true)
                {
                    var isFull = _length == _bytes.Length;
                    rest ??= isFull ? new byte[4096] : null;
                    var read = await from.ReadAsync(isFull ? rest : _bytes.AsMemory(_length)).ConfigureAwait(false);
                    if (read == 0)
                    {
                        return;
                    }

                    if (isFull)
                    {
                        _isCut = true;
                    }
                    else
                    {
                        _length += read;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // The process was ended.
            }
            finally
            {
                rest?.AsSpan().Clear();
            }
        }

        public void Clear()
        {
            _length = 0;
            Array.Clear(_bytes);
        }
    }
}
