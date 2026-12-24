using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Requests;

namespace DevOpsDeck.Phone.Tests.Requests;

/// <summary>
/// The app only reads: the client methods its code names are exactly those <see cref="PhoneRequests"/> lists. Read from
/// the built assemblies, so whatever the source looks like, a call to a client method is seen.
/// </summary>
public sealed class PhoneRequestsTests
{
    /// <summary>
    /// Client methods that <c>DevOpsDeck.Core</c> calls for the desktop app and the phone never does (the handler
    /// refuses them on the phone). Reads, each: a write never belongs here.
    /// </summary>
    private static readonly string[] _coreOnlyReads =
    [
        "ApprovalsClient.GetAsync",
        "ApprovalsClient.GetCheckConfigurationAsync",
        "ApprovalsClient.GetCheckSuiteAsync",
        "ApprovalsClient.GetWithPermissionsAsync",
        "ApprovalsClient.ListPendingAsync",
        "BuildClient.GetLogTailAsync",
        "BuildClient.GetRunAsync",
        "BuildClient.GetTimelineAsync",
        "BuildClient.ListDefinitionRunsAsync",
        "BuildClient.ListDefinitionsAsync",
        "BuildClient.ListPipelineRunsAsync",
        "BuildClient.ListProjectRunsAsync",
        "BuildClient.ListRunsAsync",
        "BuildClient.ListRunsByIdAsync",
        "BuildClient.ListUnfinishedRunsAsync",
        "CoreClient.ListTeamMembersAsync",
        "GitClient.GetAnnotatedTagAsync",
        "GitClient.GetCommitRangeAsync",
        "GitClient.GetCommitsAsync",
        "GitClient.GetCommonCommitAsync",
        "GitClient.GetIterationChangesSinceAsync",
        "GitClient.ListAbandonedPullRequestsAsync",
        "GitClient.ListCommitsAsync",
        "GitClient.ListLabelsAsync",
        "GitClient.ListTagsAsync",
        "TestClient.GetCoverageModulesAsync",
        "TestClient.GetCoverageSummaryAsync",
        "TestClient.ListFailedResultsAsync",
        "TestClient.ListResultsAsync",
        "TestClient.ListRunsForBuildAsync",
        "WorkItemsClient.QueryArtifactUrisAsync",
    ];

    /// <summary>Members of the client library, of whatever type, that send nothing.</summary>
    private static readonly string[] _notRequests =
    [
        "AdoHttp.ReadBoundedAsync",
        "AdoHttp.WithoutRetries",
        "AdoOrganization.HostOf",
        "AdoOrganization.IsGraphAvatar",
        "AdoOrganization.IsIdentitiesRead",
        "AdoOrganization.IsSearch",
        "AdoOrganization.Owns",
        "AdoOrganization.TryParse",
        "AdoPath.Segment",
        "ArtifactUris.Commit",
        "ArtifactUris.TryParse",
        "Build.GetTemplateParameter",
        "BuildClient.DefinitionsText",
        "GitClient.IsObjectId",
        "GitRefs.Branch",
        "GitRefs.Tag",
        "GitVersionDescriptor.Branch",
        "GitVersionDescriptor.Commit",
        "WorkItem.GetString",
        "WorkItemsClient.WiqlLiteral",
    ];

    /// <summary>What a request and an answer are made of: nothing here sends.</summary>
    private static readonly string[] _messages =
        ["HttpContent", "HttpHeaders", "HttpMethod", "HttpRequestMessage", "HttpResponseHeaders", "HttpResponseMessage", "HttpVersion"];

    private static readonly Assembly _client = typeof(AdoHttp).Assembly;

    /// <summary>How every write of the clients is named; no read is.</summary>
    private static readonly string[] _writeVerbs =
    [
        "Add", "Remove", "Create", "Set", "Update", "Delete", "Cancel", "Retry", "Requeue", "Like", "Unlike", "Run", "Reorder",
        "Reactivate", "Patch", "Post", "Put", "Validate", "Preview", "Send",
    ];

    [Test]
    public async Task The_phones_code_calls_only_the_client_methods_in_the_list()
    {
        var called = ClientMethodsIn(typeof(PhoneRequests).Assembly.Location);
        await Assert.That(called.Except(Listed())).IsEmpty();
    }

    [Test]
    public async Task The_shared_code_calls_only_reads_that_are_named()
    {
        var called = ClientMethodsIn(typeof(LoadPullRequests).Assembly.Location);
        await Assert.That(called.Except(Listed()).Except(_coreOnlyReads)).IsEmpty();
        // A line without a call is a line nobody checks.
        await Assert.That(_coreOnlyReads.Except(called)).IsEmpty();
        await Assert.That(Listed().Except(called).Except(ClientMethodsIn(typeof(PhoneRequests).Assembly.Location))).IsEmpty();
    }

    [Test]
    public async Task No_name_in_the_lists_is_a_write()
    {
        var names = Listed().Concat(_coreOnlyReads).Select(n => n[(n.IndexOf('.', StringComparison.Ordinal) + 1)..]);
        await Assert.That(names.Where(n => _writeVerbs.Any(v => n.StartsWith(v, StringComparison.Ordinal)))).IsEmpty();
    }

