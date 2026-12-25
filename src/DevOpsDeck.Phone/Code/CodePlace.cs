using DevOpsDeck.Phone.Wiki;

namespace DevOpsDeck.Phone.Code;

/// <summary>The tabs of the Code place.</summary>
public enum CodeTab
{
    Code,
    Wiki,
}

/// <summary>
/// The Code place with the wiki beside the code: which of the two there are, and so what the bar calls it. What is not known is
/// taken to be there.
/// </summary>
public sealed class CodePlace
{
    private readonly RepositoriesPage _code;
    private readonly WikiTreePage _wiki;
    private CodeTab _tab;

    internal CodePlace(RepositoriesPage code, WikiTreePage wiki)
    {
        (_code, _wiki) = (code, wiki);
        code.Changed += () => Changed?.Invoke();
        wiki.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    /// <summary>The tabs there are, in their order: never none.</summary>
    public IReadOnlyList<CodeTab> Tabs => (HasCode, _wiki.IsThere) switch
    {
        (true, true) => [CodeTab.Code, CodeTab.Wiki],
        (false, true) => [CodeTab.Wiki],
        _ => [CodeTab.Code],
    };

    /// <summary>The one shown.</summary>
    public CodeTab Tab => Tabs.Contains(_tab) ? _tab : Tabs[0];

    /// <summary>What the place is called: what is in it.</summary>
    public string Name => Tabs switch
    {
        [CodeTab.Wiki] => "Wiki",
        [CodeTab.Code] => "Code",
        // A list, not one value: both tabs, as there is never none.
        _ => "Code, wiki",
    };

    // The repositories were read, and there are none.
    private bool HasCode => _code.All.Value is not { Count: 0 };

    public void Show(CodeTab tab)
    {
        if (tab != _tab)
        {
            _tab = tab;
            Changed?.Invoke();
        }
    }

    /// <summary>Reads what the shown tab needs, and whether there is a wiki.</summary>
    public Task OpenAsync() => Tab == CodeTab.Wiki ? _wiki.OpenAsync() : Task.WhenAll(_code.OpenAsync(), _wiki.KnowAsync());

    /// <summary>Reads it again (pulled down). Without a wiki, whether there is one now.</summary>
    public Task RefreshAsync() => Tab == CodeTab.Wiki || !_wiki.IsThere
        ? Task.WhenAll(_wiki.RefreshAsync(), Tab == CodeTab.Code ? _code.RefreshAsync() : Task.CompletedTask)
        : Task.WhenAll(_code.RefreshAsync(), _wiki.KnowAsync());
}
