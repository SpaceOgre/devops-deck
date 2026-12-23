using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Shared.Profiles;

/// <summary>The profile's environments, deployments and versioning sections (Deployments and Releases).</summary>
public class DeploymentProfileTests
{
    // Every field of the new sections, one per line so an error's line can be checked. Invented values.
    private const string Full = """
        {
          "name": "Sample team",
          "organizationUrl": "https://dev.azure.com/sample-org",
          "environments": [
            { "name": "Test", "colour": "#E07B39", "workItemField": "Custom.OnTest" },
            { "name": "Prod", "colour": "#3FA34D", "workItemField": "Custom.OnProd", "production": true },
            { "name": "Demo" }
          ],
          "release": { "releasingDays": 2, "freezeFallback": "monday-of-last-week", "prodDay": "Monday" },
          "deployments": {
            "targets": [
              { "app": "orders-api", "environment": "Test", "pipelines": [51, 53], "stage": "deploy_test", "runTag": "Test",
                "source": "tag", "when": { "deployApi": "true" }, "runs": 15 },
              { "app": "orders-api", "environment": "Prod", "pipelines": [51], "stage": "deploy_prod" },
              { "app": "orders-api docs", "environment": "Test", "pipelines": [51], "stage": "deploy_test", "rollback": false },
              { "app": "web", "environment": "Demo", "pipelines": [50], "stage": "deploy_demo", "source": "branch", "rollback": true }
            ],
            "parameterDefaults": { "deployApi": "true", "includeDocs": "false" },
            "deploy": {
              "pipeline": 51,
              "modes": [ { "name": "Release", "ref": "tag", "parameters": { "environment": "Release" }, "environments": ["Test", "Prod"] },
                         { "name": "Main", "ref": "refs/heads/main" } ],
              "parts": [ { "parameter": "deployApi", "label": "API" }, { "parameter": "includeDocs", "default": false } ]
            },
            "redeploy": { "pipeline": 53, "environmentParameter": "environment", "sourceRunParameter": "redeployOf",
                          "parts": [ { "parameter": "deployApi", "label": "API", "default": true } ] }
          },
          "versioning": { "repository": "orders-api", "tag": "v{major}.{minor}.{patch}", "mainBranch": "trunk",
                          "releaseBranch": "release/{major}.{minor}", "perSprint": true, "freezeWindowDays": [-2, 5] }
        }
        """;

    // The older environment form, as the example profile had it before this step.
    private const string Older = """
        {
          "name": "Older team",
          "organizationUrl": "https://dev.azure.com/sample-org",
          "environments": [
            { "name": "Test", "pipelineId": 31, "stageIdentifier": "deploy_test", "runTag": "test", "colour": "#E07B39" },
            { "name": "Prod", "pipelineId": 31, "stageIdentifier": "deploy_prod", "runTag": "prod", "colour": "#3FA34D" }
          ],
          "release": { "sprintWeeks": 3, "testWeeks": 1, "releasingDays": 3, "productionEnvironment": "prod" },
          "workItemFields": { "onDev": "Custom.OnDev" },
          "deployParameters": { "version": "version", "sourceRun": "redeployOf" }
        }
        """;

