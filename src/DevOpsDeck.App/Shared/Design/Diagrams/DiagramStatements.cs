using System.Text.RegularExpressions;
using Mermaider.Models;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// One kind of diagram and the statements of it that are drawn whole. In <see cref="Statement"/> the group <c>t</c> is words
/// that must be in the drawing, <c>w</c> words that must each be there in any order, <c>id</c> a name that shows as itself
/// unless a <c>named</c> gives it a label, and <c>note</c> starts words that end with "end note". <c>open</c> and
/// <c>close</c> are the ends of a part with statements in it, <c>body</c> starts one that holds only <c>member</c>s. A <c>node</c> is a name
/// with its label, and <c>says</c> a whole statement that labels one: the library knows neither after the name was used without.
/// </summary>
internal sealed partial record DiagramStatements(string Name, DiagramTypes Type, Regex Header, Regex Statement)
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;
    private const int Timeout = 250;

    // Looks the text gives its parts: the app's own colours are used. Links do nothing, so they are taken out.
    private const string Looks = @"^(?:(?<look>style|classDef|linkStyle)|class|cssClass|click|callback|link)\s+\S.*$";

    /// <summary>Lines taken out before drawing: looks (<c>look</c>) and links.</summary>
    public Regex Left { get; init; } = Nothing();

    /// <summary>A "title" line is not in the drawing, so the app shows it.</summary>
    public bool TitleIsLost { get; init; }

    public bool HasSemicolons { get; init; }

    /// <summary>
    /// The most links a text may have, and how many more links than parts. Placing them takes far more time the more there
    /// are of both, and the library does not end in time by itself for every kind.
    /// </summary>
    public (int Links, int Extra) Most { get; init; } = (int.MaxValue, int.MaxValue);

    /// <summary>What a statement must also be, seen from those before it; made anew for each text.</summary>
    public Func<Func<Match, bool>>? Further { get; init; }

    /// <summary>What a drawing of this kind lacks, said under it unless the text turns it off (<c>off</c>).</summary>
    public string? Lacks { get; init; }

    /// <summary>The kinds Azure DevOps draws in a wiki.</summary>
    public static IReadOnlyList<DiagramStatements> All { get; } =
    [
        new("Flowchart", DiagramTypes.Flowchart, FlowHeader(), Flow()) { Left = FlowLooks(), HasSemicolons = true, Most = (160, 60) },
        new("Sequence diagram", DiagramTypes.Sequence, SequenceHeader(), Sequence()) { Left = SequenceLinks(), TitleIsLost = true, Further = NumbersFirst },
        new("Class diagram", DiagramTypes.Class, ClassHeader(), Class()) { Left = ClassLooks(), Most = (100, 30) },
        new("State diagram", DiagramTypes.State, StateHeader(), State()) { Left = StateLooks(), Most = (160, 60) },
        new("Entity relationship diagram", DiagramTypes.Er, EntityHeader(), Entity()) { Left = FlowLooks(), Most = (60, 15) },
        new("Gantt chart", DiagramTypes.Gantt, GanttHeader(), Gantt()) { Left = GanttLinks(), Further = () => new GanttTasks().Takes, Lacks = "The line for today is not drawn." },
        new("Pie chart", DiagramTypes.Pie, PieHeader(), Pie()),
        new("User journey", DiagramTypes.Journey, JourneyHeader(), Journey()),
        new("Requirement diagram", DiagramTypes.Requirement, RequirementHeader(), Requirement()) { Left = FlowLooks(), Most = (60, 15) },
        new("Git graph", DiagramTypes.GitGraph, GitHeader(), Git()),
        new("Timeline", DiagramTypes.Timeline, TimelineHeader(), Timeline()),
    ];

    // A number shows from the first message on, or not at all.
    private static Func<Match, bool> NumbersFirst()
    {
        var isFirst = true;
        return statement =>
        {
            isFirst &= !statement.Groups["message"].Success;
            return isFirst || !statement.Groups["numbers"].Success;
        };
    }

    [GeneratedRegex("(?!)")]
    private static partial Regex Nothing();

    // --- Flowchart: nodes with a shape, "&", links with words in or after them, subgraphs.
    private const string FlowWords = @"\s*(?:""(?<t>[^""]*)""|(?<t>[^""\[\](){}|]+?))\s*";

    private const string FlowShape = @"(?:\[\[" + FlowWords + @"\]\]|\[\(" + FlowWords + @"\)\]|\[[/\\]" + FlowWords + @"[/\\]\]|\[" + FlowWords + @"\]|\(\(\(" + FlowWords + @"\)\)\)|\(\(" + FlowWords
        + @"\)\)|\(\[" + FlowWords + @"\]\)|\(" + FlowWords + @"\)|\{\{" + FlowWords + @"\}\}|\{" + FlowWords + @"\}|>" + FlowWords + @"\])";

    private const string FlowId = @"(?:[\p{L}\p{N}_./]|-(?![-.=>]))+";

    private const string FlowNode = "(?:(?<node>(?<named>" + FlowId + ")" + FlowShape + ")|(?<id>" + FlowId + @"))(?::::[\w-]+)?";

    private const string FlowLink = @"\s*(?<link><?(?:-{2,5}[->]|={2,5}[=>]|-\.{1,4}->?|~{3,5})(?:\s*\|" + FlowWords + @"\|)?|<?(?:--|==|-\.)\s*(?:""(?<t>[^""]*)""|(?<t>[^""|<>\s-][^""|<>]*?))\s*(?:-{2,5}[->]|={2,5}[=>]|\.{1,4}->?))\s*";

    [GeneratedRegex(@"^(?:graph|flowchart)(?:\s+(?:TB|TD|BT|RL|LR)|(?<bare>))$", Options, Timeout)]
    private static partial Regex FlowHeader();

    [GeneratedRegex(@"^(?:(?<open>subgraph)\s+(?:(?<named>" + FlowId + @")\s*\[" + FlowWords + @"\]|(?<named>(?<t>[^\[\]""]+))|""(?<t>[^""]+)"")|(?<close>end)|direction\s+(?:TB|TD|BT|RL|LR)|"
        + FlowNode + @"(?:\s*&\s*" + FlowNode + ")*(?:" + FlowLink + FlowNode + @"(?:\s*&\s*" + FlowNode + ")*)*)$", Options, Timeout)]
    private static partial Regex Flow();

    [GeneratedRegex(Looks, Options, Timeout)]
    private static partial Regex FlowLooks();

    // --- Sequence. A line without an arrowhead ("->") would get one.
    private const string Actor = @"[^\s:,;+<>-](?:[^:,;+<>-]*[^\s:,;+<>-])?";

    [GeneratedRegex(@"^sequenceDiagram$", Options, Timeout)]
    private static partial Regex SequenceHeader();

    [GeneratedRegex(@"^(?:(?<numbers>autonumber)(?:\s+\d+){0,2}|(?:create\s+)?(?:participant|actor)\s+(?:(?<named>[^\s@]+)\s+as\s+(?<t>.+)|(?<id>[^\s@{}]+))"
        + "|(?<id>" + Actor + @")\s*(?<message><<-->>|<<->>|-->>|->>|--x|-x|--\)|-\))\s*[+-]?\s*(?<id>" + Actor + @")\s*:\s*(?<t>.+)"
        + @"|(?:activate|deactivate|destroy)\s+" + Actor + @"|[Nn]ote\s+(?:left\s+of|right\s+of|over)\s+(?<id>" + Actor + @")(?:\s*,\s*(?<id>" + Actor + @"))?\s*:\s*(?<t>.+)"
        + @"|(?:(?<open>loop|alt|opt|par|critical|break)|else|and|option)(?:\s+(?<t>.+))?|(?<close>end))$", Options, Timeout)]
    private static partial Regex Sequence();

    [GeneratedRegex(@"^(?:links?|properties|details)\s+[^:]+:.*$", Options, Timeout)]
    private static partial Regex SequenceLinks();

    // --- Class
    private const string ClassName = @"[\p{L}\p{N}_][\p{L}\p{N}_-]*?(?:~[\p{L}\p{N}_, ]+~)?";

    [GeneratedRegex(@"^classDiagram(?:-v2)?$", Options, Timeout)]
    private static partial Regex ClassHeader();

    // A member has no "$" (static), which would be drawn as it is written.
    [GeneratedRegex(@"^(?:class\s+(?:(?<named>" + ClassName + @")\s*\[""(?<t>[^""]+)""\]|(?<id>" + ClassName + @"))\s*(?:\{\s*\}|(?<body>\{))?|(?<close>\})|(?<member><<(?<t>[^<>]+)>>)|direction\s+(?:TB|TD|BT|RL|LR)|namespace\s+(?<t>[\w.]+)\s*(?<open>\{)"
        + @"|(?<id>" + ClassName + @")\s*(?:""(?<t>[^""]+)""\s*)?(?<link>(?:<\||\*|o|<)?(?:--|\.\.)|(?:--|\.\.)(?:\|>|\*|o|>))\s*(?:""(?<t>[^""]+)""\s*)?(?<id>" + ClassName + @")(?:\s*:\s*(?<t>.+))?"
        + @"|(?<id>" + ClassName + @")\s*:\s*(?<w>(?:(?!--|\.\.)[^$<>])+)|note\s+(?:for\s+" + ClassName + @"\s+)?""(?<t>[^""]+)""|(?<member>(?<w>[+\-#~]?\s*[\p{L}_][^$:<>]*)))$", Options, Timeout)]
    private static partial Regex Class();

    [GeneratedRegex(@"^(?:(?<look>style|classDef)|cssClass|click|callback|link)\s+\S.*$", Options, Timeout)]
    private static partial Regex ClassLooks();

    // --- State
    [GeneratedRegex(@"^stateDiagram(?:-v2)?$", Options, Timeout)]
    private static partial Regex StateHeader();

    private const string StateName = @"(?:\[\*\]|(?<id>[\p{L}\p{N}_][\p{L}\p{N}_.]*))(?::::[\w-]+)?";

    [GeneratedRegex(@"^(?:" + StateName + @"\s*(?<link>-->)\s*" + StateName + @"(?:\s*:\s*(?<t>.+))?|(?<says>state\s+""(?<t>[^""]+)""\s+as\s+(?<named>\w+))|state\s+""(?<t>[^""]+)""\s+as\s+(?<named>\w+)\s*(?<open>\{)|state\s+(?<named>\w+)\s*<<(?:choice|fork|join)>>|state\s+(?<id>\w+)\s*(?<open>\{)|(?<close>\})"
        + @"|(?<says>(?<named>\w+)\s*:\s*(?<t>.+))|direction\s+(?:TB|TD|BT|RL|LR)|hide\s+empty\s+description|[Nn]ote\s+(?:left|right)\s+of\s+(?<id>\w+)(?:\s*:\s*(?<t>.+)|(?<note>)))$", Options, Timeout)]
    private static partial Regex State();

    [GeneratedRegex(@"^(?:(?<look>style|classDef)|class|click)\s+\S.*$", Options, Timeout)]
    private static partial Regex StateLooks();

    // --- Entity relationship
    [GeneratedRegex(@"^erDiagram$", Options, Timeout)]
    private static partial Regex EntityHeader();

    [GeneratedRegex(@"^(?:(?<id>[\p{L}\p{N}_-]+?)\s*(?<link>(?:\|\||\|o|\}\||\}o)(?:--|\.\.)(?:\|\||o\||\|\{|o\{))\s*(?<id>[\p{L}\p{N}_-]+)(?:\s*:\s*(?:""(?<t>[^""]*)""|(?<t>[^""]+)))?"
        + @"|(?:(?<named>[\p{L}\p{N}_-]+)\s*\[(?:""(?<t>[^""]+)""|(?<t>[^""\]]+))\]|(?<id>[\p{L}\p{N}_-]+))\s*(?:\{\s*\}|(?<body>\{))|(?<close>\})|direction\s+(?:TB|TD|BT|RL|LR)"
        + @"|(?<member>(?<t>[\p{L}\p{N}_()\[\]-]+)\s+(?<t>[\p{L}\p{N}_()\[\]-]+)(?:\s+(?<t>PK|FK|UK))?))$", Options, Timeout)]
    private static partial Regex Entity();

    // --- Gantt: days only, as the axis has no hours. Days left out ("excludes") would end a task on another day than they
    // should, and of two tags on a task only one would show.
    private const string GanttDate = @"(?<date>\d[\d/. -]*\d)";

    [GeneratedRegex(@"^gantt$", Options, Timeout)]
    private static partial Regex GanttHeader();

    [GeneratedRegex(@"^(?:title\s+(?<t>.+)|dateFormat\s+(?<format>(?:YYYY|YY|MM?|DD?|[-/. ])+)|(?:axisFormat|tickInterval|weekday)\s+.+|todayMarker\s+(?:(?<off>off)|.+)|section\s+(?<t>.+)"
        + @"|(?!title|dateFormat|axisFormat|section)(?<t>[^:]+?)\s*:\s*(?:(?:active|done|crit|milestone)\s*,\s*)?(?:(?:(?<task>[\p{L}\p{N}_-]+)\s*,\s*)?(?<start>" + GanttDate + @"|after(?:\s+(?<after>[\p{L}\p{N}_-]+))+)\s*,\s*)?(?<end>" + GanttDate + @"|\d{1,3}(?:\.\d)?[dwMy]))$", Options, Timeout)]
    private static partial Regex Gantt();

    [GeneratedRegex(@"^click\s+\S.*$", Options, Timeout)]
    private static partial Regex GanttLinks();

    // --- Pie
    [GeneratedRegex(@"^pie(?:\s+showData)?(?:\s+title\s+(?<t>.+))?$", Options, Timeout)]
    private static partial Regex PieHeader();

    [GeneratedRegex(@"^(?:showData|title\s+(?<t>.+)|""(?<t>[^""]+)""\s*:\s*[\d.]+)$", Options, Timeout)]
    private static partial Regex Pie();

    // --- User journey
    [GeneratedRegex(@"^journey$", Options, Timeout)]
    private static partial Regex JourneyHeader();

    [GeneratedRegex(@"^(?:(?:title|section)\s+(?<t>.+)|(?!title|section)(?<t>[^:]+?)\s*:\s*[1-5]\s*(?::\s*(?<t>[^,:]+)(?:,(?<t>[^,:]+))*)?)$", Options, Timeout)]
    private static partial Regex Journey();

    // --- Requirement
    [GeneratedRegex(@"^requirementDiagram$", Options, Timeout)]
    private static partial Regex RequirementHeader();

    [GeneratedRegex(@"^(?:(?:requirement|functionalRequirement|interfaceRequirement|performanceRequirement|physicalRequirement|designConstraint|element)\s+(?<t>(?<named>[\w ""-]+?))\s*(?<body>\{)|(?<close>\})|direction\s+(?:TB|TD|BT|RL|LR)"
        + @"|(?<member>(?:id|text|risk|verifymethod|type|docref)\s*:\s*(?<t>.+))|(?<t>(?<id>[\w ""-]+?))\s+(?<link>-)\s+(?<t>\w+)\s+->\s+(?<t>(?<id>[\w ""-]+))|(?<t>(?<id>[\w ""-]+?))\s+(?<link><-)\s+(?<t>\w+)\s+-\s+(?<t>(?<id>[\w ""-]+)))$", Options | RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex Requirement();

    // --- Git graph
    [GeneratedRegex(@"^gitGraph(?:\s+(?:LR|TB|BT))?\s*:?$", Options, Timeout)]
    private static partial Regex GitHeader();

    [GeneratedRegex(@"^(?:commit(?:\s+(?:id|tag)\s*:\s*""(?<t>[^""]+)""|\s+type\s*:\s*(?:NORMAL|HIGHLIGHT|REVERSE)|\s+(?:msg\s*:\s*)?""(?<t>[^""]+)"")*|branch\s+""?(?<t>[^\s""]+)""?(?:\s+order\s*:\s*\d+)?|(?:checkout|switch)\s+\S+"
        + @"|merge\s+\S+(?:\s+(?:id|tag)\s*:\s*""(?<t>[^""]+)""|\s+type\s*:\s*(?:NORMAL|HIGHLIGHT|REVERSE))*|cherry-pick\s+id\s*:\s*""(?<t>[^""]+)"")$", Options, Timeout)]
    private static partial Regex Git();

    // --- Timeline
    [GeneratedRegex(@"^timeline$", Options, Timeout)]
    private static partial Regex TimelineHeader();

    [GeneratedRegex(@"^(?:(?:title|section)\s+(?<t>.+)|(?!title|section)(?<t>[^:]+)(?::(?<t>[^:]+))+|(?::(?<t>[^:]+))+)$", Options, Timeout)]
    private static partial Regex Timeline();
}
