using System.Text;
using System.Text.RegularExpressions;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;

namespace DevOpsDeck.Phone.Tests.Support;

/// <summary>
/// The app with two projects of one organisation that have the same numbers in both: the invented one, and its twin, whose titles all
/// begin with "Twin". The invented one is shown.
/// </summary>
internal sealed class TwoProjects : IDisposable
{
    internal const string Twins = "Twin Project";

    internal static readonly Guid Sample = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
    internal static readonly Guid Twin = Guid.Parse("7a3c1e00-0000-4000-8000-000000000101");

    // Of the session that was opened last.
    private TwinNetwork? _last;

    private TwoProjects(Wire over, TimeProvider? time) => Phone = new InventedApp(
        startsConnected: true,
        network: inner => over.Around(_last = new TwinNetwork(inner)),
        environment: e => time is null ? e : e with { Time = time });

    internal InventedApp Phone { get; }

    internal PhoneApp App => Phone.App;

    internal PhoneSession Session => App.Session!;

    internal static async Task<TwoProjects> OpenAsync(Wire? wire = null, TimeProvider? time = null)
    {
        var both = new TwoProjects(wire ?? new Wire(), time);
        await both.App.StartAsync();
        await both.App.SaveAsync(both.Phone.Invented.Connection with { Project = Twins, ProjectId = Twin, Team = "Twin Project Team" }, InventedAzureDevOps.Token);
        await both.ToAsync(Sample);
        return both;
    }

    /// <summary>Goes to a project, which has to work.</summary>
    internal async Task ToAsync(Guid project)
    {
        await Assert.That(await App.Projects.SwitchAsync(project)).IsTrue().Because(App.Projects.Problem ?? "no reason");
        await Assert.That(Session.Saved.ProjectId).IsEqualTo(project);
        _last!.IsTwin = project == Twin;
    }

    public void Dispose() => Phone.Dispose();

    // One for each session, so that it answers as its project also where the address names none, as the read of work items does.
    private sealed class TwinNetwork(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private const string Name = "Sample Project";

        internal bool IsTwin { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var address = request.RequestUri!.AbsoluteUri;
            IsTwin |= address.Contains("Twin%20Project", StringComparison.Ordinal) || address.Contains($"{Twin:D}", StringComparison.OrdinalIgnoreCase);
            if (!IsTwin)
            {
                return await base.SendAsync(request, cancellationToken);
            }

            request.RequestUri = new Uri(address.Replace("Twin%20Project", "Sample%20Project", StringComparison.Ordinal).Replace($"{Twin:D}", $"{Sample:D}", StringComparison.OrdinalIgnoreCase));
            if (request.Content is { Headers.ContentType.MediaType: "application/json" or "application/json-patch+json" } sent)
            {
                var asked = await sent.ReadAsStringAsync(cancellationToken);
                request.Content = new StringContent(asked.Replace(Twins, Name, StringComparison.Ordinal), Encoding.UTF8, sent.Headers.ContentType.MediaType!);
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                text = Regex.Replace(text, "(\"(?:title|System\\.Title|buildNumber)\":\\s*\")", "$1Twin ", RegexOptions.CultureInvariant)
                    .Replace(Name, Twins, StringComparison.Ordinal).Replace($"{Sample:D}", $"{Twin:D}", StringComparison.Ordinal);
                response.Content = new StringContent(text, Encoding.UTF8, "application/json");
            }

            return response;
        }
    }
}
