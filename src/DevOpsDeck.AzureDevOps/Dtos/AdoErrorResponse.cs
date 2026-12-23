namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>The JSON error body Azure DevOps sends with most 4xx and 5xx responses.</summary>
/// <param name="Message">A readable message, for example <c>TF200016: The following project does not exist: …</c>.</param>
/// <param name="TypeKey">The server exception type, for example <c>ProjectDoesNotExistWithNameException</c>.</param>
/// <param name="TypeName">The full server exception type name.</param>
/// <param name="ErrorCode">A numeric error code, often 0.</param>
/// <param name="EventId">The server event id.</param>
public sealed record AdoErrorResponse(
    string? Message,
    string? TypeKey,
    string? TypeName,
    int ErrorCode,
    int EventId);
