using DevOpsDeck.App.Features.Pipelines;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>What a run's expanded YAML says of its stages: read with certainty, or not at all.</summary>
public class StageYamlTests
{
    private static StageYaml Read(string yaml) => StageYamlReader.Read(yaml.ReplaceLineEndings("\n").Split('\n'));

    private static string Said(string yaml) => Read(yaml) switch
    {
        DeclaredStages read => string.Join("; ", read.Stages.Select(s => $"{s.Name}<{string.Join(",", s.WaitsFor)}")),
        NoStagesRead none => none.Reason.ToString(),
    };

    [Test]
    public async Task A_stage_without_dependsOn_waits_for_the_one_before_it_and_the_first_for_nothing()
    {
        await Assert.That(Said("""
            stages:
            - stage: build
              jobs: []
            - stage: test
            - stage: deploy
              displayName: Deploy
            """)).IsEqualTo("build<; test<build; deploy<test");
    }

    [Test]
    public async Task Every_form_of_dependsOn_is_read()
    {
        await Assert.That(Said("""
            trigger: none
            stages:
              - stage: a # the first
                dependsOn: []
              - stage: "b"
                dependsOn: a
              - stage: c
                dependsOn: [ a, 'b' ]   # both
              - stage: d
                dependsOn:
                - c
                - "a"
              - stage: e
                dependsOn:
                  - d
            variables:
              name: value
            """)).IsEqualTo("a<; b<a; c<a,b; d<c,a; e<d");
    }

    [Test]
    public async Task Only_the_stages_own_keys_count_whatever_stands_deeper()
    {
        await Assert.That(Said("""
            stages:
            - stage: build
              jobs:
              - job: a
                dependsOn: nothing
                steps:
                - script: |
                    stages:
                    - stage: nobody
                      dependsOn: [ x
                    dependsOn: &anchor *alias
                    # done
              condition: and(succeeded(), ne(variables['x'], 'dependsOn'))
            - stage: deploy
              jobs:
              - job: b
                steps:
                - script: |
                     - stage: nobody either
              dependsOn: build
            """)).IsEqualTo("build<; deploy<build");
    }

    [Test]
    [Arguments("jobs: []", "NoStages")]
    [Arguments("stages: []", "UnknownForm")]
    [Arguments("stages: *all", "AnchorOrAlias")]
    [Arguments("stages:", "UnknownForm")]
    [Arguments("stages:\n  name: x", "UnknownForm")]
    [Arguments("stages:\n- job: x", "UnknownForm")]
    [Arguments("stages:\n- *stage", "AnchorOrAlias")]
    [Arguments("stages:\n- stage: &first a", "AnchorOrAlias")]
    [Arguments("stages:\n- stage: a\n  <<: *common", "AnchorOrAlias")]
    [Arguments("stages:\n- stage: a\n  dependsOn: *x", "AnchorOrAlias")]
    [Arguments("stages:\n- stage: a\n- stage: A", "NameTwice")]
    [Arguments("stages:\n- stage: a\n  dependsOn: gone", "UnknownName")]
    [Arguments("stages:\n- stage: a\n  dependsOn: b\n- stage: b", "Cycle")]
    [Arguments("stages:\n- stage: a\n  dependsOn: a", "Cycle")]
    [Arguments("stages:\n- stage: a\n  DependsOn: []", "UnknownForm")]
    [Arguments("stages:\n- stage: a\n  \"dependsOn\": []", "UnknownForm")]
    [Arguments("stages:\n- stage: a\n  dependsOn: [b\n  c]", "UnknownForm")]
    [Arguments("stages:\n- stage: a\n  dependsOn:\n  jobs: []", "UnknownForm")]
    [Arguments("stages:\n- stage: a\n  displayName: \"over\n  two lines\"", "UnknownForm")]
    [Arguments("stages:\n- stage: ${{ parameters.name }}", "UnknownForm")]
    [Arguments("stages:\n- stage: a\n  dependsOn: []\n  dependsOn: []", "UnknownForm")]
    [Arguments("stages:\n- stage: a\nstages:\n- stage: b", "UnknownForm")]
    [Arguments("stages:\n    - stage: a\n  other: x", "UnknownForm")]
    [Arguments("stages:\n- stage: a\n\tdependsOn: []", "UnknownForm")]
    [Arguments("stages:\n- stage: a\n  \tdependsOn: []", "UnknownForm")]
    [Arguments("stages:\n- stage: a\n  dependsOn:\n  \t- a", "UnknownForm")]
    public async Task What_it_does_not_know_gives_no_answer(string yaml, string reason) => await Assert.That(Said(yaml)).IsEqualTo(reason);
}
