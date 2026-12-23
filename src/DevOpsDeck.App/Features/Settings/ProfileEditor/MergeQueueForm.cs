using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Merge queue: on or off, its status context and priority label. The rest of the section (what the queue's texts mean, its
/// notes) is edited in the JSON view; the form names it and leaves it as it is.
/// </summary>
public sealed partial class MergeQueueForm : ProfileSectionForm
{
    private static readonly string[] _shown = ["statusContext", "priorityLabel"];

    private JsonNode? _removed;

    public MergeQueueForm(ProfileDraft draft)
        : base(draft)
    {
        Reload();
    }

    public override string Title => "Merge queue";

    public override string Key => "mergeQueue";

    public override string Enables => "The Merge queue page, and on pull requests where they are in the queue, read from the status it posts.";

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    [ObservableProperty]
    public partial string StatusContext { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PriorityLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? StatusContextError { get; private set; }

    /// <summary>What else the section has, and where to change it; with no <c>statuses</c>, what that means.</summary>
    [ObservableProperty]
    public partial string? KeptNote { get; private set; }

    /// <summary>A problem in what the form does not show (an entry of <c>statuses</c>), or null.</summary>
    [ObservableProperty]
    public partial string? OtherError { get; private set; }

    protected override void Load(JsonObject? root)
    {
        var section = root is null ? null : ProfileNodes.Object(root, Key);
        IsOn = section is not null;
        StatusContext = ProfileNodes.Text(section, "statusContext");
        PriorityLabel = ProfileNodes.Text(section, "priorityLabel");
        var kept = section?.Select(p => p.Key).Where(k => !_shown.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList() ?? [];
        var isDescribed = section is not null && ProfileNodes.Get(section, "statuses") is not (null or JsonArray { Count: 0 });
        if (!isDescribed)
        {
            kept.RemoveAll(k => string.Equals(k, "statuses", StringComparison.OrdinalIgnoreCase));
        }

        var also = kept.Count == 0 ? null : $"Also has {WordText.Join(kept)}: kept as it is; Edit as JSON changes it.";
        KeptNote = section is null ? null
            : isDescribed ? also
            : $"What the queue's texts mean is not described yet, so they show as posted, without a place: add \"statuses\" in Edit as JSON. {also}".TrimEnd();
    }

    protected override void ShowErrors()
    {
        StatusContextError = Draft.ErrorFor("mergeQueue.statusContext");
        OtherError = StatusContextError is null ? Draft.FirstUnder(Key)?.Message : null;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (IsLoading)
        {
            return;
        }

        Change(root => Switch(root, value));

        // The section's fields now show what it holds (what it had before it was turned off, or the start values).
        Reload();
    }

    private void Switch(JsonObject root, bool value)
    {
        if (value)
        {
            var section = _removed ?? new JsonObject { ["statusContext"] = "release-train/position" };
            _removed = null;
            ProfileNodes.Set(root, Key, section);
        }
        else if (ProfileNodes.Get(root, Key) is { } existing)
        {
            ProfileNodes.Remove(root, Key);
            _removed = existing;
        }
    }

    partial void OnStatusContextChanged(string value) => Section(s => ProfileNodes.SetText(s, "statusContext", value.Trim(), removeWhenEmpty: false));

    partial void OnPriorityLabelChanged(string value) => Section(s => ProfileNodes.SetText(s, "priorityLabel", value.Trim(), removeWhenEmpty: true));

    private void Section(Action<JsonObject> change) => Change(root =>
    {
        if (ProfileNodes.Object(root, Key) is { } section)
        {
            change(section);
        }
    });
}
