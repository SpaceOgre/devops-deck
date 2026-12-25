using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>An edit closed without saving: the item as it was read, and what was changed on it.</summary>
public sealed record KeptEdit(EditedItem Base, EditedChanges Changes)
{
    /// <summary>The images of its texts that were not uploaded, by field: in memory, as the text is.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<TextImageRow>>? Images { get; init; }

    /// <summary>The people chosen in its texts, by id: the texts hold only the ids.</summary>
    public IReadOnlyDictionary<Guid, string>? People { get; init; }

    /// <summary>How much memory they take.</summary>
    internal long ImageBytes => Images?.Values.Sum(rows => rows.Sum(r => (long)r.Image.Content.Length)) ?? 0;
}

/// <summary>
/// What was typed in Edit forms and not saved, until the app closes: in memory only, by organisation, project and item, so
/// one item's text can never land on another. The open form counts too, so closing the app asks about it.
/// </summary>
public sealed class WorkItemEditStore : IUnsentDraft
{
    /// <summary>The most memory the images of all kept edits take together, the newest edit's own aside.</summary>
    public const long MaxImageBytes = 200L * 1024 * 1024;

    private static readonly ConditionalWeakTable<AppServices, WorkItemEditStore> _stores = [];

    private readonly Dictionary<Key, (KeptEdit Edit, Guid? Person)> _kept = [];
    private readonly Dictionary<Key, long> _keptAt = [];
    private long _keeps;
    private (Key Key, EditWorkItemForm Form)? _open;

    private WorkItemEditStore()
    {
    }

    public static WorkItemEditStore For(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return _stores.GetValue(services, s =>
        {
            var store = new WorkItemEditStore();
            s.Drafts.Add(store);
            return store;
        });
    }

    public bool IsPersonal => true;

    public string Noun => "work item edits";

    // On no page of its own: each opens again with Edit on its item.
    public string? PageKey => null;

    public string? ShowAction => null;

    public string? Unsent => InWords(_ => true);

    public string? UnsentIn(Uri organization, Guid projectId) => InWords(k => k.Organization == organization && k.Project == projectId);

    public void DiscardIn(Uri organization, Guid projectId)
    {
        foreach (var key in _kept.Keys.Where(k => k.Organization == organization && k.Project == projectId).ToList())
        {
            _kept.Remove(key);
        }
    }

    private string? InWords(Func<Key, bool> isOf)
    {
        List<string> names = [.. _kept.Where(k => k.Key != _open?.Key && isOf(k.Key)).Select(k => k.Value.Edit.Base.Name)];
        if (_open is { Form: { HasChanges: true } form, Key: var open } && isOf(open))
        {
            names.Add(form.Name);
        }

        return names.Count switch
        {
            0 => null,
            <= 3 => $"Changes to {WordText.Join(names)}, not saved",
            _ => $"Changes to {WordText.Count(names.Count, "work item")}, not saved",
        };
    }

    /// <summary>What was typed for the item, unless another person did: a change of person asks and drops it, and this is the last guard.</summary>
    public KeptEdit? Find(ActiveConnection connection, int id) =>
        _kept.TryGetValue(KeyOf(connection, id), out var kept) && (kept.Person is null || connection.UserId is null || kept.Person == connection.UserId) ? kept.Edit : null;

    /// <summary>
    /// Keeps <paramref name="edit"/> with its images. All kept images together stay under <see cref="MaxImageBytes"/>: over it
    /// those of the edits kept longest ago go, never this one's and never a text. Gives the names of the items that lost theirs.
    /// </summary>
    public IReadOnlyList<string> Keep(ActiveConnection connection, int id, KeptEdit edit)
    {
        var key = KeyOf(connection, id);
        _kept[key] = (edit, connection.UserId);
        List<string> lost = [];
        foreach (var (other, (older, person)) in _kept.OrderBy(k => _keptAt.GetValueOrDefault(k.Key)).Where(k => k.Key != key).ToList())
        {
            if (_kept.Values.Sum(k => k.Edit.ImageBytes) <= MaxImageBytes)
            {
                break;
            }

            if (older.ImageBytes > 0)
            {
                _kept[other] = (older with { Images = null }, person);
                lost.Add(older.Base.Name);
            }
        }

        _keptAt[key] = ++_keeps;
        return lost;
    }

    public void Drop(ActiveConnection connection, int id) => _kept.Remove(KeyOf(connection, id));

    /// <summary>The form that is open now, until <see cref="Closed"/>.</summary>
    public void Opened(ActiveConnection connection, EditWorkItemForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        _open = (KeyOf(connection, form.Id), form);
    }

    public void Closed() => _open = null;

    // The team does not matter: an item is its project's.
    public bool BelongsTo(Uri organization, Guid projectId, Guid teamId) =>
        _kept.Keys.Append(_open?.Key).OfType<Key>().All(k => k.Organization == organization && k.Project == projectId);

    public void Discard()
    {
        _kept.Clear();
        _open = null;
    }

    public bool BelongsToAny(Uri organization, IReadOnlyCollection<(Guid ProjectId, Guid TeamId)> places) =>
        _kept.Keys.Append(_open?.Key).OfType<Key>().All(k => k.Organization == organization && places.Any(p => p.ProjectId == k.Project));

    public string? PlannedFor(ActiveConnection project, int workItemId) => null;

    public void Remove(ActiveConnection project, int workItemId)
    {
    }

    private static Key KeyOf(ActiveConnection connection, int id)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new(connection.Organization.BaseUri, connection.ProjectId, id);
    }

    private sealed record Key(Uri Organization, Guid Project, int Id);
}
