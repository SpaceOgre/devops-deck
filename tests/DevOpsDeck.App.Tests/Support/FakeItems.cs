using System.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>An item's tab that reads nothing and counts what was asked of it.</summary>
internal sealed class FakeTab(string kind, string id) : IItemTab
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ItemRef Ref { get; } = new(kind, id);

    public string Name => $"{kind} {id}";

    public string ShortLabel => id;

    public string? Title => "A title";

    public string IconKey => "Icon.Task";

    public HexColour? IconColour => null;

    public StatusKind Status => StatusKind.Neutral;

    public bool IsLoading => false;

    public string? ErrorText => null;

    public DateTimeOffset? LoadedAt => null;

    public object Content { get; } = new();

    public Task Loaded => Task.CompletedTask;

    public IPaneLinks? Links { get; } = new LinkCursor(_ => Task.CompletedTask);

    public int Shown { get; private set; }

    public bool Disposed { get; private set; }

    public List<string> Started { get; } = [];

    public Task WhenIdleAsync() => Task.CompletedTask;

    public void OnShown() => Shown++;

    public int Hidden { get; private set; }

    public void OnHidden() => Hidden++;

    public void Refresh()
    {
    }

    public bool StartAction(string name)
    {
        Started.Add(name);
        return true;
    }

    public void Dispose()
    {
        Disposed = true;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Disposed)));
    }
}

/// <summary>A page whose selected row the test sets.</summary>
internal sealed class FakeRowPage(PaneFocus panes) : INotifyPropertyChanged, IPanePage
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public PaneFocus Panes => panes;

    public IPaneSubject? Subject
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Subject)));
        }
    }

    public string? SubjectName => Subject?.SubjectName;

    public IPaneLinks? Links => null;

    public int Claimed { get; private set; }

    public List<string> Started { get; } = [];

    public object? MoveSelection(int delta)
    {
        Claimed++;
        return Subject;
    }

    public bool StartAction(string name)
    {
        Started.Add(name);
        return true;
    }
}

/// <summary>A row of a list, as the selection's tab shows it.</summary>
internal sealed class FakeRow(string name, string? id = null) : IPaneSubject
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ItemRef Ref => new("test", id ?? name);

    public string SubjectName => name;

    public string ShortLabel => id ?? name;

    public string? Title
    {
        get => field ?? $"Title of {name}";
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        }
    }

    public string IconKey => "Icon.PullRequest";

    public HexColour? IconColour => null;

    public StatusKind Status => StatusKind.Neutral;
}
