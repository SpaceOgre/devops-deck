using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.Phone;

/// <summary>The places at the bottom, in their order.</summary>
public enum Place
{
    MyWork,
    Sprints,
    PullRequests,
    Code,
}

public enum PullRequestTab
{
    Overview,
    Comments,
    Files,
}

public enum WorkItemTab
{
    Overview,
    Discussion,
}

/// <summary>
/// A screen on the back stack, by what it shows: enough to show it again after Android stopped the app, and nothing of
/// what was read (<see cref="Navigation.Save"/>).
/// </summary>
[JsonDerivedType(typeof(PlaceScreen), "place")]
[JsonDerivedType(typeof(PullRequestScreen), "pullRequest")]
[JsonDerivedType(typeof(FileScreen), "file")]
[JsonDerivedType(typeof(WorkItemScreen), "workItem")]
[JsonDerivedType(typeof(SearchScreen), "search")]
[JsonDerivedType(typeof(SprintSheet), "sprints")]
[JsonDerivedType(typeof(SprintFilterSheet), "sprintFilter")]
[JsonDerivedType(typeof(SettingsScreen), "settings")]
public abstract record Screen
{
    /// <summary>It comes up from the bottom over the screen under it, which stays in sight.</summary>
    [JsonIgnore]
    public virtual bool IsSheet => false;
}

public sealed record PlaceScreen(Place Place) : Screen;

/// <param name="Id">The pull request's number.</param>
/// <param name="Tab">The tab shown.</param>
/// <param name="AllThreads">Comments: every thread, not only the open ones; null until chosen.</param>
public sealed record PullRequestScreen(int Id, PullRequestTab Tab = PullRequestTab.Overview, bool? AllThreads = null) : Screen;

/// <param name="PullRequestId">The pull request's number.</param>
/// <param name="Path">The file's path in it.</param>
/// <param name="ThreadId">The thread to show, when it was opened from one.</param>
public sealed record FileScreen(int PullRequestId, string Path, int? ThreadId = null) : Screen;

/// <param name="Id">The work item's number.</param>
/// <param name="Tab">The tab shown.</param>
public sealed record WorkItemScreen(int Id, WorkItemTab Tab = WorkItemTab.Overview) : Screen;

/// <summary>Search. What was searched for is not part of it: that is never written anywhere.</summary>
public sealed record SearchScreen : Screen;

/// <summary>The choice of a sprint, or the backlog.</summary>
public sealed record SprintSheet : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The filter of the Sprints place.</summary>
public sealed record SprintFilterSheet : Screen
{
    public override bool IsSheet => true;
}

public sealed record SettingsScreen : Screen;

/// <summary>
/// The one back stack: a place at its bottom, what was opened from it above. Another place starts a new stack; back from
/// a place goes to My work, and from My work out of the app.
/// </summary>
public sealed class Navigation
{
    private readonly List<Screen> _stack = [new PlaceScreen(Place.MyWork)];

    /// <summary>Raised when the screen on top is another one, or changed.</summary>
    public event Action? Changed;

    public IReadOnlyList<Screen> Stack => _stack;

    public Screen Top => _stack[^1];

    public Place Place => ((PlaceScreen)_stack[0]).Place;

    public bool CanGoBack => _stack.Count > 1 || Place != Place.MyWork;

    /// <summary>What a place is called: in the bar, over its screen and for a screen reader.</summary>
    public static string NameOf(Place place) => place switch
    {
        Place.MyWork => "My work",
        Place.Sprints => "Sprints",
        Place.PullRequests => "Pull requests",
        Place.Code => "Code",
        _ => throw new ArgumentOutOfRangeException(nameof(place)),
    };

    public void Go(Place place)
    {
        _stack.Clear();
        _stack.Add(new PlaceScreen(place));
        Changed?.Invoke();
    }

    public void Push(Screen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (Top != screen)
        {
            _stack.Add(screen);
            Changed?.Invoke();
        }
    }

    /// <summary>Changes what the top screen shows (its tab, its file) without a step on the stack.</summary>
    public void Replace(Screen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (_stack.Count > 1 && Top != screen)
        {
            _stack[^1] = screen;
            Changed?.Invoke();
        }
    }

    /// <summary>One step back; false when there is none and Android should leave the app.</summary>
    public bool Back()
    {
        if (_stack.Count > 1)
        {
            _stack.RemoveAt(_stack.Count - 1);
            Changed?.Invoke();
            return true;
        }

        if (Place == Place.MyWork)
        {
            return false;
        }

        Go(Place.MyWork);
        return true;
    }

    /// <summary>The stack as text for Android's saved state.</summary>
    public string Save() => JsonSerializer.Serialize(_stack, NavigationJsonContext.Default.ListScreen);

    /// <summary>Shows a saved stack again; a text it cannot read leaves things as they are.</summary>
    public void Restore(string? saved)
    {
        if (string.IsNullOrEmpty(saved))
        {
            return;
        }

        try
        {
            if (JsonSerializer.Deserialize(saved, NavigationJsonContext.Default.ListScreen) is [PlaceScreen first, .. var rest]
                && Enum.IsDefined(first.Place) && rest.TrueForAll(s => s is not (null or PlaceScreen)))
            {
                _stack.Clear();
                _stack.Add(first);
                _stack.AddRange(rest);
                Changed?.Invoke();
            }
        }
        catch (JsonException)
        {
            // Of another version of the app: start at My work.
        }
    }
}

[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(List<Screen>))]
internal sealed partial class NavigationJsonContext : JsonSerializerContext;
