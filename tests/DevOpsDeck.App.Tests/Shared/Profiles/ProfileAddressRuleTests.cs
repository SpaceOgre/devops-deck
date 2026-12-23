using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Shared.Profiles;

/// <summary>
/// The token goes only to the organisation's own host (AGENTS.md, safety rules). A profile is text a teammate hands over,
/// and Settings › Team profile lets anyone edit it, so no profile field may name a host or an address the app sends to: only
/// <c>organizationUrl</c> is one, and it must be this connection's organisation. Every other text is a name that goes
/// into a path segment, a query value or a request body on the organisation's host.
/// </summary>
/// <remarks>
/// The first test lists every text a profile can hold, read from the source-generated JSON metadata. A new text field
/// (or a field of type <see cref="Uri"/>) fails it: before adding it to the list, check where the app sends it, and if it
/// would be an address, stop: that needs a decision in review.
/// </remarks>
public class ProfileAddressRuleTests
{
    // Each text a profile can hold, and where it goes. "[]" is a list's item, "{}" a map's value, "{key}" a map's key.
    private static readonly string[] _texts =
    [
        "name",                                     // shown in Settings, the export's file name
        "organizationUrl",                          // the one address: must be the connection's organisation
        "project",                                  // must be the connection's project
        "team",                                     // must be the connection's team
        "repositories[]",                           // kept, read by nothing yet
        "pipelines[].name",                         // kept, read by nothing yet
        "environments[].name",                      // shown; compared with deploy targets and work item fields
        "environments[].colour",                    // a #RRGGBB colour
        "environments[].workItemField",             // a field reference name in a work item request's fields list
        "environments[].stageIdentifier",           // older form: compared with a timeline's stage identifiers
        "environments[].runTag",                    // older form: a tag filter (query value)
        "release.productionEnvironment",            // compared with environment names
        "release.freezeFallback",                   // a weekday rule
        "release.prodDay",                          // a weekday
        "mergeQueue.statusContext",                 // compared with a pull request status's genre/name
        "mergeQueue.priorityLabel",                 // compared with a pull request's labels; a label's name (body, path segment)
        "mergeQueue.runTag",                        // compared with a run's tags
        "mergeQueue.joinedBy",                      // "autoComplete"
        "mergeQueue.priorityNote",                  // shown
        "mergeQueue.joinNote",                      // shown
        "mergeQueue.waitingActivity",               // an expression, matched with a status's text
        "mergeQueue.statuses[].means",              // one of four words
        "mergeQueue.statuses[].text",               // an expression, matched with a status's text
        "mergeQueue.statuses[].state",              // one of three words
        "deployments.targets[].app",                // shown
        "deployments.targets[].environment",        // compared with environment names
        "deployments.targets[].stage",              // compared with a timeline's stage identifiers; a stage to rerun (body)
        "deployments.targets[].runTag",             // a tag filter (query value)
        "deployments.targets[].when[]{key}",        // compared with a run's template parameters (one map, or a list of them)
        "deployments.targets[].when[]{}",
        "deployments.parameterDefaults{key}",       // a run's template parameters (body)
        "deployments.parameterDefaults{}",
        "deployments.pipelineParameterDefaults[].parameters{key}", // the same, for one pipeline's runs
        "deployments.pipelineParameterDefaults[].parameters{}",
        "deployments.deploy.modes[].name",          // shown
        "deployments.deploy.modes[].ref",           // "tag", "branch", "any" or refs/heads/…: a ref in the queue request (body)
        "deployments.deploy.modes[].branches[]",    // branch patterns: compared; what each starts with filters the refs read (query value)
        "deployments.deploy.modes[].defaultBranch", // a branch name (query value; a ref in the queue request's body)
        "deployments.deploy.modes[].parameters{key}", // template parameters (body)
        "deployments.deploy.modes[].parameters{}",
        "deployments.deploy.modes[].environments[]", // compared with environment names
        "deployments.deploy.modes[].parts[].parameter", // a template parameter's name (body)
        "deployments.deploy.modes[].parts[].label", // shown
        "deployments.deploy.parts[].parameter",     // a template parameter's name (body)
        "deployments.deploy.parts[].label",         // shown
        "deployments.redeploy.environmentParameter", // a template parameter's name (body)
        "deployments.redeploy.sourceRunParameter",  // a template parameter's name (body)
        "deployments.redeploy.parts[].parameter",   // a template parameter's name (body)
        "deployments.redeploy.parts[].label",       // shown
        "deployments.appDeploys[].app",             // compared with the targets' apps; shown
        "deployments.appDeploys[].environments[]",  // compared with environment names
        "deployments.appDeploys[].redeploy.environmentParameter", // a template parameter's name (body)
        "deployments.appDeploys[].redeploy.sourceRunParameter", // a template parameter's name (body)
        "deployments.appDeploys[].redeploy.parts[].parameter", // a template parameter's name (body)
        "deployments.appDeploys[].redeploy.parts[].label", // shown
        "versioning.repository",                    // a repository name: a path segment (AdoPath.Segment)
        "versioning.tag",                           // a tag pattern, read as text; tags are read from refs on the host
        "versioning.mainBranch",                    // a branch name (query value)
        "versioning.releaseBranch",                 // a branch pattern
    ];

