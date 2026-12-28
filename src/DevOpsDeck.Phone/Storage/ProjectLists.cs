namespace DevOpsDeck.Phone.Storage;

/// <summary>
/// The lists the phone keeps (<see cref="ListStore"/>), in a folder for each project: what is read for one is never found by another.
/// </summary>
public sealed class ProjectLists
{
    private readonly string _folder;
    private readonly Dictionary<Guid, ListStore> _stores = [];

    /// <param name="folder">The folder with one in it for each project.</param>
    /// <param name="isOn">Whether they are kept. Off, what is there is deleted.</param>
    public ProjectLists(string folder, bool isOn)
    {
        _folder = folder ?? throw new ArgumentNullException(nameof(folder));
        IsOn = isOn;
        if (!isOn)
        {
            DeleteAll();
        }
    }

    public bool IsOn { get; private set; }

    /// <summary><see cref="ListStore.InUse"/> of all of them.</summary>
    internal Task InUse => Task.WhenAll(_stores.Values.Select(s => s.InUse));

    /// <summary>The lists of one project: the same store until it is deleted.</summary>
    public ListStore Of(Guid project)
    {
        if (!_stores.TryGetValue(project, out var store))
        {
            _stores[project] = store = new ListStore(FolderOf(project), IsOn);
        }

        return store;
    }

    public void Turn(bool on)
    {
        IsOn = on;
        foreach (var store in _stores.Values)
        {
            store.Turn(on);
        }

        if (!on)
        {
            DeleteAll();
        }
    }

    /// <summary>Removes the lists of one project. Whoever still has its store writes nothing with it any more.</summary>
    public void Delete(Guid project)
    {
        Of(project).Turn(on: false);
        _stores.Remove(project);
    }

    /// <summary>Removes the lists of every project but these.</summary>
    internal void KeepOnly(IReadOnlySet<Guid> projects)
    {
        foreach (var folder in Directory.Exists(_folder) ? Directory.GetDirectories(_folder) : [])
        {
            if (Guid.TryParseExact(Path.GetFileName(folder), "N", out var project) && !projects.Contains(project))
            {
                Delete(project);
            }
        }
    }

    public void DeleteAll()
    {
        foreach (var store in _stores.Values)
        {
            store.DeleteAll();
        }

        // Also what no store was opened for.
        new ListStore(_folder, isOn: true).DeleteAll();
    }

    /// <summary>
    /// The lists of a version with one project lie in the folder itself: they are <paramref name="project"/>'s. Done again it finds
    /// nothing, or the rest of what it was stopped in.
    /// </summary>
    internal void TakeOld(Guid project)
    {
        try
        {
            if (!IsOn || !Directory.Exists(_folder) || Directory.GetFiles(_folder) is not { Length: > 0 } old)
            {
                return;
            }

            Directory.CreateDirectory(FolderOf(project));
            foreach (var file in old)
            {
                // What is there already is newer, and a name with a dot is of a write that did not end.
                var to = Path.Combine(FolderOf(project), Path.GetFileName(file));
                if (File.Exists(to) || Path.HasExtension(file))
                {
                    File.Delete(file);
                }
                else
                {
                    File.Move(file, to);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // They are read from Azure DevOps again; the next start tries once more.
        }
    }

    private string FolderOf(Guid project) => Path.Combine(_folder, project.ToString("N"));
}