    [Test]
    public async Task Every_field_of_the_new_sections_reads()
    {
        var profile = Read(Full).ConnectionProfile;

        await Assert.That(profile.EnvironmentList.Select(e => e.Name)).IsEquivalentTo(["Test", "Prod", "Demo"], CollectionOrdering.Matching);
        await Assert.That(profile.Environment("test")).IsEqualTo(new EnvironmentSettings("Test", "#E07B39", "Custom.OnTest", false));
        await Assert.That(profile.Environment("Demo")).IsEqualTo(new EnvironmentSettings("Demo"));
        await Assert.That(profile.Release!.FreezeFallback).IsEqualTo("monday-of-last-week");
        await Assert.That(profile.Release.ProdDay).IsEqualTo("Monday");

        var deployments = profile.Deployments!;
        var test = profile.Targets[0];
        await Assert.That(test.Key).IsEqualTo("orders-api/Test");
        await Assert.That(test.Pipelines).IsEquivalentTo([51, 53], CollectionOrdering.Matching);
        await Assert.That(test.Stage).IsEqualTo("deploy_test");
        await Assert.That(test.RunTag).IsEqualTo("Test");
        await Assert.That(test.Source).IsEqualTo(DeploySource.Tag);
        await Assert.That(test.When![0]["deployApi"]).IsEqualTo("true");
        await Assert.That(test.Runs).IsEqualTo(15);
        await Assert.That(test.Rollback).IsNull();
        await Assert.That(profile.Targets[1].Source).IsEqualTo(DeploySource.Tag);
        await Assert.That(profile.Targets[1].RunTag).IsNull();
        await Assert.That(profile.Targets[2].Rollback).IsFalse();
        await Assert.That(profile.Targets[3].Source).IsEqualTo(DeploySource.Branch);
        await Assert.That(profile.Targets[3].Rollback).IsTrue();
        await Assert.That(deployments.ParameterDefaults!["includeDocs"]).IsEqualTo("false");

        var deploy = deployments.Deploy!;
        await Assert.That(deploy.Pipeline).IsEqualTo(51);
        await Assert.That(deploy.Modes![0].Name).IsEqualTo("Release");
        await Assert.That(deploy.Modes[0].Ref).IsEqualTo(DeployMode.TagRef);
        await Assert.That(deploy.Modes[0].Parameters!["environment"]).IsEqualTo("Release");
        await Assert.That(deploy.Modes[0].Environments!).IsEquivalentTo(["Test", "Prod"], CollectionOrdering.Matching);
        await Assert.That(deploy.Modes[1].Ref).IsEqualTo("refs/heads/main");
        await Assert.That(deploy.Parts).IsEquivalentTo([new DeployPart("deployApi", "API"), new DeployPart("includeDocs", null, false)], CollectionOrdering.Matching);
        await Assert.That(deployments.Redeploy).IsEqualTo(new RedeploySettings(53, "environment", "redeployOf", deployments.Redeploy!.Parts));
        await Assert.That(deployments.Redeploy.Parts).IsEquivalentTo([new DeployPart("deployApi", "API", true)]);

        var versioning = profile.Versioning!;
        await Assert.That(versioning.Repository).IsEqualTo("orders-api");
        await Assert.That(versioning.Tag).IsEqualTo("v{major}.{minor}.{patch}");
        await Assert.That(versioning.MainBranchName).IsEqualTo("trunk");
        await Assert.That(versioning.ReleaseBranch).IsEqualTo("release/{major}.{minor}");
        await Assert.That(versioning.PerSprint).IsTrue();
        await Assert.That(versioning.FreezeWindow).IsEqualTo((-2, 5));
    }

    [Test]
    public async Task The_accessors_look_targets_and_environments_up_ignoring_case()
    {
        var profile = Read(Full).ConnectionProfile;

        await Assert.That(profile.HasDeployments).IsTrue();
        await Assert.That(profile.HasVersioning).IsTrue();
        await Assert.That(profile.Target("ORDERS-API DOCS/test")!.App).IsEqualTo("orders-api docs");
        await Assert.That(profile.Target(DeployTarget.KeyOf("web", "Demo"))!.Stage).IsEqualTo("deploy_demo");
        await Assert.That(profile.Target("web/Test")).IsNull();
        await Assert.That(profile.Target(null)).IsNull();
        await Assert.That(profile.IsProduction("prod")).IsTrue();
        await Assert.That(profile.IsProduction("Test")).IsFalse();
        await Assert.That(profile.IsProduction("Nowhere")).IsFalse();
        await Assert.That(profile.Environment("Nowhere")).IsNull();
    }

    [Test]
    public async Task Without_the_sections_there_is_nothing_to_deploy_or_version()
    {
        var profile = Read("""{ "organizationUrl": "https://dev.azure.com/o", "environments": [ { "name": "Test" } ] }""").ConnectionProfile;

        await Assert.That(profile.HasDeployments).IsFalse();
        await Assert.That(profile.HasVersioning).IsFalse();
        await Assert.That(profile.Targets).IsEmpty();
        await Assert.That(profile.Environment("Test")).IsNotNull();
        await Assert.That(ConnectionProfile.None.HasDeployments).IsFalse();
        await Assert.That(ConnectionProfile.None.EnvironmentList).IsEmpty();
        await Assert.That(ConnectionProfile.None.IsProduction("Prod")).IsFalse();
    }

    [Test]
    public async Task The_older_environment_form_reads_as_one_target_each_named_after_the_profile()
    {
        var profile = Read(Older).ConnectionProfile;

        await Assert.That(profile.EnvironmentList).IsEquivalentTo(
            [new EnvironmentSettings("Test", "#E07B39"), new EnvironmentSettings("Prod", "#3FA34D", null, true)], CollectionOrdering.Matching);
        await Assert.That(profile.Targets.Select(t => t.Key)).IsEquivalentTo(["Older team/Test", "Older team/Prod"], CollectionOrdering.Matching);
        var prod = profile.Target("Older team/Prod")!;
        await Assert.That(prod.Pipelines).IsEquivalentTo([31]);
        await Assert.That(prod.Stage).IsEqualTo("deploy_prod");
        await Assert.That(prod.RunTag).IsEqualTo("prod");
        await Assert.That(prod.Source).IsEqualTo(DeploySource.Tag);
        await Assert.That(profile.Release!.ReleasingDays).IsEqualTo(3);
        await Assert.That(profile.HasVersioning).IsFalse();
    }

