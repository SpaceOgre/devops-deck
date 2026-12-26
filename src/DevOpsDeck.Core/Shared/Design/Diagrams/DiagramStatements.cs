using System.Text.RegularExpressions;
using Mermaider.Models;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>How a kind reads a semicolon that is in no quotes and ends no character's name ("&amp;lt;").</summary>
internal enum Semicolon
{
    /// <summary>It is a character like any other.</summary>
    IsText,

    /// <summary>The next statement starts after it; not in quotes or brackets.</summary>
    EndsStatement,

    /// <summary>The next statement starts after it, wherever it stands.</summary>
    EndsStatementAnywhere,

    /// <summary>Mermaid cannot read the line.</summary>
    IsRefused,
}

/// <summary>
/// One kind of diagram and the statements of it that are drawn whole, each in its exact form. <see cref="Said"/> reads what a
/// statement says from the groups of <see cref="Statement"/>. These mean the same in every kind: <c>id</c> is a part's name and
/// <c>named</c> one that comes with a label, <c>t</c> are words, <c>link</c> is a line between parts, <c>open</c> and
/// <c>close</c> are the ends of a group of statements, <c>body</c> starts one that holds only <see cref="Member"/>s, and
/// <c>note</c> starts words that end with "end note". A <c>node</c> is a name with its label, and <c>says</c> a whole statement
/// that labels one: the library does not know it after the name was used without.
/// </summary>
internal sealed partial record DiagramStatements(string Name, DiagramTypes Type, Regex Header, Regex Statement, Func<DiagramSaid> Said)
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;
    private const int Timeout = 250;

    // The lines taken out before drawing, whole and nothing like them: looks (the app's own colours are used) and links,
    // which do nothing here. A line that is also a statement is one.
    private const string Names = @"[^\s,;""]+(?:\s*,\s*[^\s,;""]+)*";
    private const string Css = @"\s+[\w-]+\s*:\s*[^\s:;].*";
    private const string Quoted = @"""[^""]*""";
    private const string Style = @"(?<look>style\s+" + Names + Css + @"|classDef\s+" + Names + Css + ")";
    private const string UseClass = @"class\s+" + Names + @"\s+[\w-]+";
    private const string Call = @"(?:call\s+)?[\p{L}_$][\w.$]*(?:\([^)]*\))?";
    private const string Click = @"click\s+[^\s""]+\s+(?:(?:href\s+)?" + Quoted + @"(?:\s+" + Quoted + @")?(?:\s+_\w+)?|" + Call + @"(?:\s+" + Quoted + ")?)";

    /// <summary>Lines taken out before drawing: looks (<c>look</c>) and links.</summary>
    public Regex Left { get; init; } = Nothing();

    /// <summary>What may stand in a <c>body</c>, and its end. Nothing else is looked for there: a member may be named "style".</summary>
    public Regex Member { get; init; } = Nothing();

    /// <summary>A "title" line is not in the drawing, so the app shows it.</summary>
    public bool TitleIsLost { get; init; }

    public Semicolon Semicolon { get; init; }

    /// <summary>
    /// The most links a text may have, and how many more links than parts. Placing them takes far more time the more there
    /// are of both, and the library does not end in time by itself for every kind.
    /// </summary>
    public (int Links, int Extra) Most { get; init; } = (int.MaxValue, int.MaxValue);

    /// <summary>What a drawing of this kind lacks, said under it unless the text turns it off (<c>off</c>).</summary>
    public string? Lacks { get; init; }

    /// <summary>The kinds Azure DevOps draws in a wiki.</summary>
    public static IReadOnlyList<DiagramStatements> All { get; } =
    [
        new("Flowchart", DiagramTypes.Flowchart, FlowHeader(), Flow(), () => new SaidFlow()) { Left = FlowLeft(), Semicolon = Semicolon.EndsStatement, Most = (160, 60) },
        new("Sequence diagram", DiagramTypes.Sequence, SequenceHeader(), Sequence(), () => new SaidMessages()) { Left = SequenceLeft(), Semicolon = Semicolon.EndsStatementAnywhere, TitleIsLost = true },
        new("Class diagram", DiagramTypes.Class, ClassHeader(), Class(), () => new SaidClasses()) { Left = ClassLeft(), Member = ClassMember(), Semicolon = Semicolon.IsRefused, Most = (100, 30) },
        new("State diagram", DiagramTypes.State, StateHeader(), State(), () => new SaidStates()) { Left = StateLeft(), Semicolon = Semicolon.IsRefused, Most = (160, 60) },
        new("Entity relationship diagram", DiagramTypes.Er, EntityHeader(), Entity(), () => new SaidEntities()) { Left = PlainLeft(), Member = EntityMember(), Semicolon = Semicolon.IsRefused, Most = (45, 10) },
        new("Gantt chart", DiagramTypes.Gantt, GanttHeader(), Gantt(), () => new SaidTasks()) { Left = GanttLeft(), Lacks = "The line for today is not drawn." },
        new("Pie chart", DiagramTypes.Pie, PieHeader(), Pie(), () => new SaidSlices()),
        new("User journey", DiagramTypes.Journey, JourneyHeader(), Journey(), () => new SaidJourney()) { Semicolon = Semicolon.IsRefused },
        new("Requirement diagram", DiagramTypes.Requirement, RequirementHeader(), Requirement(), () => new SaidRequirements()) { Left = PlainLeft(), Member = RequirementMember(), Most = (60, 15) },
        new("Git graph", DiagramTypes.GitGraph, GitHeader(), Git(), () => new SaidCommits()) { TitleIsLost = true },
        new("Timeline", DiagramTypes.Timeline, TimelineHeader(), Timeline(), () => new SaidPeriods()),
    ];

    [GeneratedRegex("(?!)")]
    private static partial Regex Nothing();

    [GeneratedRegex("^(?:" + Style + "|" + UseClass + ")$", Options, Timeout)]
    private static partial Regex PlainLeft();

    // --- Flowchart: nodes with a shape, "&", links with words in or after them, subgraphs. "---ops" is refused: Mermaid
    // takes the "o" or "x" as the line's end.
    private const string FlowWords = @"\s*(?:""(?<t>[^""]*)""|(?<t>[^""\[\](){}|]+?))\s*";

    private const string FlowShape = @"(?:\[\[" + FlowWords + @"\]\]|\[\(" + FlowWords + @"\)\]|\[[/\\]" + FlowWords + @"[/\\]\]|\[" + FlowWords + @"\]|\(\(\(" + FlowWords + @"\)\)\)|\(\(" + FlowWords
        + @"\)\)|\(\[" + FlowWords + @"\]\)|\(" + FlowWords + @"\)|\{\{" + FlowWords + @"\}\}|\{" + FlowWords + @"\}|>" + FlowWords + @"\])";

    private const string FlowId = @"(?!-)(?:[\p{L}\p{N}_./]|-(?![-.=>]))+";

    private const string FlowNode = "(?:(?<node>(?<named>" + FlowId + ")" + FlowShape + ")|(?<id>" + FlowId + @"))(?::::[\w-]+)?";

    // The end of a line, one for each family. As Mermaid reads it, the first one in a link's words ends it, one of another
    // family does not, and an "x" or "o" right before it is a part of it: such words are refused. So is a name that ends so
    // after a number or a letter outside of ASCII, where Mermaid starts to read anew.
    private const string SolidEnd = "(?<end>-{2,5}>|-{3,6}(?![-xo]))";

    private const string ThickEnd = "(?<end>={2,5}>|={3,6}(?![=xo]))";

    private const string DottedEnd = @"\.{1,5}-(?:>|(?![xo])))";

    private const string FlowQuoted = @"\s*""(?<t>[^""]*)""\s*";

    private const string FlowLink = @"(?:\s+|(?<!(?<![\w./-])[0-9]+[xo]|[^\x00-\x7F][xo]))(?<link>(?<start><)?(?:" + SolidEnd + "|" + ThickEnd + "|(?<end>-" + DottedEnd + @")(?:\s*\|" + FlowWords + @"\|)?|(?<end>~{3,5}(?!~))"
        + @"|(?<start><)?--(?![-xo>])(?:" + FlowQuoted + @"|\s*(?<t>(?!\s)(?:[^""|<>-]|-(?!-))+?)\s*(?<![xo]))" + SolidEnd
        + @"|(?<start><)?==(?![=xo>])(?:" + FlowQuoted + @"|\s*(?<t>(?!\s)(?:[^""|<>=]|=(?!=))+?)\s*(?<![xo]))" + ThickEnd
        + @"|(?<start><)?-\.(?!\.|-)(?:" + FlowQuoted + @"|\s*(?<t>(?!\s)(?:[^""|<>.-]|-(?!\.+-)|\.(?!\.*-))+?)\s*(?<![xo]))(?<end>-?" + DottedEnd + @")\s*";

    [GeneratedRegex(@"^(?:graph|flowchart)(?:\s+(?<way>TB|TD|BT|RL|LR))?$", Options, Timeout)]
    private static partial Regex FlowHeader();

    [GeneratedRegex(@"^(?:(?<open>subgraph)\s+(?:(?<named>" + FlowId + @")\s*\[" + FlowWords + @"\]|(?<named>(?<t>[^\[\]""]+))|""(?<t>[^""]+)"")|(?<close>end)|(?<inner>direction)\s+(?:TB|TD|BT|RL|LR)|"
        + FlowNode + @"(?:(?:\s+&\s+|" + FlowLink + ")" + FlowNode + ")*)$", Options, Timeout)]
    private static partial Regex Flow();

    [GeneratedRegex("^(?:" + Style + @"|(?<look>linkStyle\s+(?:default|\d+(?:\s*,\s*\d+)*)(?:\s+interpolate\s+\w+)?(?:" + Css + ")?)|" + UseClass + "|" + Click + ")$", Options, Timeout)]
    private static partial Regex FlowLeft();

    // --- Sequence. A name goes on to the first " as ". Mermaid takes its words in capitals too, but not the name of the kind.
    private const string Actor = @"[^\s:,;+<>-](?:(?:[^:,;+<>-]|-(?![-x)>]))*[^\s:,;+<>-])?";

    private const string ActorBeforeWords = @"[^\s:,;+<>-](?:(?:[^:,;+<>-]|-(?![-x)>]))*?[^\s:,;+<>-])??";

    // A line that starts with one of these is no message, whatever else is in it.
    private const string NoActor = @"(?!(?:loop|alt|opt|par|critical|break|else|and|option|rect|box|note|participant|actor|create|destroy|activate|deactivate|autonumber|title|end|links?|properties|details)\s+[^\s<-])";

    [GeneratedRegex(@"^sequenceDiagram$", Options, Timeout)]
    private static partial Regex SequenceHeader();

    [GeneratedRegex(@"^(?:(?<numbers>autonumber)(?:\s+(?<stop>off)|(?:\s+(?<number>\d{1,6})){0,2})|(?<create>create\s+)?(?<who>participant|actor)\s+(?!\S*@)(?:(?<named>" + ActorBeforeWords + @")\s+as\s+(?<t>.+)|(?<id>" + Actor + "))"
        + "|" + NoActor + "(?<id>" + Actor + @")\s*(?<message><<-->>|<<->>|-->>|->>|-->|->|--x|-x|--\)|-\))\s*(?<turn>[+-])?\s*(?<id>" + Actor + @")\s*:\s*(?<t>.*)"
        + @"|(?<turn>activate|deactivate|destroy)\s+(?<on>" + Actor + @")|note\s+(?:(?<side>left|right)\s+of|(?<side>over))\s+(?<id>" + Actor + @")(?:\s*,\s*(?<id>" + Actor + @"))?\s*:\s*(?<t>.+)"
        + @"|(?:(?<open>loop|alt|opt|par|critical|break)|(?<part>else|and|option))(?:\s+(?<t>.+))?|(?<open>rect)(?:\s+(?<look>.+))?|(?<open>(?<box>box))(?:\s+(?<t>.+))?|(?<close>end))$", Options | RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex Sequence();

    [GeneratedRegex(@"^(?:link\s+" + Actor + @"\s*:.+@.+|(?:links|properties)\s+" + Actor + @"\s*:\s*\{.*\}|details\s+" + Actor + @"\s*:.+)$", Options | RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex SequenceLeft();

    // --- Class
    private const string ClassName = @"[\p{L}\p{N}_][\p{L}\p{N}_-]*?(?:~[\p{L}\p{N}_, ]+~)?";

    [GeneratedRegex(@"^classDiagram(?:-v2)?$", Options, Timeout)]
    private static partial Regex ClassHeader();

    [GeneratedRegex(@"^(?:class\s+(?:(?<named>" + ClassName + @")\s*\[""(?<t>[^""]+)""\]|(?<id>" + ClassName + @"))\s*(?:\{\s*\}|(?<body>\{))?|(?<close>\})|(?<inner>direction)\s+(?:TB|TD|BT|RL|LR)|namespace\s+(?<space>[\w.]+)\s*(?<open>\{)"
        + @"|(?<id>" + ClassName + @")\s*(?:""(?<many>[^""]+)""\s*)?(?<link>(?:<\||\*|(?<![\p{L}\p{N}_-])o|<)?(?:--|\.\.)|(?:--|\.\.)(?:\|>|\*|o(?![\p{L}\p{N}_-])|>))\s*(?:""(?<many>[^""]+)""\s*)?(?<id>" + ClassName + @")(?:\s*:\s*(?<t>.+))?"
        + @"|(?<id>" + ClassName + @")\s*:\s*(?<row>(?:(?!--|\.\.)[^$<>{}])+)|note\s+(?:for\s+(?<about>" + ClassName + @")\s+)?""(?<remark>[^""]+)"")$", Options, Timeout)]
    private static partial Regex Class();

    // It has no "$" (static), which would be drawn as it is written.
    [GeneratedRegex(@"^(?:(?<close>\})|<<(?<kind>[^<>]+)>>|(?<row>[+\-#~]?\s*[\p{L}_](?:[^$:<>{}]*|[^$<>{}()]*)))$", Options, Timeout)]
    private static partial Regex ClassMember();

    [GeneratedRegex("^(?:" + Style + @"|cssClass\s+" + Quoted + @"\s+[\w-]+|" + Click + @"|callback\s+[^\s""]+\s+" + Quoted + @"(?:\s+" + Quoted + @")?|link\s+[^\s""]+\s+" + Quoted + @"(?:\s+" + Quoted + @")?(?:\s+_\w+)?)$", Options, Timeout)]
    private static partial Regex ClassLeft();

    // --- State
    [GeneratedRegex(@"^stateDiagram(?:-v2)?$", Options, Timeout)]
    private static partial Regex StateHeader();

    private const string StateName = @"(?<id>\[\*\]|[\p{L}\p{N}_][\p{L}\p{N}_.]*)(?::::[\w-]+)?";

    [GeneratedRegex(@"^(?:" + StateName + @"\s*(?<link>-->)\s*" + StateName + @"(?:\s*:\s*(?<t>.+))?|(?<says>state\s+""(?<t>[^""]+)""\s+as\s+(?<named>\w+))|state\s+""(?<t>[^""]+)""\s+as\s+(?<named>\w+)\s*(?<open>\{)|state\s+(?<named>\w+)\s*<<(?<shape>choice|fork|join)>>|state\s+(?<id>\w+)\s*(?<open>\{)|(?<close>\})"
        + @"|(?<says>(?<named>\w+)\s*:\s*(?<t>.+))|(?<inner>direction)\s+(?:TB|TD|BT|RL|LR)|hide\s+empty\s+description|[Nn]ote\s+(?:left|right)\s+of\s+(?<id>\w+)(?:\s*:\s*(?<remark>.+)|(?<note>)))$", Options, Timeout)]
    private static partial Regex State();

    [GeneratedRegex("^(?:" + Style + "|" + UseClass + "|" + Click + ")$", Options, Timeout)]
    private static partial Regex StateLeft();

    // --- Entity relationship
    [GeneratedRegex(@"^erDiagram$", Options, Timeout)]
    private static partial Regex EntityHeader();

    [GeneratedRegex(@"^(?:(?<id>[\p{L}\p{N}_-]+?)\s*(?<link>(?:\|\||\|o|\}\||\}o)(?:--|\.\.)(?:\|\||o\||\|\{|o\{))\s*(?<id>[\p{L}\p{N}_-]+)(?:\s*:\s*(?:""(?<t>[^""]*)""|(?<t>[^""]+)))?"
        + @"|(?:(?<named>[\p{L}\p{N}_-]+)\s*\[(?:""(?<t>[^""]+)""|(?<t>[^""\]]+))\]|(?<id>[\p{L}\p{N}_-]+))\s*(?:\{\s*\}|(?<body>\{)|(?<bare>))|direction\s+(?:TB|TD|BT|RL|LR))$", Options, Timeout)]
    private static partial Regex Entity();

    [GeneratedRegex(@"^(?:(?<close>\})|(?<column>[\p{L}\p{N}_()\[\]-]+)\s+(?<column>[\p{L}\p{N}_()\[\]-]+)(?:\s+(?<column>PK|FK|UK))?(?<comment>\s+""[^""]*"")?)$", Options, Timeout)]
    private static partial Regex EntityMember();

    // --- Gantt: days only, as the axis has no hours. Days left out ("excludes") would end a task on another day than they
    // should. A task's tags may stand in any order; SaidTasks says which go together.
    private const string GanttDate = @"(?<date>\d[\d/. -]*\d)";

    [GeneratedRegex(@"^gantt$", Options, Timeout)]
    private static partial Regex GanttHeader();

    [GeneratedRegex(@"^(?:title\s+(?<title>.+)|dateFormat\s+(?<format>(?:YYYY|YY|MM?|DD?|[-/. ])+)|axisFormat\s+(?<written>(?:[^%]|%[" + GanttAxis.Specifiers + @"])*%[" + GanttAxis.Specifiers + @"](?:[^%]|%[" + GanttAxis.Specifiers + @"])*)|(?<axis>axisFormat\s+.*%.*|tickInterval\s+\d+\s*(?:day|week|month)|weekday\s+(?:mon|tues|wednes|thurs|fri|satur|sun)day)|todayMarker\s+(?:(?<off>off)|(?:stroke|fill|color|opacity|display)[\w-]*\s*:.+)|section\s+(?<section>.+)"
        + @"|(?!(?:title|dateFormat|axisFormat|todayMarker|section)\s)(?<t>[^:]+?)\s*:\s*(?:(?<tag>active|done|crit|milestone)\s*,\s*){0,3}(?:(?:(?!(?:active|done|crit|milestone|vert)\b)(?<task>[\p{L}\p{N}_-]+)\s*,\s*)?(?<start>" + GanttDate + @"|after(?:\s+(?<after>[\p{L}\p{N}_-]+))+)\s*,\s*)?(?<end>" + GanttDate + @"|(?<length>\d{1,3}(?:\.\d)?)(?<unit>[dw])|(?<length>\d{1,3})(?<unit>[My])))$", Options, Timeout)]
    private static partial Regex Gantt();

    [GeneratedRegex(@"^click\s+" + Names + @"(?:\s+href\s+" + Quoted + @"|\s+call\s+[\p{L}_$][\w.$]*(?:\([^)]*\))?)+$", Options, Timeout)]
    private static partial Regex GanttLeft();

    // --- Pie
    [GeneratedRegex(@"^pie(?:\s+showData)?(?:\s+title\s+(?<title>.+))?$", Options, Timeout)]
    private static partial Regex PieHeader();

    [GeneratedRegex(@"^(?:title\s+(?<title>.+)|""(?<t>[^""]+)""\s*:\s*(?<value>\d+(?:\.\d+)?))$", Options, Timeout)]
    private static partial Regex Pie();

    // --- User journey
    [GeneratedRegex(@"^journey$", Options, Timeout)]
    private static partial Regex JourneyHeader();

    [GeneratedRegex(@"^(?:title\s+(?<title>.+)|section\s+(?<section>[^:]+)|(?!(?:title|section)\s)(?<t>[^:]+?)\s*:\s*(?<score>[1-5])\s*(?::\s*(?<who>[^,:]+)(?:,(?<who>[^,:]+))*)?)$", Options, Timeout)]
    private static partial Regex Journey();

    // --- Requirement
    [GeneratedRegex(@"^requirementDiagram$", Options, Timeout)]
    private static partial Regex RequirementHeader();

    private const string How = "(?<how>contains|copies|derives|satisfies|verifies|refines|traces)";

    [GeneratedRegex(@"^(?:(?<kind>requirement|functionalRequirement|interfaceRequirement|performanceRequirement|physicalRequirement|designConstraint|element)\s+(?<named>[\w ""-]+?)\s*(?<body>\{)|direction\s+(?:TB|TD|BT|RL|LR)"
        + @"|(?<id>[\w ""-]+?)\s+(?<link>-)\s+" + How + @"\s+->\s+(?<id>[\w ""-]+)|(?<id>[\w ""-]+?)\s+(?<link><-)\s+" + How + @"\s+-\s+(?<id>[\w ""-]+))$", Options | RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex Requirement();

    [GeneratedRegex(@"^(?:(?<close>\})|(?<field>id|text|risk|verifymethod|type|docref)\s*:\s*(?:""(?<t>[^""]*)""|(?<t>[^""]+)))$", Options | RegexOptions.IgnoreCase, Timeout)]
    private static partial Regex RequirementMember();

    // --- Git graph, as gitGraph.langium of Mermaid 11.4.0 has it: no space before a colon, a name without quotes only of ASCII and
    // none that starts with "title", which is read first. A remark may follow on the line.
    private const string GitKeyword = "(?:gitGraph|LR|TB|BT|commit|branch|merge|checkout|switch|cherry-pick|NORMAL|REVERSE|HIGHLIGHT)";
    private const string GitWord = @"(?!title|(?:" + GitKeyword + @"|[0-9]+)(?![\w./-]))[A-Za-z0-9_](?:[A-Za-z0-9_./-]*[A-Za-z0-9_-])?(?![\w./-])";
    private const string GitType = @"type:\s*(?<type>NORMAL|REVERSE|HIGHLIGHT)(?![\w./-])";
    private const string GitId = @"id:\s*(?:""(?<id>[^""]*)""|'(?<id>[^']*)')";
    private const string GitTag = @"tag:\s*(?:""(?<tag>[^""]*)""|'(?<tag>[^']*)')";
    private const string GitMessage = @"(?:msg:\s*)?(?:""(?<message>[^""]*)""|'(?<message>[^']*)')";
    private const string GitParent = @"parent:\s*(?:""(?<parent>[^""]*)""|'(?<parent>[^']*)')";
    private const string GitEnd = @"(?![\w./-])";

    [GeneratedRegex(@"^gitGraph(?:\s*:|\s+(?<way>LR|TB|BT)\s*:|(?<unread>[\s:].*))?(?:\s*%%(?!\{).*)?$", Options, Timeout)]
    private static partial Regex GitHeader();

    [GeneratedRegex(@"^(?:(?<commit>commit)" + GitEnd + @"(?:\s*(?:" + GitId + "|" + GitMessage + "|" + GitTag + "|" + GitType + @"))*"
        + @"|branch(?:\s+(?<branch>" + GitWord + @")|\s*(?:""(?<branch>[^""]+)""|'(?<branch>[^']+)'))(?:\s*order:\s*(?<order>[0-9]{1,9}))?"
        + @"|(?:checkout|switch)(?:\s+(?<to>" + GitWord + @")|\s*(?:""(?<to>[^""]+)""|'(?<to>[^']+)'))"
        + @"|merge(?:\s+(?<merge>" + GitWord + @")|\s*(?:""(?<merge>[^""]+)""|'(?<merge>[^']+)'))(?:\s*(?:" + GitId + "|" + GitTag + "|" + GitType + @"))*"
        + @"|(?<pick>cherry-pick)" + GitEnd + @"(?:\s*(?:" + GitId + "|" + GitTag + "|" + GitParent + @"))*"
        + @"|title(?:\s*:.*|\s.*%%.*))\s*(?:%%(?!\{).*)?$", Options, Timeout)]
    private static partial Regex Git();

    // --- Timeline. Mermaid wants a space after the colon, so "10:30" is no event at 10.
    [GeneratedRegex(@"^timeline$", Options, Timeout)]
    private static partial Regex TimelineHeader();

    [GeneratedRegex(@"^(?:title\s+(?<title>.+)|section\s+(?<section>[^:]+)|(?!(?:title|section)\s)(?<t>[^:]+)(?::\s(?<event>[^:]+))+|(?::\s(?<event>[^:]+))+)$", Options, Timeout)]
    private static partial Regex Timeline();
}
