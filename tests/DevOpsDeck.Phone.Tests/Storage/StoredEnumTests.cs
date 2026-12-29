using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Updates;
using DevOpsDeck.Phone.Wiki;

namespace DevOpsDeck.Phone.Tests.Storage;

/// <summary>A value of an enum that this build does not know, read back from storage, counts as not stored and never gets further.</summary>
public sealed class StoredEnumTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("devopsdeck-phone-").FullName;

    // Everything the phone reads back that it wrote itself.
    private static readonly (JsonSerializerContext Context, JsonTypeInfo Root)[] _stored =
    [
        (NavigationJsonContext.Default, NavigationJsonContext.Default.ListScreen),
        (SettingsJsonContext.Default, SettingsJsonContext.Default.PhoneSettings),
        (KeptTextsJsonContext.Default, KeptTextsJsonContext.Default.ListStoredText),
        (UnsureChangesJsonContext.Default, UnsureChangesJsonContext.Default.ListStoredChange),
        (RowsJsonContext.Default, RowsJsonContext.Default.IReadOnlyListPullRequestRow),
        (RowsJsonContext.Default, RowsJsonContext.Default.IReadOnlyListWorkItemRow),
        (RunRowsJsonContext.Default, RunRowsJsonContext.Default.StoredRuns),
        (RunRowsJsonContext.Default, RunRowsJsonContext.Default.IReadOnlyListRunRow),
        (RunRowsJsonContext.Default, RunRowsJsonContext.Default.IReadOnlyListApprovalRow),
        (SprintsJsonContext.Default, SprintsJsonContext.Default.SprintItems),
        (TeamJsonContext.Default, TeamJsonContext.Default.DeploymentList),
        (TeamJsonContext.Default, TeamJsonContext.Default.ReleaseData),
        (CodeJsonContext.Default, CodeJsonContext.Default.IReadOnlyListRecentRepository),
        (KeptProfileJsonContext.Default, KeptProfileJsonContext.Default.KeptProfile),
        (WikiJsonContext.Default, WikiJsonContext.Default.KeptWiki),
        (UpdatesKeptJsonContext.Default, UpdatesKeptJsonContext.Default.Kept),
    ];

    [Test]
    public async Task Every_context_of_the_phone_is_looked_at()
    {
        var there = typeof(Navigation).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(JsonSerializerContext)));
        await Assert.That(there.Except(_stored.Select(s => s.Context.GetType()))).IsEmpty();
    }

    [Test]
    public async Task No_stored_enum_takes_a_value_without_a_name()
    {
        List<string> taken = [];
        var looked = 0;
        foreach (var (context, root) in _stored)
        {
            // A kept text is one entry of a file with the others: it is dropped when the file is loaded (KeptTextsTests).
            if (context == KeptTextsJsonContext.Default)
            {
                continue;
            }

            foreach (var type in Enums(root))
            {
                looked++;
                foreach (var json in new[] { "999", "\"999\"", "\"SomethingNew\"" })
                {
                    try
                    {
                        var read = JsonSerializer.Deserialize(json, root.Options.GetTypeInfo(type));

                        // A setting is not thrown away with the others: it is read as not chosen.
                        if (context != SettingsJsonContext.Default || !Equals(read, type == typeof(PartState) ? PartState.Unknown : type == typeof(PipelinesTab) ? PipelinesTab.Runs : ThemeChoice.AsThePhone))
                        {
                            taken.Add($"{context.GetType().Name}: {type.Name} read {json} as {read}");
                        }
                    }
                    catch (JsonException)
                    {
                    }
                }
            }
        }

        await Assert.That(string.Join('\n', taken)).IsEqualTo(string.Empty);
        await Assert.That(looked).IsGreaterThan(10);
    }

    [Test]
    [Arguments("""[{"$type":"place","Place":99}]""")]
    [Arguments("""[{"$type":"place","Place":0},{"$type":"pullRequest","Id":1,"Tab":99}]""")]
    [Arguments("""[{"$type":"place","Place":0},{"$type":"workItem","Id":1,"Tab":99}]""")]
    [Arguments("""[{"$type":"place","Place":0},{"$type":"myList","List":99}]""")]
    [Arguments("""[{"$type":"place","Place":0},{"$type":"myList","List":0,"Work":99}]""")]
    [Arguments("""[{"$type":"place","Place":0},{"$type":"comment","On":99,"Id":1}]""")]
    public async Task A_saved_stack_with_such_a_number_starts_at_my_work(string saved)
    {
        var navigation = new Navigation();
        navigation.Restore(saved);
        await Assert.That(navigation.Stack).IsEquivalentTo(new Screen[] { new PlaceScreen(Place.MyWork) });
    }

    /// <summary>The numbers of the screens that are there are read as before.</summary>
    [Test]
    public async Task A_saved_stack_with_numbers_that_have_names_is_shown_again()
    {
        var navigation = new Navigation();
        navigation.Restore("""[{"$type":"place","Place":2},{"$type":"pullRequest","Id":1,"Tab":2}]""");
        await Assert.That(navigation.Top).IsEqualTo(new PullRequestScreen(1, PullRequestTab.Files));
        await Assert.That(navigation.Save()).Contains("\"Tab\":2");
    }

    [Test]
    [Arguments("99")]
    [Arguments("\"Sepia\"")]
    public async Task A_setting_it_does_not_know_is_not_chosen_and_the_others_stay(string theme)
    {
        var file = Path.Combine(_folder, "settings.json");
        await File.WriteAllTextAsync(file, $$"""{"Theme":{{theme}},"HideContent":true}""");

        var (settings, state) = new SettingsFile(file).Read();

        await Assert.That(state).IsEqualTo(SettingsState.Read);
        await Assert.That(settings.Theme).IsEqualTo(ThemeChoice.AsThePhone);
        await Assert.That(settings.HideContent).IsTrue();
    }

    [Test]
    public async Task A_setting_is_written_as_its_name()
    {
        var file = Path.Combine(_folder, "settings.json");
        new SettingsFile(file).Write(new PhoneSettings { Theme = ThemeChoice.Dark });
        await Assert.That(await File.ReadAllTextAsync(file)).Contains("\"Dark\"");
        await Assert.That(new SettingsFile(file).Read().Settings.Theme).IsEqualTo(ThemeChoice.Dark);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // The enums a stored type can reach, by what the serializer knows of it.
    private static List<Type> Enums(JsonTypeInfo root)
    {
        HashSet<Type> seen = [];
        List<Type> enums = [];
        var next = new Queue<Type>([root.Type]);
        while (next.TryDequeue(out var one))
        {
            var type = Nullable.GetUnderlyingType(one) ?? one;
            if (!seen.Add(type))
            {
                continue;
            }

            if (type.IsEnum)
            {
                enums.Add(type);
                continue;
            }

            var info = root.Options.GetTypeInfo(type);
            foreach (var reached in new[] { info.ElementType, info.KeyType }.OfType<Type>()
                .Concat(info.PolymorphismOptions?.DerivedTypes.Select(d => d.DerivedType) ?? [])
                .Concat(info.Properties.Where(p => p.Get is not null).Select(p => p.PropertyType)))
            {
                next.Enqueue(reached);
            }
        }

        return enums;
    }
}
