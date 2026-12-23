using System.Text.Json;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests;

/// <summary>
/// The window tests run in parts (tools/tests/window-test-parts.json): several processes in tools/tests/run-tests.ps1, a
/// job each in pull-request.yml. A class in no part would never run on CI, so this reads the classes from the source.
/// </summary>
public class WindowTestPartsTests
{
    private static readonly string _root = Path.GetFullPath(Path.Combine(AppSources.Folders()[0], "..", ".."));

    [Test]
    public async Task Every_window_test_class_is_in_exactly_one_part()
    {
        var classes = Classes();
        var listed = Parts().SelectMany(p => p).ToList();

        await Assert.That(classes.Count).IsGreaterThan(50);
        await Assert.That(string.Join(", ", classes.Except(listed))).IsEmpty().Because("these classes are in no part: add each to the shortest one");
        await Assert.That(string.Join(", ", listed.Except(classes))).IsEmpty().Because("these names in the parts are no test class any more");
        await Assert.That(string.Join(", ", listed.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => g.Key))).IsEmpty().Because("these classes are listed twice");
    }

    [Test]
    public async Task The_pull_request_checks_have_a_job_for_every_part()
    {
        var workflow = await File.ReadAllTextAsync(Path.Combine(_root, ".github", "workflows", "pull-request.yml"));
        var jobs = Regex.Match(workflow, @"^\s*part: \[(.*)\]", RegexOptions.Multiline).Groups[1].Value;

        await Assert.That(jobs).IsEqualTo(string.Join(", ", Enumerable.Range(1, Parts().Length)));
        await Assert.That(workflow).Contains("run-tests.ps1 -Part ${{ matrix.part }}");
    }

    private static string[][] Parts() =>
        JsonSerializer.Deserialize<string[][]>(File.ReadAllText(Path.Combine(_root, "tools", "tests", "window-test-parts.json")))!;

    /// <summary>The classes that hold a [Test], by the class declared last before it.</summary>
    private static List<string> Classes()
    {
        var folder = Path.Combine(_root, "tests", "DevOpsDeck.App.UiTests");
        var classes = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar)[0] is "bin" or "obj")
            {
                continue;
            }

            var name = "";
            foreach (Match match in Regex.Matches(File.ReadAllText(file), @"^(?:\w+ )*class (\w+)|^\s*\[Test\b", RegexOptions.Multiline))
            {
                if (match.Groups[1].Success)
                {
                    name = match.Groups[1].Value;
                }
                else
                {
                    classes.Add(name);
                }
            }
        }

        return [.. classes];
    }
}
