namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// Keeps a text box and the text of its page the same. The box says a little later that it was typed in, and the page may be
/// drawn in between: then the box is ahead, and is never set back to what the page still has.
/// </summary>
/// <param name="text">What both have at first.</param>
public sealed class BoxText(string text)
{
    // What the box and the page last agreed on.
    private string _agreed = text;

    /// <summary>Whether the person changed the box since then: the page gets it.</summary>
    public bool Took(string box)
    {
        if (box == _agreed)
        {
            return false;
        }

        _agreed = box;
        return true;
    }

    /// <summary>Whether the page's text changed since then and the box's did not: the box gets it.</summary>
    public bool Gives(string box, string page)
    {
        if (box != _agreed || page == _agreed)
        {
            return false;
        }

        _agreed = page;
        return true;
    }
}
