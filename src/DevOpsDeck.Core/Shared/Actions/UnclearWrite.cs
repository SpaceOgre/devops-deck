using System.Globalization;
using System.Net;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>A write that may have been carried out although it failed (<see cref="AdoApiException.WriteMayHaveArrived"/>), in words.</summary>
public static class UnclearWrite
{
    /// <summary>Why it is not known whether a write was carried out, in words that follow a colon.</summary>
    public static string WhyNotKnown(AdoApiException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex.StatusCode is not { } status ? "no answer came back"
            : ex.WriteWasAccepted ? "Azure DevOps accepted it, but its answer could not be read"
            : status == HttpStatusCode.RequestTimeout ? "the request timed out"
            : $"Azure DevOps answered with an error of its own (HTTP {((int)status).ToString(CultureInfo.InvariantCulture)})";
    }
}