    [Test]
    public async Task Every_request_is_a_get_or_a_post_named_as_a_read()
    {
        await Assert.That(PhoneRequests.All.Where(r => r.Method != "GET").Select(r => r.Client).Distinct()).IsEquivalentTo(PhoneRequests.PostsThatRead);
        await Assert.That(PhoneRequests.All.Where(r => r.Method is not ("GET" or "POST"))).IsEmpty();
        await Assert.That(PhoneRequests.All.Where(r => r.Method == "POST").Select(r => r.Path))
            .IsEquivalentTo(["{name}/_apis/wit/wiql", "_apis/wit/workitemsbatch", "_apis/wit/workitemsbatch", "{name}/_apis/search/workitemsearchresults",
                "{name}/_apis/search/codesearchresults"]);
    }

    /// <summary>The phone sends through the clients only: its own code never sends with an <see cref="HttpClient"/>.</summary>
    [Test]
    public async Task The_phones_code_sends_nothing_by_itself()
    {
        var used = MembersIn(typeof(PhoneRequests).Assembly.Location)
            .Where(m => m.Namespace.StartsWith("System.Net", StringComparison.Ordinal) || m.Namespace.StartsWith("Microsoft.Win32", StringComparison.Ordinal))
            .Where(m => !_messages.Contains(m.Type))
            .Select(m => $"{m.Type}.{m.Name}")
            .Distinct();
        await Assert.That(used).IsEquivalentTo(
        [
            // The one client, the handler under it that checks each request, and the network under that.
            "HttpClient..ctor", "HttpClient.set_DefaultRequestVersion", "HttpClient.set_DefaultVersionPolicy", "HttpClient.set_Timeout", "HttpMessageInvoker.Dispose",
            "DelegatingHandler..ctor", "DelegatingHandler.Send", "DelegatingHandler.SendAsync",
            "SocketsHttpHandler..ctor", "SocketsHttpHandler.set_AllowAutoRedirect", "SocketsHttpHandler.set_AutomaticDecompression",
            "SocketsHttpHandler.set_EnableMultipleHttp2Connections", "SocketsHttpHandler.set_PooledConnectionLifetime",
        ]);
    }

    [Test]
    public async Task No_redirect_is_followed()
    {
        using var network = PhoneSession.Network();
        await Assert.That(network).IsTypeOf<SocketsHttpHandler>();
        await Assert.That(((SocketsHttpHandler)network).AllowAutoRedirect).IsFalse();
    }

    private static HashSet<string> Listed() => [.. PhoneRequests.All.Select(r => r.Client)];

    private static HashSet<string> ClientMethodsIn(string assembly) =>
    [
        .. MembersIn(assembly)
            .Where(m => m.Assembly == _client.GetName().Name && IsMethod(m.Namespace, m.Type, m.Name))
            .Select(m => $"{m.Type}.{m.Name}")
            .Except(_notRequests),
    ];

    // By what the member is, not by what its type is called: a property and a constructor send nothing, nor does what a
    // record has by itself. Anything else counts, also of a type nobody thought of here.
    private static bool IsMethod(string space, string type, string name)
    {
        var declaring = _client.GetTypes().Single(t => t.Name == type && (t.Namespace ?? string.Empty) == space);
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return declaring.GetMethods(All).Any(m => m.Name == name
            && !m.IsSpecialName
            && m.GetCustomAttribute<CompilerGeneratedAttribute>() is null
            && m.GetBaseDefinition().DeclaringType != typeof(object));
    }

    // Every member of another assembly that code names is in this table, calls, delegates and lambdas alike.
    private static List<(string Assembly, string Namespace, string Type, string Name)> MembersIn(string assembly)
    {
        using var file = new PEReader(File.OpenRead(assembly));
        var metadata = file.GetMetadataReader();
        var members = new List<(string, string, string, string)>();
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (TypeOf(member.Parent) is { } handleOfType)
            {
                var type = metadata.GetTypeReference(handleOfType);

                // A type inside another has the outer one's place.
                var outer = type;
                while (outer.ResolutionScope.Kind == HandleKind.TypeReference)
                {
                    outer = metadata.GetTypeReference((TypeReferenceHandle)outer.ResolutionScope);
                }

                var from = outer.ResolutionScope.Kind == HandleKind.AssemblyReference
                    ? metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)outer.ResolutionScope).Name)
                    : string.Empty;
                members.Add((from, metadata.GetString(outer.Namespace), metadata.GetString(type.Name), metadata.GetString(member.Name)));
            }
        }

        return members;

        // A member of a generic type is of a type specification, which begins with the type itself.
        TypeReferenceHandle? TypeOf(EntityHandle parent)
        {
            if (parent.Kind == HandleKind.TypeReference)
            {
                return (TypeReferenceHandle)parent;
            }

            if (parent.Kind != HandleKind.TypeSpecification)
            {
                return null;
            }

            var signature = metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
            if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
            {
                return null;
            }

            signature.ReadByte();
            return signature.ReadTypeHandle() is { Kind: HandleKind.TypeReference } type ? (TypeReferenceHandle)type : null;
        }
    }
}
