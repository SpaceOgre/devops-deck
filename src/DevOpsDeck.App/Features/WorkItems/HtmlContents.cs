using System.Text;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// What there is to read in a text, in order, with the link each part leads by and the images: the same of the HTML and of the
/// blocks read from it, or something went on the way.
/// </summary>
internal static class HtmlContents
{
    public static string Of(HtmlTree tree)
    {
        var contents = new Text();
        Walk(tree, null);
        return contents.ToString();

        void Walk(HtmlTree node, string? link)
        {
            link = node.Name == "a" ? node.Attributes.GetValueOrDefault("href")?.Trim() : link;
            contents.Add(node.Text, link, node.Name == "img" ? node.Attributes.GetValueOrDefault("src")?.Trim() : null);
            foreach (var child in node.Children)
            {
                Walk(child, link);
            }
        }
    }

    public static string Of(IEnumerable<MarkdownBlock> blocks)
    {
        var contents = new Text();
        Walk(blocks);
        return contents.ToString();

        void Walk(IEnumerable<MarkdownBlock> some)
        {
            foreach (var block in some)
            {
                foreach (var run in block.Runs)
                {
                    contents.Add(run.Image is null ? run.Text : string.Empty, run.Link, run.Image);
                }

                contents.Add(block.Code, null, null);
                foreach (var part in block.Parts)
                {
                    Walk(part);
                }
            }
        }
    }

    private sealed class Text
    {
        private readonly StringBuilder _text = new();
        private string? _link;

        public void Add(string words, string? link, string? image)
        {
            var shown = string.Concat(words.Where(c => !char.IsWhiteSpace(c)));
            if (shown.Length == 0 && image is null)
            {
                return;
            }

            if (link != _link)
            {
                _text.Append('\u0001').Append(link).Append('\u0002');
                _link = link;
            }

            _text.Append(shown).Append(image is null ? string.Empty : $"\u0003{image}\u0002");
        }

        public override string ToString() => _text.ToString();
    }
}
