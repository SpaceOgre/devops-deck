using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Features.WorkItems;

// The attributes and styles a conversion knows: what they make of the text, or that they are only an editor's noise.
public sealed partial record HtmlConversion
{
    private const string OtherList = "a list with other numbers or marks";

    private sealed partial class Reader
    {
        // The fonts Azure DevOps's own pages and editor write.
        private static readonly HashSet<string> _ownFonts = new(StringComparer.OrdinalIgnoreCase)
        {
            "-apple-system", "blinkmacsystemfont", "segoe ui", "segoe ui web (west european)", "system-ui", "ubuntu", "roboto", "helvetica neue",
            "helvetica", "arial", "sans-serif", "apple color emoji", "segoe ui emoji", "segoe ui symbol", "inherit",
        };

        private static readonly string[] _defaultColours = ["inherit", "initial", "black", "windowtext", "#000", "#000000", "rgb(0,0,0)", "rgba(0,0,0,1)", "rgba(0,0,0,.9)", "rgba(0,0,0,0.9)"];

        private static readonly string[] _noBackground =
            ["inherit", "initial", "none", "transparent", "white", "#fff", "#ffffff", "rgb(255,255,255)", "rgba(255,255,255,1)", "rgba(0,0,0,0)"];

        [GeneratedRegex(@"^var\(--(?:text-primary-color|palette-black)(?:,.*)?\)$", RegexOptions.CultureInvariant)]
        private static partial Regex OwnColour();

        [GeneratedRegex(@"^[+-]?0*\.?0*(?:px|pt|em|rem|in|cm|%)?$", RegexOptions.CultureInvariant)]
        private static partial Regex Zero();

        // The look of what is inside the node. Everything its attributes say is either in it, noise, or a loss.
        private TextRun Look(HtmlTree node, TextRun look)
        {
            look = node.Name switch
            {
                "b" or "strong" => look with { IsBold = true },
                "i" or "em" => look with { IsItalic = true },
                "s" or "strike" or "del" => look with { IsStruck = true },
                _ => look,
            };
            if (node.Name == "a")
            {
                if (node.Attributes.Keys.Any(k => k.StartsWith("data-vss-mention", StringComparison.Ordinal)))
                {
                    Lose("a mention of a person or an item");
                    return look;
                }

                if (Address(node.Attributes.GetValueOrDefault("href") ?? string.Empty) is not { } address)
                {
                    Lose("a link to something else than a web page");
                }
                else if (look.Link is not null)
                {
                    Lose(Broken);
                }
                else
                {
                    look = look with { Link = address };
                }
            }

            foreach (var (name, value) in node.Attributes)
            {
                switch (name)
                {
                    case "style":
                        look = Styles(node.Name, value, look);
                        break;
                    case "href" or "target" or "rel" when node.Name == "a":
                    case "src" or "alt" when node.Name == "img":
                    case "start" when node.Name == "ol":
                    case "lang" or "id":
                    case "dir" when value == "ltr":
                    case "class" when value is "" or "x-hidden-focus" or "MsoNormal":
                    case "border" or "cellpadding" or "cellspacing" or "width" when IsTable(node.Name):
                    case "colspan" or "rowspan" when value == "1":
                        break;
                    case "colspan" or "rowspan":
                        Lose("a table with merged cells");
                        break;
                    case "width" or "height" when node.Name == "img":
                        Lose(SizedImage);
                        break;
                    case "color" when node.Name == "font":
                        look = Styles(node.Name, $"color:{value}", look);
                        break;
                    case "face" when node.Name == "font":
                        look = Styles(node.Name, $"font-family:{value}", look);
                        break;
                    case "size" when node.Name == "font":
                        Lose(OtherSize);
                        break;
                    case "align" when node.Name is not ("img" or "table"):
                        look = Styles(node.Name, $"text-align:{value}", look);
                        break;
                    case "type" or "value" when node.Name is "ol" or "ul" or "li":
                        Lose(OtherList);
                        break;
                    default:
                        LoseUnknown(name);
                        break;
                }
            }

            return look;
        }

        private const string SizedImage = "an image with a size of its own";
        private const string OtherSize = "text in another size";

        private static bool IsTable(string name) => name is "table" or "thead" or "tbody" or "tr" or "td" or "th";

        private TextRun Styles(string element, string written, TextRun look)
        {
            foreach (var style in written.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = style.IndexOf(':', StringComparison.Ordinal);
                if (colon <= 0)
                {
                    Lose(Broken);
                    continue;
                }

                var name = style[..colon].Trim().ToLowerInvariant();
                var value = style[(colon + 1)..].Replace("!important", string.Empty, StringComparison.OrdinalIgnoreCase).Trim().ToLowerInvariant();
                look = Style(element, name, value, look);
            }

            return look;
        }