    [Test]
    public async Task The_older_form_beside_a_deployments_section_is_only_environments()
    {
        var json = """
            { "organizationUrl": "https://dev.azure.com/o",
              "environments": [ { "name": "Test", "pipelineId": 31, "stageIdentifier": "deploy_test", "production": false } ],
              "release": { "productionEnvironment": "Test" },
              "deployments": { "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "deploy_test" } ] } }
            """;

        var profile = Read(json).ConnectionProfile;

        await Assert.That(profile.Targets.Select(t => t.Key)).IsEquivalentTo(["web/Test"]);
        // An environment that says it is not production wins over the older release.productionEnvironment.
        await Assert.That(profile.IsProduction("Test")).IsFalse();
    }

    [Test]
    public async Task Unknown_properties_in_the_new_sections_are_ignored()
    {
        var json = """
            { "organizationUrl": "https://dev.azure.com/o", "environments": [ { "name": "Test", "later": 1 } ],
              "deployments": { "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "laterField": { "x": [1] } } ],
                               "laterSection": true },
              "versioning": { "repository": "r", "tag": "{major}.{minor}.{patch}", "later": "x" } }
            """;

        var profile = Read(json).ConnectionProfile;

        await Assert.That(profile.Targets).Count().IsEqualTo(1);
        await Assert.That(profile.Versioning!.Tag).IsEqualTo("{major}.{minor}.{patch}");
    }

