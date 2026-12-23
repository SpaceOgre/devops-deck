using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A project, as <c>_apis/projects</c> lists it.</summary>
/// <param name="Id">The project id.</param>
/// <param name="Name">The project name.</param>
/// <param name="Description">The description, if any.</param>
/// <param name="Url">The REST URL of the project.</param>
/// <param name="State">The project's state; <see cref="ProjectState.WellFormed"/> for a usable project.</param>
/// <param name="Revision">The project revision.</param>
/// <param name="Visibility">Who can see the project.</param>
/// <param name="LastUpdateTime">When the project was last changed.</param>
public sealed record TeamProjectReference(
    Guid Id,
    string Name,
    string? Description,
    string? Url,
    ProjectState State,
    long Revision,
    ProjectVisibility Visibility,
    DateTimeOffset? LastUpdateTime);

/// <summary>A project's state. Numbers as in Azure DevOps's <c>ProjectState</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<ProjectState>))]
public enum ProjectState
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -100,

    /// <summary>Being created.</summary>
    New = 0,

    /// <summary>Created and usable.</summary>
    WellFormed = 1,

    /// <summary>Being deleted.</summary>
    Deleting = 2,

    /// <summary>Queued for creation.</summary>
    CreatePending = 3,

    /// <summary>Deleted.</summary>
    Deleted = 4,
}

/// <summary>Who can see a project. Numbers as in Azure DevOps's <c>ProjectVisibility</c>.</summary>
[JsonConverter(typeof(TolerantEnumConverter<ProjectVisibility>))]
public enum ProjectVisibility
{
    /// <summary>A value this client does not know.</summary>
    Unknown = -100,

    /// <summary>Only project members.</summary>
    Private = 0,

    /// <summary>Everyone in the organisation (enterprise visibility).</summary>
    Organization = 1,

    /// <summary>Anyone, signed in or not.</summary>
    Public = 2,
}
