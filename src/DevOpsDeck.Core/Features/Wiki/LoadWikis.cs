using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>Reads the project's wikis: one request (<c>GET {project}/_apis/wiki/wikis</c>).</summary>
public static class LoadWikis
{
    /// <summary>The key of the project's wikis in the snapshot store.</summary>
    public static string SourceKey(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Key.Source("wiki/wikis");
    }

    /// <summary>The wikis that can be read: one whose repository is switched off is left out.</summary>
    public static async Task<WikiList> RunAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var wikis = await connection.Wikis.ListAsync(connection.Project, cancellationToken);
        return new WikiList(
        [
            .. wikis
                .Where(w => !w.IsDisabled && w.Id != Guid.Empty && !string.IsNullOrWhiteSpace(w.Name))
                .Select(Map)
                .OrderBy(w => w.IsCode)
                .ThenBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase),
        ]);
    }

    private static WikiSource Map(WikiInfo wiki) => new(
        wiki.Id,
        wiki.Name!,
        wiki.Type == WikiType.CodeWiki,
        wiki.RepositoryId,
        string.IsNullOrWhiteSpace(wiki.MappedPath) ? "/" : wiki.MappedPath,
        [.. (wiki.Versions ?? []).Select(v => v.Version).OfType<string>().Where(v => v.Length > 0).Distinct(StringComparer.Ordinal)]);
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(WikiList))]
internal sealed partial class WikiJsonContext : JsonSerializerContext;