    [Test]
    // Each case: a section written on line 4, after the organisation and the environments Test and Prod (lines 1 to 3),
    // and what the error must say. Other tests check lines further apart.
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Demo", "pipelines": [50], "stage": "deploy_demo" } ] }""",
        "p.json, line 4: \"deployments.targets[0]\" (web · Demo) names the environment \"Demo\", which \"environments\" does not list (it lists Test, Prod).")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s" }, { "app": "WEB", "environment": "test", "pipelines": [51], "stage": "s" } ] }""",
        "p.json, line 4: \"deployments.targets[1]\" (WEB · test) is a second target for WEB on test (the first is \"deployments.targets[0]\")")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "stage": "deploy_test" } ] }""",
        "p.json, line 4: \"deployments.targets[0]\" (web · Test) names the stage \"deploy_test\" without a pipeline: add \"pipelines\"")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [], "stage": "deploy_test" } ] }""",
        "names the stage \"deploy_test\" without a pipeline")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [0], "stage": "s" } ] }""",
        "p.json, line 4: \"deployments.targets[0].pipelines\" (web · Test) needs pipeline ids above 0.")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50] } ] }""",
        "(web · Test) has no \"stage\"")]
    [Arguments("deployments", """{ "targets": [ { "environment": "Test", "pipelines": [50], "stage": "s" } ] }""",
        "p.json, line 4: \"deployments.targets[0]\" has no \"app\"")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "pipelines": [50], "stage": "s" } ] }""",
        "(web) has no \"environment\"")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "runs": 0 } ] }""",
        "\"deployments.targets[0].runs\" (web · Test) must be above 0.")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "source": "folder" } ] }""",
        "p.json, line 4: \"deployments.targets[0].source\" has a value of the wrong type")]
    [Arguments("deployments", """{ "targets": [] }""", "p.json, line 4: \"deployments\" has no \"targets\"")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s" } ], "deploy": { "modes": [] } }""",
        "\"deployments.deploy\" needs a \"pipeline\" above 0")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s" } ], "deploy": { "pipeline": 50, "modes": [ { "name": "Release", "ref": "tag", "environments": ["Staging"] } ] } }""",
        "\"deployments.deploy.modes[0].environments\" (Release) names the environment \"Staging\"")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s" } ], "deploy": { "pipeline": 50, "modes": [ { "name": "Release", "ref": "main" } ] } }""",
        "(Release) needs a \"ref\": \"tag\"")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s" } ], "deploy": { "pipeline": 50, "parts": [ { "label": "API" } ] } }""",
        "\"deployments.deploy.parts[0]\" has no \"parameter\"")]
    [Arguments("deployments", """{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s" } ], "redeploy": { "pipeline": 53, "environmentParameter": "environment" } }""",
        "\"deployments.redeploy\" has no \"sourceRunParameter\"")]
    [Arguments("versioning", """{ "repository": "orders-api", "tag": "v{major}.{minor}" }""",
        "p.json, line 4: \"versioning.tag\" \"v{major}.{minor}\" cannot be read: it has no {patch}.")]
    [Arguments("versioning", """{ "repository": "orders-api", "tag": "v{major}.{minor}.{build}" }""",
        "{build} is not a placeholder here")]
    [Arguments("versioning", """{ "repository": "orders-api", "tag": "v{major}.{minor}.{patch" }""",
        "is never closed")]
    [Arguments("versioning", """{ "repository": "orders-api", "tag": "v{major}{minor}.{patch}" }""",
        "{minor} follows another placeholder with nothing between them")]
    [Arguments("versioning", """{ "repository": "orders-api", "tag": "v{major}.{minor}.{patch}", "releaseBranch": "release/{major}.{patch}" }""",
        "\"versioning.releaseBranch\" \"release/{major}.{patch}\" cannot be read: {patch} is not a placeholder here; use {major}, {minor}")]
    [Arguments("versioning", """{ "repository": "orders-api", "tag": "{major}.{minor}.{patch}", "freezeWindowDays": [7, -3] }""",
        "\"versioning.freezeWindowDays\" must be two numbers")]
    [Arguments("versioning", """{ "tag": "{major}.{minor}.{patch}" }""", "p.json, line 4: \"versioning\" has no \"repository\"")]
    [Arguments("release", """{ "prodDay": "someday" }""", "p.json, line 4: \"release.prodDay\" must be a weekday, such as \"monday\", not \"someday\".")]
    [Arguments("release", """{ "freezeFallback": "monday" }""", "\"release.freezeFallback\" must be a weekday of the sprint's last week")]
    public async Task A_bad_section_says_which_line_and_what(string section, string value, string expected)
    {
        var json = "{ \"organizationUrl\": \"https://dev.azure.com/o\",\n"
            + "  \"environments\": [ { \"name\": \"Test\" },\n"
            + "                    { \"name\": \"Prod\" } ],\n"
            + $"  \"{section}\": {value}\n}}";

        var ok = ProfileReader.TryRead(json, "p.json", out _, out var error);

        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains(expected);
    }

    [Test]
    [Arguments("""[ { "name": "Test" }, { "name": "test" } ]""", "p.json, line 5: \"environments[1]\" (test) repeats \"environments[0]\"")]
    [Arguments("""[ { "name": "Test", "colour": "#E07B3" } ]""", "p.json, line 4: \"environments[0].colour\" (Test) must look like \"#E07B39\", not \"#E07B3\".")]
    [Arguments("""[ { "name": "Test", "stageIdentifier": "deploy_test" } ]""", "p.json, line 4: \"environments[0]\" (Test) names the stage \"deploy_test\" without a pipeline")]
    [Arguments("""[ { "name": "Test", "pipelineId": 31 } ]""", "(Test) has no \"stageIdentifier\"")]
    [Arguments("""[ { "name": "Test", "workItemField": " " } ]""", "\"environments[0].workItemField\" (Test) is empty")]
    [Arguments("""[ { "colour": "#E07B39" } ]""", "p.json, line 4: \"environments[0]\" has no \"name\".")]
    public async Task A_bad_environment_says_which_line_and_what(string environments, string expected)
    {
        var json = "{ \"organizationUrl\": \"https://dev.azure.com/o\",\n  \"environments\":\n"
            + environments.Replace("[ {", "[\n {", StringComparison.Ordinal).Replace("}, {", "},\n {", StringComparison.Ordinal) + "\n}";

        var ok = ProfileReader.TryRead(json, "p.json", out _, out var error);

        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains(expected);
    }

    [Test]
    public async Task Comments_and_trailing_commas_do_not_move_the_lines()
    {
        var json = """
            {
              // the organisation
              "organizationUrl": "https://dev.azure.com/o", /* trailing */
              "environments": [ { "name": "Test" }, ],
              "deployments": {
                "targets": [
                  // a comment line
                  { "app": "web", "environment": "Prod", "pipelines": [50], "stage": "s", },
                ],
              },
            }
            """;

        var ok = ProfileReader.TryRead(json, "p.json", out _, out var error);

        await Assert.That(ok).IsFalse();
        await Assert.That(error).StartsWith("p.json, line 8: \"deployments.targets[0]\" (web · Prod)");
    }

    [Test]
    public async Task The_example_profile_and_the_default_fixtures_carry_the_same_sections()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "profiles", "example.profile.json");
        await Assert.That(ProfileReader.TryReadFile(path, out var example, out var error)).IsTrue();
        await Assert.That(error).IsNull();
        using var fixtures = new DevOpsDeck.App.Tests.Support.DefaultFixtures();
        var connection = fixtures.Connection.Profile;
        var fromExample = example!.ConnectionProfile;

        await Assert.That(connection.Targets.Select(t => (t.Key, t.Stage, string.Join(',', t.Pipelines))))
            .IsEquivalentTo(fromExample.Targets.Select(t => (t.Key, t.Stage, string.Join(',', t.Pipelines))), CollectionOrdering.Matching);
        await Assert.That(connection.EnvironmentList).IsEquivalentTo(fromExample.EnvironmentList, CollectionOrdering.Matching);
        await Assert.That(connection.Versioning!.Tag).IsEqualTo(fromExample.Versioning!.Tag);
        await Assert.That(connection.Deployments!.Deploy!.Pipeline).IsEqualTo(51);
        await Assert.That(connection.Deployments.Redeploy!.Pipeline).IsEqualTo(53);
        await Assert.That(connection.Target("orders-api/Prod")!.Stage).IsEqualTo("deploy_prod");
        await Assert.That(connection.Target("web/Test")!.Pipelines).IsEquivalentTo([50]);
        await Assert.That(connection.IsProduction("Prod")).IsTrue();
    }

    private const string Target = """{ "app": "web", "environment": "Test", "pipelines": [50], "stage": "s" }""";

    [Test]
    public async Task When_reads_as_one_map_or_a_list_of_maps_and_the_older_map_means_the_same()
    {
        var one = Read("""{ "organizationUrl": "https://dev.azure.com/o", "environments": [ { "name": "Test" } ], "deployments": { "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "when": { "deployApi": "true", "region": "eu" } } ] } }""");
        var list = Read("""{ "organizationUrl": "https://dev.azure.com/o", "environments": [ { "name": "Test" } ], "deployments": { "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "when": [ { "deployApi": "true" }, { "deployWeb": "true", "region": "eu" } ] } ] } }""");

        var map = one.ConnectionProfile.Targets.Single().When!;
        await Assert.That(map.Count).IsEqualTo(1);
        await Assert.That(map[0].Select(p => $"{p.Key}={p.Value}")).IsEquivalentTo(["deployApi=true", "region=eu"], CollectionOrdering.Matching);
        var groups = list.ConnectionProfile.Targets.Single().When!;
        await Assert.That(groups.Select(g => string.Join(",", g.Select(p => $"{p.Key}={p.Value}"))))
            .IsEquivalentTo(["deployApi=true", "deployWeb=true,region=eu"], CollectionOrdering.Matching);

        // Saved with the connection and read back, each keeps its form: one map stays a map.
        var info = SettingsJsonContextInfo();
        var savedOne = Compact(System.Text.Json.JsonSerializer.Serialize(one.ConnectionProfile.Targets.Single(), info));
        var savedList = Compact(System.Text.Json.JsonSerializer.Serialize(list.ConnectionProfile.Targets.Single(), info));
        await Assert.That(savedOne).Contains("\"when\":{\"deployApi\":\"true\",\"region\":\"eu\"}");
        await Assert.That(savedList).Contains("\"when\":[{\"deployApi\":\"true\"},{\"deployWeb\":\"true\",\"region\":\"eu\"}]");
        var back = System.Text.Json.JsonSerializer.Deserialize(savedList, info)!;
        await Assert.That(back.When!.Count).IsEqualTo(2);
    }

    private static string Compact(string json) => string.Concat(json.Where(c => !char.IsWhiteSpace(c)));

    private static System.Text.Json.Serialization.Metadata.JsonTypeInfo<DeployTarget> SettingsJsonContextInfo() =>
        DevOpsDeck.App.Shared.Settings.SettingsJsonContext.Default.DeployTarget;

    [Test]
    public async Task The_newer_deployments_properties_read()
    {
        var profile = Read("""
            {
              "organizationUrl": "https://dev.azure.com/o",
              "environments": [ { "name": "Test" }, { "name": "Prod", "production": true } ],
              "deployments": {
                "targets": [
                  { "app": "api", "environment": "Test", "pipelines": [51, 53], "stage": "deploy_test" },
                  { "app": "indexer", "environment": "Test", "pipelines": [54], "stage": "deploy_test" },
                  { "app": "indexer", "environment": "Prod", "pipelines": [54], "stage": "deploy_prod" }
                ],
                "parameterDefaults": { "deployApi": "true", "deployWeb": "true" },
                "pipelineParameterDefaults": [ { "pipeline": 53, "parameters": { "DEPLOYWEB": "false" } } ],
                "deploy": {
                  "pipeline": 51,
                  "modes": [ { "name": "Release", "ref": "tag" }, { "name": "Docs", "ref": "tag", "parts": [ { "parameter": "apiReference" } ] },
                             { "name": "Bare", "ref": "tag", "parts": [] } ],
                  "parts": [ { "parameter": "deployApi" } ]
                },
                "appDeploys": [
                  { "app": "indexer", "pipeline": 54, "environments": ["Test"] },
                  { "app": "INDEXER", "pipeline": 56, "environments": ["Prod"],
                    "redeploy": { "pipeline": 57, "environmentParameter": "environment", "sourceRunParameter": "redeployOf" } }
                ]
              }
            }
            """);
        var settings = profile.ConnectionProfile.Deployments!;

        // Defaults per pipeline: its own value wins (ignoring case), the shared map fills the rest.
        await Assert.That(settings.DefaultsFor(53)!.Select(p => $"{p.Key}={p.Value}")).IsEquivalentTo(["deployApi=true", "DEPLOYWEB=false"], CollectionOrdering.Any);
        await Assert.That(settings.DefaultsFor(51)).IsSameReferenceAs(settings.ParameterDefaults);

        // A mode's own parts, none, or the shared ones.
        var deploy = settings.Deploy!;
        await Assert.That(deploy.PartsOf(deploy.Modes![0]).Select(p => p.Parameter)).IsEquivalentTo(["deployApi"]);
        await Assert.That(deploy.PartsOf(deploy.Modes[1]).Select(p => p.Parameter)).IsEquivalentTo(["apiReference"]);
        await Assert.That(deploy.PartsOf(deploy.Modes[2])).IsEmpty();

        // An app's own pipeline, per environment; its redeploy is found by its pipeline.
        var test = profile.ConnectionProfile.Target("indexer/Test")!;
        var prod = profile.ConnectionProfile.Target("indexer/Prod")!;
        await Assert.That(settings.AppDeployOf(test)!.Pipeline).IsEqualTo(54);
        await Assert.That(settings.AppDeployOf(prod)!.Pipeline).IsEqualTo(56);
        await Assert.That(settings.AppDeployOf(profile.ConnectionProfile.Target("api/Test")!)).IsNull();
        await Assert.That(settings.RedeployFor(57)!.SourceRunParameter).IsEqualTo("redeployOf");
        await Assert.That(settings.RedeployFor(53)).IsNull();
    }

    [Test]
    [Arguments($$"""{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "when": [] } ] }""",
        "p.json, line 4: \"deployments.targets[0].when\" (web · Test) is an empty list")]
    [Arguments($$"""{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "when": [ { "a": "1" }, { } ] } ] }""",
        "\"deployments.targets[0].when[1]\" (web · Test) is an empty group")]
    [Arguments($$"""{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "when": [ { "a": "1" }, { "": "1" } ] } ] }""",
        "\"deployments.targets[0].when[1]\" (web · Test) has a parameter without a name")]
    [Arguments($$"""{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "when": [ { "a": 1 } ] } ] }""",
        "p.json, line 4: \"deployments.targets[0].when\" has a value of the wrong type")]
    [Arguments($$"""{ "targets": [ { "app": "web", "environment": "Test", "pipelines": [50], "stage": "s", "when": "a" } ] }""",
        "p.json, line 4: \"deployments.targets[0].when\" has a value of the wrong type")]
    [Arguments($$"""{ "targets": [ {{Target}} ], "pipelineParameterDefaults": [ { "parameters": { "a": "1" } } ] }""",
        "\"deployments.pipelineParameterDefaults[0]\" needs a \"pipeline\" above 0")]
    [Arguments($$"""{ "targets": [ {{Target}} ], "pipelineParameterDefaults": [ { "pipeline": 5 }, { "pipeline": 5 } ] }""",
        "\"deployments.pipelineParameterDefaults[1]\" repeats pipeline 5")]
    [Arguments($$"""{ "targets": [ {{Target}} ], "deploy": { "pipeline": 50, "modes": [ { "name": "Docs", "ref": "tag", "parts": [ { "label": "x" } ] } ] } }""",
        "\"deployments.deploy.modes[0].parts[0]\" has no \"parameter\"")]
    [Arguments($$"""{ "targets": [ {{Target}} ], "appDeploys": [ { "pipeline": 54 } ] }""",
        "\"deployments.appDeploys[0]\" has no \"app\"")]
    [Arguments($$"""{ "targets": [ {{Target}} ], "appDeploys": [ { "app": "indexer", "pipeline": 54 } ] }""",
        "(indexer) names the app \"indexer\", which no target in \"deployments.targets\" has.")]
    [Arguments($$"""{ "targets": [ {{Target}} ], "appDeploys": [ { "app": "web" } ] }""",
        "\"deployments.appDeploys[0]\" (web) needs a \"pipeline\" above 0")]
    [Arguments($$"""{ "targets": [ {{Target}} ], "appDeploys": [ { "app": "web", "pipeline": 54, "environments": ["Staging"] } ] }""",
        "(web) names the environment \"Staging\"")]
    [Arguments($$"""{ "targets": [ {{Target}} ], "appDeploys": [ { "app": "web", "pipeline": 54 }, { "app": "WEB", "pipeline": 55, "environments": ["Test"] } ] }""",
        "\"deployments.appDeploys[1]\" (WEB) deploys WEB on Test as \"deployments.appDeploys[0]\" does")]
    [Arguments($$"""{ "targets": [ {{Target}} ], "appDeploys": [ { "app": "web", "pipeline": 54, "redeploy": { "pipeline": 55, "environmentParameter": "environment" } } ] }""",
        "\"deployments.appDeploys[0].redeploy\" has no \"sourceRunParameter\"")]
    // A mode offered on the app's shared-pipeline Test must not deploy its own-pipeline Prod.
    [Arguments($$"""{ "targets": [ {{Target}}, { "app": "web", "environment": "Prod", "pipelines": [50, 54], "stage": "p" } ], "deploy": { "pipeline": 50, "modes": [ { "name": "Release", "ref": "tag", "environments": ["Test", "Prod"] } ] }, "appDeploys": [ { "app": "web", "pipeline": 54, "environments": ["Prod"] } ] }""",
        "\"deployments.appDeploys[0]\" (web) deploys web on Prod with its own pipeline, but the deploy mode \"Release\" deploys Test and Prod in one run")]
    // One redeploy pipeline, two sets of parameter names, would read runs with the wrong names.
    [Arguments($$"""{ "targets": [ {{Target}} ], "redeploy": { "pipeline": 55, "environmentParameter": "environment", "sourceRunParameter": "redeployOf" }, "appDeploys": [ { "app": "web", "pipeline": 54, "redeploy": { "pipeline": 55, "environmentParameter": "env", "sourceRunParameter": "redeployOf" } } ] }""",
        "\"deployments.appDeploys[0].redeploy\" (web) uses pipeline 55 as \"deployments.redeploy\" does, with other parameter names")]
    public async Task A_bad_newer_property_says_which_line_and_what(string value, string expected)
    {
        var json = "{ \"organizationUrl\": \"https://dev.azure.com/o\",\n"
            + "  \"environments\": [ { \"name\": \"Test\" },\n"
            + "                    { \"name\": \"Prod\" } ],\n"
            + $"  \"deployments\": {value}\n}}";

        var ok = ProfileReader.TryRead(json, "p.json", out _, out var error);

        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains(expected);
        await Assert.That(error).StartsWith("p.json, line ");
    }

    [Test]
    public async Task A_connection_kept_without_its_text_is_rebuilt_with_the_newer_properties()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "profiles", "example.profile.json");
        await Assert.That(ProfileReader.TryReadFile(path, out var example, out _)).IsTrue();
        var kept = example!.ConnectionProfile.Deployments!;

        var text = ProfileDocument.Write(ProfileDocument.FromConnection(example.ConnectionProfile, "https://dev.azure.com/fabrikam-sample", "Sample Project", "Sample Project Team"));
        var rebuilt = Read(text).ConnectionProfile.Deployments!;

        static string Groups(DeployTarget t) => string.Join(" | ", (t.When ?? []).Select(g => string.Join(",", g.Select(p => $"{p.Key}={p.Value}"))));
        await Assert.That(rebuilt.Targets!.Select(Groups)).IsEquivalentTo(kept.Targets!.Select(Groups), CollectionOrdering.Matching);
        await Assert.That(text).Contains("\"when\": {");
        await Assert.That(text).Contains("\"when\": [");
        await Assert.That(rebuilt.PipelineParameterDefaults!.Single().Pipeline).IsEqualTo(53);
        await Assert.That(rebuilt.DefaultsFor(53)!["deployWeb"]).IsEqualTo("false");
        await Assert.That(rebuilt.AppDeploys).IsEquivalentTo(kept.AppDeploys!, CollectionOrdering.Matching);
        await Assert.That(rebuilt.Deploy!.Modes!.Select(m => m.Parts?.Count)).IsEquivalentTo(kept.Deploy!.Modes!.Select(m => m.Parts?.Count), CollectionOrdering.Matching);
        await Assert.That(rebuilt.Deploy.Modes![2].Parts!.Single()).IsEqualTo(new DeployPart("includeApiReference", "API reference"));
    }

    [Test]
    public async Task A_mode_that_offers_branches_reads_and_is_written_back_the_same()
    {
        const string Modes = """
            { "organizationUrl": "https://dev.azure.com/o", "environments": [ { "name": "Test" } ],
              "deployments": {
                "targets": [ { "app": "api", "environment": "Test", "pipelines": [51], "stage": "s" } ],
                "deploy": { "pipeline": 51, "modes": [
                  { "name": "Release", "ref": "tag" },
                  { "name": "Main", "ref": "refs/heads/main" },
                  { "name": "Trial", "ref": "branch", "branches": ["main", "feature/*"], "defaultBranch": "main", "environments": ["Test"] },
                  { "name": "Either", "ref": "any", "branches": ["release/*"] } ] } } }
            """;
        var modes = Read(Modes).ConnectionProfile.Deployments!.Deploy!.Modes!;

        await Assert.That(modes.Select(m => (m.OffersVersions, m.OffersBranches))).IsEquivalentTo(
            [(true, false), (false, false), (false, true), (true, true)], CollectionOrdering.Matching);
        await Assert.That(modes[2].Branches!).IsEquivalentTo(["main", "feature/*"], CollectionOrdering.Matching);
        await Assert.That(modes[2].DefaultBranch).IsEqualTo("main");
        await Assert.That(modes[3].DefaultBranch).IsNull();

        var written = Written(Read(Modes));
        await Assert.That(Written(Read(written))).IsEqualTo(written);
        await Assert.That(written.Split("\"branches\"").Length - 1).IsEqualTo(2);
        await Assert.That(written.Split("\"defaultBranch\"").Length - 1).IsEqualTo(1);
    }

    [Test]
    public async Task A_profile_without_branch_modes_is_written_without_a_word_about_them()
    {
        foreach (var json in new[] { Full, Older })
        {
            var written = Written(Read(json));

            await Assert.That(Written(Read(written))).IsEqualTo(written);
            await Assert.That(written).DoesNotContain("ranch\":\u0020null");
            await Assert.That(written).DoesNotContain("\"branches\"");
            await Assert.That(written).DoesNotContain("\"defaultBranch\"");
        }

        await Assert.That(Written(Read(Full))).Contains("\"ref\": \"tag\"");
        await Assert.That(Written(Read(Full))).Contains("\"ref\": \"refs/heads/main\"");
    }

    [Test]
    [Arguments("""{ "name": "Trial", "ref": "branch" }""",
        "\"deployments.deploy.modes[0]\" (Trial) offers branches, so it needs \"branches\": those it allows")]
    [Arguments("""{ "name": "Trial", "ref": "any", "branches": [] }""", "(Trial) offers branches, so it needs \"branches\"")]
    [Arguments("""{ "name": "Trial", "ref": "branch", "branches": ["main", "refs/heads/x"] }""",
        "\"deployments.deploy.modes[0].branches\" (Trial): \"refs/heads/x\" is a full ref")]
    [Arguments("""{ "name": "Trial", "ref": "branch", "branches": ["my branch"] }""", "\"my branch\" cannot be a branch's name")]
    [Arguments("""{ "name": "Trial", "ref": "branch", "branches": ["feature/*"], "defaultBranch": "main" }""",
        "\"deployments.deploy.modes[0].defaultBranch\" (Trial) starts at \"main\", which its \"branches\" do not allow.")]
    [Arguments("""{ "name": "Trial", "ref": "branch", "branches": ["feature/*"], "defaultBranch": "feature/*" }""", "which its \"branches\" do not allow.")]
    [Arguments("""{ "name": "Trial", "ref": "main" }""", "needs a \"ref\": \"tag\" (the version chosen), \"branch\" (a branch chosen), \"any\" (either) or a full ref")]
    public async Task A_bad_branch_mode_says_which_line_and_what(string mode, string expected)
    {
        var json = "{ \"organizationUrl\": \"https://dev.azure.com/o\", \"environments\": [ { \"name\": \"Test\" } ],\n"
            + $" \"deployments\": {{ \"targets\": [ {{ \"app\": \"api\", \"environment\": \"Test\", \"pipelines\": [51], \"stage\": \"s\" }} ],\n"
            + $" \"deploy\": {{ \"pipeline\": 51, \"modes\": [ {mode} ] }} }} }}";

        await Assert.That(ProfileReader.TryRead(json, "p.json", out _, out var error)).IsFalse();
        await Assert.That(error).Contains(expected);
        await Assert.That(error).StartsWith("p.json, line 3: ");
    }

    [Test]
    public async Task Branches_of_a_mode_that_offers_none_are_left_alone()
    {
        var profile = Read("""
            { "organizationUrl": "https://dev.azure.com/o", "environments": [ { "name": "Test" } ],
              "deployments": { "targets": [ { "app": "api", "environment": "Test", "pipelines": [51], "stage": "s" } ],
                "deploy": { "pipeline": 51, "modes": [ { "name": "Release", "ref": "tag", "branches": ["my branch"], "defaultBranch": "x" } ] } } }
            """);

        var mode = profile.ConnectionProfile.Deployments!.Deploy!.Modes!.Single();
        await Assert.That(mode.OffersBranches).IsFalse();
        await Assert.That(mode.AllowsBranch("x")).IsFalse();
        await Assert.That(Written(profile)).Contains("my branch");
    }

    private static string Written(Profile profile) =>
        ProfileDocument.Write(ProfileDocument.FromConnection(profile.ConnectionProfile, "https://dev.azure.com/o", "P", "T"));

    private static Profile Read(string json)
    {
        if (!ProfileReader.TryRead(json, "p.json", out var profile, out var error))
        {
            throw new InvalidOperationException(error);
        }

        return profile;
    }
}
