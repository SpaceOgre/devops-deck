using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// A read by id is of the project asked in, or it is refused. When both ids are known the id alone decides: a name may
/// have changed since it was saved, or be another project's by now. An answer that names no project is taken.
/// </summary>
internal static class AnsweredProject
{
    /// <param name="asked">The project asked in: its name or id.</param>
    /// <param name="askedId">Its id; <see cref="Guid.Empty"/> when not known.</param>
    /// <param name="answered">The project the answer names.</param>
    public static bool IsAsked(string asked, Guid askedId, GitProjectRef? answered)
    {
        if (answered?.Name is not { Length: > 0 } name)
        {
            return true;
        }

        if (askedId != Guid.Empty && answered.Id != Guid.Empty)
        {
            return answered.Id == askedId;
        }

        return string.Equals(name, asked, StringComparison.OrdinalIgnoreCase)
            || (Guid.TryParse(asked, out var id) && id == answered.Id);
    }

    public static void Check(string asked, Guid askedId, GitProjectRef? answered, string what)
    {
        if (!IsAsked(asked, askedId, answered))
        {
            throw new AdoApiException(AdoErrorKind.OtherProject, $"{what} is in {answered!.Name}, another project. Open it in the browser.");
        }
    }
}
