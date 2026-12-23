using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// The body of Runs - Run Pipeline (<c>RunPipelineParameters</c>), with only what Deploy and Redeploy send. Built by
/// <see cref="PipelinesClient.RunBody"/>, so the confirm dialog shows exactly what is sent.
/// </summary>
/// <param name="PreviewRun">
/// True for the dry run: "don't actually create a new run. Instead, return the final YAML document after parsing
/// templates." Left out of a real run's body.
/// </param>
/// <param name="Resources">The ref the pipeline's own repository runs at: <c>resources.repositories.self.refName</c>.</param>
/// <param name="TemplateParameters">The YAML parameters' values, as text, in the order given.</param>
/// <param name="Variables">Variables set at queue time, by name (Run new: only those the user changed); null for none.</param>
public sealed record RunPipelineParameters(
    bool? PreviewRun,
    RunResourcesParameters? Resources,
    IReadOnlyDictionary<string, string>? TemplateParameters,
    IReadOnlyDictionary<string, RunVariable>? Variables = null);

/// <summary>A variable's value for one run (<c>Variable</c>); Run new never sends a secret one.</summary>
/// <param name="Value">The value.</param>
public sealed record RunVariable(string Value);

/// <summary>The resources of a run; only repositories are sent.</summary>
/// <param name="Repositories">By resource name: <c>self</c> is the pipeline's own repository.</param>
public sealed record RunResourcesParameters(IReadOnlyDictionary<string, RepositoryResourceParameters>? Repositories);

/// <summary>A repository resource of a run.</summary>
/// <param name="RefName">The ref to run at: <c>refs/tags/v2.8.0</c> or <c>refs/heads/main</c>.</param>
/// <param name="Version">The commit to run at, or null (left out): the ref's latest. See <see cref="PipelinesClient.RunBody"/>.</param>
public sealed record RepositoryResourceParameters(string? RefName, string? Version = null);

/// <summary>
/// The answer of Runs - Run Pipeline (<c>Run</c>), only what tells a run created, or a dry run that passed, from anything
/// else. A dry run's answer carries <see cref="FinalYaml"/>; whether it also carries an id is not documented.
/// </summary>
/// <param name="Id">The run's id (the build id).</param>
/// <param name="Name">The run's name (<c>20261214.3</c>).</param>
/// <param name="State">In progress, completed, …</param>
/// <param name="FinalYaml">The YAML after templates were expanded: what a dry run gives back.</param>
/// <param name="Pipeline">The pipeline the run belongs to (its id and name), when sent.</param>
/// <param name="Resources">What it runs at, when sent: <c>resources.repositories.self</c> with its <c>version</c> (the commit).</param>
public sealed record PipelineRun(
    int Id,
    string? Name,
    PipelineRunState State,
    string? FinalYaml,
    PipelineReference? Pipeline = null,
    RunResourcesParameters? Resources = null)
{
    /// <summary>The commit of the pipeline's own repository it runs at, or null when the answer does not say.</summary>
    [JsonIgnore]
    public string? SelfVersion => Resources?.Repositories?.GetValueOrDefault(PipelinesClient.SelfRepository)?.Version;
}

/// <summary>A run's pipeline as Runs - Run Pipeline names it.</summary>
/// <param name="Id">The pipeline's id (the build definition's).</param>
/// <param name="Name">Its name.</param>
public sealed record PipelineReference(int Id, string? Name);

/// <summary>A run's state (<c>RunState</c>). Numbers as in Azure DevOps's SDK.</summary>
[JsonConverter(typeof(TolerantEnumConverter<PipelineRunState>))]
public enum PipelineRunState
{
    /// <summary>A value this client does not know (also <c>unknown</c> as sent).</summary>
    Unknown = 0,

    /// <summary>Running.</summary>
    InProgress = 1,

    /// <summary>Being cancelled.</summary>
    Canceling = 2,

    /// <summary>Finished.</summary>
    Completed = 4,
}