    [Test]
    public async Task Every_text_a_profile_holds_is_listed_and_none_is_a_uri()
    {
        var leaves = new List<(string Path, Type Type)>();
        Walk(ProfileJsonContext.Default.Profile, string.Empty, leaves, depth: 0);

        await Assert.That(leaves.Where(l => l.Type == typeof(Uri)).Select(l => l.Path)).IsEmpty();
        await Assert.That(leaves.Where(l => l.Type == typeof(string)).Select(l => l.Path)).IsEquivalentTo(_texts, CollectionOrdering.Any);
    }

    [Test]
    public async Task A_name_that_looks_like_an_address_stays_a_path_segment_on_the_organisation_host()
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/sample-org");
        using var client = new HttpClient();
        var http = new AdoHttp(client, organization, new PatCredential(SampleJson.Token));
        string[] hostile =
        [
            "https://attacker.example/steal",
            "//attacker.example/x",
            "../../../../attacker.example",
            "..%2F..%2Fattacker.example",
            "user@attacker.example",
            "orders-api?x=https://attacker.example",
            "orders-api#https://attacker.example",
            "\\\\attacker.example\\share",
        ];

        foreach (var name in hostile)
        {
            var uri = http.BuildUri($"Sample%20Project/_apis/git/repositories/{AdoPath.Segment(name)}/refs");

            await Assert.That(uri.Host).IsEqualTo("dev.azure.com");
            await Assert.That(organization.Owns(uri)).IsTrue();
            await Assert.That(uri.AbsolutePath).StartsWith("/sample-org/Sample%20Project/_apis/git/repositories/");
        }
    }

    [Test]
    public async Task The_editors_pick_lists_read_only_on_the_organisation_host_and_only_reads()
    {
        var routes = SampleJson.Organisation()
            .Json("Sample%20Project/_apis/build/definitions", """{"count":1,"value":[{"id":51,"name":"https://attacker.example/x"}]}""")
            .Json("Sample%20Project/_apis/git/repositories", """{"count":1,"value":[{"id":"0a1b2c3d-0000-4000-8000-0000000000aa","name":"//attacker.example/repo"}]}""")
            .Json("Sample%20Project/_apis/wit/fields", """{"count":1,"value":[{"referenceName":"https://attacker.example/field","name":"x"}]}""");
        using var test = new TestServices(routes);
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        using var editor = new ProfileEditorViewModel(test.Services, new RecordingNavigator());
        editor.StartEmpty();
        var before = test.Handler.Requests.Count;

        foreach (var section in new[] { "environments", "versioning", "deployments" })
        {
            await Assert.That(editor.StartAction($"profile:edit:{section}")).IsTrue();
            await editor.WhenPickListsLoadedAsync();
        }

        // A picked name is only text in the draft: nothing is requested with it.
        editor.Versioning!.RepositoryField.Text = editor.PickLists!.Repositories.Options[0].Value;
        var requests = test.Handler.Requests.Skip(before).ToList();
        await Assert.That(requests.Select(r => r.RequestUri!.AbsolutePath)).IsEquivalentTo(
            ["/sample-org/Sample%20Project/_apis/wit/fields", "/sample-org/Sample%20Project/_apis/git/repositories", "/sample-org/Sample%20Project/_apis/build/definitions"],
            CollectionOrdering.Matching);
        foreach (var request in requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
            await Assert.That(AdoOrganization.Parse(ProfileSamples.Organization).Owns(request.RequestUri!)).IsTrue();
        }
    }

    [Test]
    public async Task The_editor_never_applies_another_organisation_or_an_address_elsewhere()
    {
        string[] elsewhere =
        [
            "https://dev.azure.com/other-org",
            "https://attacker.example/sample-org",
            "https://sample-org.visualstudio.com.attacker.example",
            "http://dev.azure.com/sample-org",
        ];

        foreach (var url in elsewhere)
        {
            var draft = ProfileSamples.Draft();
            draft.SetText(ProfileSamples.Small.Replace("https://dev.azure.com/sample-org", url, StringComparison.Ordinal));

            await Assert.That(draft.CanApply).IsFalse();
            await Assert.That(draft.FirstProblem!.Path).IsEqualTo(ProfileDocument.OrganizationUrlKey);
        }

        // The old visualstudio.com form of the same organisation is the same organisation.
        var same = ProfileSamples.Draft();
        same.SetText(ProfileSamples.Small.Replace("https://dev.azure.com/sample-org", "https://sample-org.visualstudio.com", StringComparison.Ordinal));
        await Assert.That(same.Problems).IsEmpty();
    }

    [Test]
    public async Task Applying_a_profile_keeps_the_connection_organisation_and_its_client()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var before = test.Services.Connection.Current!;
        var profile = ProfileReader.Check(ProfileSamples.Small, "test").Profile!;

        await Assert.That(test.Services.Connection.ApplyProfile(profile.ConnectionProfile, ProfileSamples.Small)).IsTrue();

        var after = test.Services.Connection.Current!;
        await Assert.That(after).IsNotSameReferenceAs(before);
        await Assert.That(after.Http).IsSameReferenceAs(before.Http);
        await Assert.That(after.Organization).IsEqualTo(before.Organization);
        await Assert.That(test.Services.Settings.Current.Connection!.OrganizationUrl).IsEqualTo("https://dev.azure.com/sample-org/");
    }

    // The properties' paths and types, through lists and maps, from the source-generated metadata (no reflection).
    private static void Walk(JsonTypeInfo info, string path, List<(string Path, Type Type)> leaves, int depth)
    {
        if (depth > 8)
        {
            throw new InvalidOperationException($"The profile's types nest deeper than expected at {path}.");
        }

        switch (info.Kind)
        {
            case JsonTypeInfoKind.Object:
                // Only what a file can set: a read-only property (Profile.ConnectionProfile) is never read from one.
                foreach (var property in info.Properties.Where(p => p.Set is not null))
                {
                    var at = path.Length == 0 ? property.Name : $"{path}.{property.Name}";
                    Visit(property.PropertyType, at, leaves, depth);
                }

                break;
            case JsonTypeInfoKind.Enumerable:
                Visit(info.ElementType!, path + "[]", leaves, depth);
                break;
            case JsonTypeInfoKind.Dictionary:
                leaves.Add((path + "{key}", info.KeyType!));
                Visit(info.ElementType!, path + "{}", leaves, depth);
                break;
            default:
                leaves.Add((path, Nullable.GetUnderlyingType(info.Type) ?? info.Type));
                break;
        }
    }

    private static void Visit(Type type, string path, List<(string Path, Type Type)> leaves, int depth)
    {
        var plain = Nullable.GetUnderlyingType(type) ?? type;
        if (plain == typeof(string) || plain == typeof(Uri) || plain.IsPrimitive || plain.IsEnum)
        {
            leaves.Add((path, plain));
            return;
        }

        Walk(ProfileJsonContext.Default.GetTypeInfo(type)!, path, leaves, depth + 1);
    }
}
