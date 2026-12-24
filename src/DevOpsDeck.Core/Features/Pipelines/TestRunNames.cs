using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>Test runs with the names that could be read.</summary>
/// <param name="Tests">The tests, each test run that could be named with its assembly.</param>
/// <param name="Failure">Why some names were not read, being asked to wait before anything else; null when every read was answered.</param>
public sealed record NamedTests(RunTests Tests, Exception? Failure);

/// <summary>Names a build's test runs by their test assembly (the run pane, and the phone's page of tests).</summary>
public static class TestRunNames
{
    /// <summary>
    /// One result cannot tell whether a test run
    /// holds one assembly or several (VSTest runs every DLL a step finds into one test run), so each of the first
    /// <see cref="RunTestRules.MaxRunsNamed"/> counted test runs is read at both ends: its first result and its last (two requests; one
    /// for a run of one result; none when its failed results already named two assemblies, its count is unknown or it has its name), side
    /// by side within one <see cref="RequestGate"/>. A run is named when every result seen (both ends and its
    /// failed results read before) names the same assembly; "A and others" when they name more than one; otherwise (an end
    /// unread, failed or naming none) it keeps its own name. A read that fails never throws; when Azure DevOps asks to wait,
    /// the rest is not asked.
    /// </summary>
    public static async Task<NamedTests> ReadAsync(ActiveConnection connection, RunTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(tests);
        var seen = tests.Failed.Where(f => f.Assembly is not null).ToLookup(f => f.RunId, f => f.Assembly!);
        var toName = tests.Counted.Where(r => r.Id > 0).Take(RunTestRules.MaxRunsNamed).Where(r => r.Assembly is null).ToList();
        using var gate = new RequestGate(RequestGate.PerRefresh);
        using var asking = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var named = await Task.WhenAll(toName.Select(NameAsync));
        cancellationToken.ThrowIfCancellationRequested();
        var names = named.Where(n => n.Assembly is not null).ToDictionary(n => n.Id);
        var failures = named.SelectMany(n => n.Failures).ToList();
        return new(
            tests with
            {
                Runs = [.. tests.Runs.Select(r => names.TryGetValue(r.Id, out var n) ? r with { Assembly = n.Assembly, HasOtherAssemblies = n.Others } : r)],
            },
            failures.Find(IsAskedToWait) ?? failures.FirstOrDefault());

        async Task<(int Id, string? Assembly, bool Others, IReadOnlyList<Exception> Failures)> NameAsync(TestRunNumbers run)
        {
            var known = seen[run.Id].Distinct(StringComparer.Ordinal).ToList();
            if (known.Count > 1)
            {
                return (run.Id, known[0], true, []);
            }

            if (run.Total is not { } total || total < 1)
            {
                return (run.Id, null, false, []);
            }

            Task<EndOfRun>[] ends = total == 1 ? [EndAsync(run.Id, 0)] : [EndAsync(run.Id, 0), EndAsync(run.Id, total - 1)];
            var names = new List<string>();
            var failures = new List<Exception>();
            var isWhole = true;
            foreach (var end in await Task.WhenAll(ends))
            {
                switch (end)
                {
                    case InAssembly(var name):
                        names.Add(name);
                        break;
                    case InNoAssembly:
                        isWhole = false;
                        break;
                    case Unread(var why):
                        isWhole = false;
                        failures.Add(why);
                        break;
                }
            }

            // An end unread or naming nothing: one assembly cannot be told, unless what was seen already names two.
            var all = (isWhole ? names.Concat(known) : known.Concat(names)).Distinct(StringComparer.Ordinal).ToList();
            return isWhole || all.Count > 1 ? (run.Id, all[0], all.Count > 1, failures) : (run.Id, null, false, failures);
        }

        async Task<EndOfRun> EndAsync(int runId, int skip)
        {
            try
            {
                var results = await gate.RunAsync(ct => connection.Tests.ListResultsAsync(connection.Project, runId, 1, skip, ct), asking.Token);
                return results.Select(r => RunTestRules.AssemblyName(r.AutomatedTestStorage)).FirstOrDefault(a => a is not null) is { } name
                    ? new InAssembly(name)
                    : new InNoAssembly();
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Any error (the client turns transport, timeout and JSON errors into AdoApiException; anything else too).
                if (IsAskedToWait(ex))
                {
                    await asking.CancelAsync();
                }

                return new Unread(ex);
            }
        }
    }

    private static bool IsAskedToWait(Exception ex) => ex is AdoApiException { Kind: AdoErrorKind.RateLimited };
}

/// <summary>What the result at one end of a test run says of its assembly.</summary>
internal union EndOfRun(InAssembly, InNoAssembly, Unread);

/// <summary>It names this one.</summary>
internal sealed record InAssembly(string Name);

/// <summary>It was read and names none.</summary>
internal sealed record InNoAssembly;

/// <summary>It could not be read, or was not asked for because Azure DevOps asks to wait.</summary>
internal sealed record Unread(Exception Why);
