using System.Globalization;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// <c>--instance-check &lt;step&gt;</c>: the real check of the single instance (<c>tools/notifications/check-instance.ps1</c>),
/// always with its own identity (<see cref="Identity"/>), never the app's, so it neither captures nor is captured by a
/// running DevOpsDeck. Runs before Avalonia starts and creates nothing that outlives the process (a named mutex and a
/// named pipe, both gone when it exits).
/// <list type="bullet">
/// <item><c>serve &lt;seconds&gt;</c>: claims the identity and prints each request received (<c>received show</c>,
/// <c>received open …</c>) until the time is up; 3 when another process holds it.</item>
/// <item><c>claim</c>: 0 when the identity was free (claimed and released at once), 3 when another process holds it.</item>
/// <item><c>send show</c>, <c>send open &lt;arguments&gt;</c>, <c>send raw &lt;text&gt;</c>: sends a message as a second start
/// does (raw: as given, to see it refused); 0 when the server took it, 1 when none answered.</item>
/// </list>
/// </summary>
internal static class InstanceCheck
{
    public const string Argument = "--instance-check";

    /// <summary>The check's identity: its own mutex and pipe.</summary>
    public const string Identity = "DevOpsDeck.InstanceCheck";

    public static int Run(IReadOnlyList<string> args, TextWriter output)
    {
        var step = args.Count > 1 ? args[1] : string.Empty;
        switch (step)
        {
            case "serve" when args.Count > 2 && int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds):
                using (var instance = SingleInstance.TryClaim(Identity))
                {
                    if (instance is null)
                    {
                        output.WriteLine("taken");
                        return 3;
                    }

                    output.WriteLine("serving");
                    output.Flush();
                    instance.Attach(request =>
                    {
                        lock (output)
                        {
                            output.WriteLine(request.ClickArguments is { } click ? $"received open {click}" : "received show");
                            output.Flush();
                        }
                    });
                    Thread.Sleep(TimeSpan.FromSeconds(seconds));
                    output.WriteLine("stopped");
                    return 0;
                }

            case "claim":
                using (var instance = SingleInstance.TryClaim(Identity))
                {
                    output.WriteLine(instance is null ? "taken" : "free");
                    return instance is null ? 3 : 0;
                }

            case "send" when args.Count > 2:
                var message = args[2] switch
                {
                    "show" => InstanceMessage.Show,
                    "open" when args.Count > 3 => InstanceMessage.Open(args[3]),
                    "raw" when args.Count > 3 => args[3],
                    _ => null,
                };
                if (message is null)
                {
                    output.WriteLine("not sent: the arguments are not a click's");
                    return 2;
                }

                var sent = SingleInstance.Send(Identity, message, TimeSpan.FromSeconds(2));
                output.WriteLine(sent ? "sent" : "no answer");
                return sent ? 0 : 1;

            default:
                output.WriteLine($"{Argument} serve <seconds> | claim | send show | send open <arguments> | send raw <text>");
                return 2;
        }
    }
}
