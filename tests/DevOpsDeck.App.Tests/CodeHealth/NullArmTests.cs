using DevOpsDeck.App.Tests.Support;
using Microsoft.CodeAnalysis.CSharp;

namespace DevOpsDeck.App.Tests.CodeHealth;

/// <summary>
/// Rule 11 of <c>docs/agents/code-health.md</c>: a switch expression over a nullable enum has an arm for null. All of
/// <c>src/</c> is read, the phone app too.
/// </summary>
public sealed class NullArmTests
{
    // In this order, as each may use the ones before it. A new project is read after them.
    private static readonly string[] _projects =
    [
        "DevOpsDeck.AzureDevOps", "DevOpsDeck.Core", "DevOpsDeck.Phone", "DevOpsDeck.Phone.Fixtures", "DevOpsDeck.App", "DevOpsDeck.PhoneUi", "DevOpsDeck.Android", "DevOpsDeck.iOS",
    ];

    // Over 5 s on a busy machine: it compiles every project of src/ far enough to know each switch's type.
    [Test]
    public async Task A_switch_over_a_nullable_enum_has_an_arm_for_null()
    {
        var sources = AppSources.Files("src", ".cs").ToLookup(f => f.Path.Split('/')[1], StringComparer.Ordinal);
        var compiled = new List<CSharpCompilation>();
        var wrong = new List<string>();
        var enums = 0;
        foreach (var project in _projects.Union(sources.Select(g => g.Key)))
        {
            // A project whose files are not found would pass by having no switch in it.
            await Assert.That(sources[project].Any()).IsTrue().Because($"{project} has no files under src");
            compiled.Add(NullArms.Compile(project, sources[project], compiled));
            var found = NullArms.Check(compiled[^1]);
            wrong.AddRange(found.Wrong);
            enums += found.Enums;
        }

        await Assert.That(string.Join('\n', wrong)).IsEqualTo(string.Empty);

        // Far fewer would mean that the types are no longer told, and nothing is checked.
        await Assert.That(enums).IsGreaterThan(150);
    }

    [Test]
    public async Task The_switches_that_miss_a_null_arm_are_found()
    {
        const string Source = """
            #nullable enable
            enum Kind { One, Two }
            record Row(Kind Kind);
            class Switches
            {
                int A(Kind? k) => k switch { Kind.One => 1, Kind.Two => 2 };
                int B(Row? r) => r?.Kind switch { Kind.One => 1, Kind.Two => 2 };
                int C(Kind? k, bool b) => (k, b) switch { (Kind.One, _) => 1, (Kind.Two, _) => 2 };
                int D(Kind? k) => k switch { Kind.One => 1, Kind.Two => 2, null when k is null => 0 };
                int E(Missing m) => m.Kind switch { Kind.One => 1, Kind.Two => 2 };
                int F(Kind? k) => k switch { Kind.One => 1, Kind.Two or null => 2 };
                int G(Kind? k) => k switch { Kind.One => 1, _ => 2 };
                int H(Kind? k) => k switch { Kind.One => 1, not Kind.One => 2 };
                int I(Kind? k, bool b) => (k, b) switch { (Kind.One, _) => 1, (Kind.Two or null, _) => 2 };
                int J(Kind k) => k switch { Kind.One => 1, Kind.Two => 2 };
            }
            """;

        var found = NullArms.Check(NullArms.Compile("Sample", [("Sample.cs", Source)], []));

        await Assert.That(found.Wrong.Select(w => w.Split(':')[1])).IsEquivalentTo(["6", "7", "8", "9", "10"]);
    }
}