        private TextRun Style(string element, string name, string value, TextRun look)
        {
            var isUnset = value is "inherit" or "initial" or "normal" or "none" or "auto" or "unset";
            var colour = value.Replace(" ", string.Empty, StringComparison.Ordinal);
            switch (name)
            {
                case "font-weight" when value is "bold" or "700":
                    return look with { IsBold = true };
                case "font-weight" when value is "normal" or "400" or "initial" && !_isHeading && !IsHeading(element):
                    return look with { IsBold = false };
                case "font-weight" when value == "inherit" && element is not ("b" or "strong") && !IsHeading(element):
                    return look;
                case "font-weight":
                    Lose("text of another weight");
                    return look;
                case "font-style" when value == "italic":
                    return look with { IsItalic = true };
                case "font-style" when value is "normal" or "initial":
                    return look with { IsItalic = false };
                case "font-style" when value == "inherit" && element is not ("i" or "em"):
                    return look;
                case "text-decoration" or "text-decoration-line" when value == "line-through":
                    return look with { IsStruck = true };
                case "text-decoration" or "text-decoration-line" when value.Contains("underline", StringComparison.Ordinal):
                    Lose("underlined text");
                    return look;

                // They would take away what the element itself says.
                case "text-decoration" or "text-decoration-line" when element is "s" or "strike" or "del":
                case "white-space" when element == "pre":
                    LoseUnknown(name);
                    return look;

                // An editor's noise: the default colour, background, font and size of its own page.
                case "color" when _defaultColours.Contains(colour) || OwnColour().IsMatch(colour):
                case "background" or "background-color" when _noBackground.Contains(colour):
                case "font-family" when value.Split(',').All(f => _ownFonts.Contains(f.Trim(' ', '"', '\''))):
                case "font-size" when !IsHeading(element) && (value is "1em" or "100%" or "inherit" || (value == "14px" && !_isHeading)):
                case "text-align" when value is "left" or "start" or "inherit" or "initial":

                // How a browser lays out, which Markdown leaves to the one who shows it.
                case "box-sizing" or "orphans" or "widows" or "line-height" or "margin-top" or "margin-bottom" or "word-wrap" or "overflow-wrap" or "word-break":
                case "margin" or "padding" when IsFlat(value):
                case "margin-left" or "margin-right" or "padding-left" or "padding-right" or "padding-top" or "padding-bottom" or "text-indent"
                    or "border" or "border-width" or "-webkit-text-stroke-width" or "letter-spacing" or "word-spacing" when isUnset || Zero().IsMatch(value):
                case "white-space" or "text-transform" or "float" or "font-variant" or "font-variant-ligatures" or "font-variant-caps" or "font-variant-numeric"
                    or "font-variant-east-asian" or "font-stretch" or "text-decoration" or "text-decoration-line" or "text-decoration-style"
                    or "text-decoration-color" or "text-decoration-thickness" when isUnset:
                case "display" when value == DisplayOf(element) || (element == "li" && value == "list-item"):
                case "max-width" when element == "img" && value == "100%":
                case "list-style-type" when element is "ul" or "ol" or "li" && value == ((element == "li" ? _list : element) == "ol" ? "decimal" : "disc"):

                // A Markdown table has lines and widths of its own.
                case "border" or "border-collapse" or "border-spacing" or "border-style" or "border-width" or "border-color" or "border-top" or "border-right"
                    or "border-bottom" or "border-left" or "padding" or "width" when IsTable(element):
                    return look;
            }

            switch (name)
            {
                case "color":
                    Lose("coloured text");
                    break;
                case "background" or "background-color":
                    Lose("a background colour");
                    break;
                case "font-family":
                    Lose("text in another font");
                    break;
                case "font-size":
                    Lose(OtherSize);
                    break;
                case "text-align":
                    Lose("text that is centred or to the right");
                    break;
                case "margin" or "margin-left" or "padding" or "padding-left" or "text-indent":
                    Lose("indented text");
                    break;
                case "width" or "height" or "max-width" or "max-height" when element == "img":
                    Lose(SizedImage);
                    break;
                case "list-style-type" or "list-style":
                    Lose(OtherList);
                    break;
                default:
                    LoseUnknown(name);
                    break;
            }

            return look;
        }

        // What a browser gives it: a list item or a cell shown as a block is another thing.
        private static string? DisplayOf(string element) => element switch
        {
            "li" or "table" or "thead" or "tbody" or "tr" or "td" or "th" => null,
            _ => _blockNames.Contains(element) ? "block" : "inline",
        };

        private static bool IsHeading(string element) => element is "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "th";

        // No indent: the sides of "0 0 8px" are nothing.
        private static bool IsFlat(string value)
        {
            var sides = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return sides.Length is >= 1 and <= 4 && (sides.Length == 1 ? sides : sides.Where((_, i) => i % 2 == 1)).All(s => Zero().IsMatch(s));
        }
    }
}
