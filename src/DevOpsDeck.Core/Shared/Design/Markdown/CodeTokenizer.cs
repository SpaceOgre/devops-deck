using System.Diagnostics;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>A run of a line's characters of one <see cref="SyntaxKind"/>.</summary>
public readonly record struct SyntaxToken(int Length, SyntaxKind Kind);

/// <summary>
/// One tokenised line of code, reached from the line before it: the same text after the same lines is the same
/// <see cref="CodeLine"/>, so a block is found again line by line (<see cref="CodeTokenizer.Find"/>).
/// </summary>
public sealed class CodeLine
{
    internal CodeLine(string text, SyntaxToken[] tokens, IStateStack end)
    {
        Text = text;
        Tokens = tokens;
        End = end;
    }

    /// <summary>The line's text, without its line end.</summary>
    public string Text { get; }

    /// <summary>The line's tokens in order, covering all of it (one plain token for a line left plain; none for an empty one).</summary>
    public IReadOnlyList<SyntaxToken> Tokens { get; }

    /// <summary>The grammar's state at the end of the line, which the next line starts from.</summary>
    internal IStateStack End { get; }
}

/// <summary>
/// Syntax colours for code, from TextMateSharp's grammars (<see cref="CodeLanguages"/>) mapped to our
/// <see cref="SyntaxKind"/>s (<see cref="SyntaxScopes"/>). It holds no Avalonia type, so another view of code (the diff
/// viewer) can use it as is.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><see cref="Tokenize"/> is slow and runs off the UI thread: compiling a grammar's expressions takes hundreds of
/// milliseconds the first time, and a long block hundreds more. Calls are serialised (TextMate's registry and grammars
/// are not thread-safe).</item>
/// <item><see cref="Find"/> only reads what was tokenised and never waits for it, so the UI thread can call it while a
/// block is being tokenised.</item>
/// <item>A block of more than <see cref="MaxLines"/> lines or <see cref="MaxChars"/> characters is not tokenised (it
/// stays plain), nor a line longer than <see cref="MaxLineLength"/> (that line stays plain, the next goes on from the
/// state before it).</item>
/// <item>It keeps at most about <see cref="CacheBudget"/> characters of lines; beyond that it starts again empty.
/// Nothing in it refers to a view.</item>
/// </list>
/// </remarks>
public sealed class CodeTokenizer
{
    /// <summary>The most lines a block may have to be coloured.</summary>
    public const int MaxLines = 2_000;

    /// <summary>The most characters a block may have to be coloured.</summary>
    public const int MaxChars = 200_000;

    /// <summary>
    /// The longest line that is tokenised; a longer one (minified JSON) stays plain, as editors do, because a deeply
    /// nested line takes far longer than its length suggests.
    /// </summary>
    public const int MaxLineLength = 500;

    /// <summary>About how many characters of lines are kept.</summary>
    public const int CacheBudget = 4_000_000;

    /// <summary>The longest a line is tokenised for (it includes compiling the grammar's expressions); then it stays plain.</summary>
    internal static readonly TimeSpan LineTimeLimit = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _lineTimeLimit;

    private readonly Lock _grammarGate = new();
    private readonly Lock _cacheGate = new();
    private readonly Dictionary<string, IGrammar?> _grammars = new(StringComparer.Ordinal);
    private Dictionary<(string Language, CodeLine? Previous, string Text), CodeLine> _lines = [];
    private long _chars;
    private RegistryOptions? _options;
    private Registry? _registry;

    /// <summary>A tokenizer with the app's per-line time limit (<see cref="LineTimeLimit"/>).</summary>
    public CodeTokenizer()
        : this(LineTimeLimit)
    {
    }

    /// <summary>
    /// A tokenizer with its own per-line time limit. Tests that check what a grammar produces give it a generous one, so a
    /// machine busy with other builds (the first use of a grammar compiles its expressions) does not turn a line plain.
    /// </summary>
    internal CodeTokenizer(TimeSpan lineTimeLimit) => _lineTimeLimit = lineTimeLimit;

    /// <summary>The one the app uses: every view shares its grammars and its lines.</summary>
    public static CodeTokenizer Shared { get; } = new();

    /// <summary>How many characters of lines are kept now.</summary>
    public long CachedChars
    {
        get
        {
            lock (_cacheGate)
            {
                return _chars;
            }
        }
    }

    /// <summary>Whether a block of these lines is small enough to colour (<see cref="MaxLines"/>, <see cref="MaxChars"/>).</summary>
    public static bool IsWithinCap(IReadOnlyCollection<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count > MaxLines)
        {
            return false;
        }

        long chars = 0;
        foreach (var line in lines)
        {
            chars += line.Length + 1;
        }

        return chars <= MaxChars;
    }

    /// <summary>
    /// The tokenised line <paramref name="text"/> of language <paramref name="language"/> (a <see cref="CodeLanguages"/>
    /// id) that follows <paramref name="previous"/> (null for a block's first line), or null when it has not been
    /// tokenised. Never waits for <see cref="Tokenize"/>.
    /// </summary>
    public CodeLine? Find(string language, CodeLine? previous, ReadOnlySpan<char> text)
    {
        var key = (language, previous, text.ToString());
        lock (_cacheGate)
        {
            return _lines.GetValueOrDefault(key);
        }
    }

    /// <summary>
    /// Tokenises a block's lines, keeping each for <see cref="Find"/>; lines already kept are not tokenised again.
    /// Slow: call it off the UI thread. A block over the cap, of a language without a grammar, or whose colours would
    /// take more than <paramref name="maxRuns"/> runs (<see cref="RunsOf"/>) is not kept.
    /// </summary>
    /// <returns>Whether the block's lines are kept (now or from before): it can be coloured.</returns>
    public bool Tokenize(
        string language, IReadOnlyList<string> lines, int maxRuns = int.MaxValue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(lines);
        if (!IsWithinCap(lines))
        {
            return false;
        }

        lock (_grammarGate)
        {
            if (GrammarOf(language) is not { } grammar)
            {
                return false;
            }

            // The whole block first: it is kept only if its runs fit.
            var block = new List<(CodeLine Line, CodeLine? Previous, bool IsNew)>(lines.Count);
            CodeLine? previous = null;
            IStateStack? state = null;
            foreach (var text in lines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var known = Find(language, previous, text);
                CodeLine line;
                if (known is not null)
                {
                    line = known;
                }
                else
                {
                    var (tokens, end) = TokenizeLine(grammar, text, state, _lineTimeLimit);
                    line = new CodeLine(text, tokens, end);
                }

                block.Add((line, previous, known is null));
                previous = line;
                state = line.End;
            }

            if (RunsOf(block.Select(b => b.Line.Tokens)) > maxRuns)
            {
                return false;
            }

            MakeRoomFor(lines);
            lock (_cacheGate)
            {
                foreach (var (line, before, isNew) in block)
                {
                    if (isNew && _lines.TryAdd((language, before, line.Text), line))
                    {
                        _chars += line.Text.Length + 1;
                    }
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Tokenises a whole file's lines in order, for the diff viewer, without keeping them (a file is shown once, and its
    /// lines would only push code blocks out of the cache). Null when the language has no grammar. Slow: call it off the
    /// UI thread; the caller applies its own size cap. A line over <see cref="MaxLineLength"/> or the time limit is one
    /// plain token, as in <see cref="Tokenize"/>.
    /// </summary>
    public SyntaxToken[][]? TokenizeFile(string language, IReadOnlyList<string> lines, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(lines);
        IGrammar grammar;
        lock (_grammarGate)
        {
            if (GrammarOf(language) is not { } found)
            {
                return null;
            }

            grammar = found;
        }

        // TextMate's grammar objects are not documented as safe for two threads at once: one file at a time, as
        // Tokenize does.
        lock (_grammarGate)
        {
            var result = new SyntaxToken[lines.Count][];
            IStateStack? state = null;
            for (var i = 0; i < lines.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (tokens, end) = TokenizeLine(grammar, lines[i], state, _lineTimeLimit);
                result[i] = tokens;
                state = end;
            }

            return result;
        }
    }

    /// <summary>
    /// How many runs of one colour a block's lines make when drawn as one text: neighbouring tokens of one kind are one
    /// run, across line ends, as MarkView joins them. Laying out a text takes time in proportion to the square of its
    /// runs, so this is what a block's cost on the UI thread grows with.
    /// </summary>
    public static int RunsOf(IEnumerable<IReadOnlyList<SyntaxToken>> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var runs = 0;
        SyntaxKind? open = null;
        foreach (var line in lines)
        {
            foreach (var token in line)
            {
                if (token.Length > 0 && token.Kind != open)
                {
                    runs++;
                    open = token.Kind;
                }
            }
        }

        return runs;
    }

    /// <summary>Forgets every kept line (tests).</summary>
    internal void Clear()
    {
        lock (_cacheGate)
        {
            _lines = [];
            _chars = 0;
        }
    }

    private void MakeRoomFor(IReadOnlyList<string> lines)
    {
        long needed = lines.Sum(l => (long)l.Length + 1);
        lock (_cacheGate)
        {
            if (_chars + needed > CacheBudget)
            {
                _lines = [];
                _chars = 0;
            }
        }
    }

    // Under _grammarGate.
    private IGrammar? GrammarOf(string language)
    {
        if (_grammars.TryGetValue(language, out var known))
        {
            return known;
        }

        // The theme is TextMate's, needed to create the options; its colours are never used.
        _options ??= new RegistryOptions(ThemeName.DarkPlus);
        _registry ??= new Registry(_options);
        var scope = _options.GetScopeByLanguageId(language);
        var grammar = scope is null ? null : _registry.LoadGrammar(scope);
        _grammars[language] = grammar;
        return grammar;
    }

    private static (SyntaxToken[] Tokens, IStateStack End) TokenizeLine(IGrammar grammar, string text, IStateStack? start, TimeSpan limit)
    {
        if (text.Length > MaxLineLength)
        {
            return (Plain(text), start ?? StateStack.NULL);
        }

        var watch = Stopwatch.StartNew();
        var result = grammar.TokenizeLine(text.AsMemory(), start, limit);
        if (watch.Elapsed >= limit)
        {
            // Stopped by the limit: the tokens found so far would be partial.
            return (Plain(text), start ?? StateStack.NULL);
        }

        // The tokens cover the whole line, gaps included, so the text sliced from them is the line.
        var tokens = new List<SyntaxToken>(result.Tokens.Length);
        var position = 0;
        for (var i = 0; i < result.Tokens.Length; i++)
        {
            var from = Math.Clamp(result.Tokens[i].StartIndex, position, text.Length);
            var to = i + 1 < result.Tokens.Length ? Math.Clamp(result.Tokens[i + 1].StartIndex, from, text.Length) : text.Length;
            Add(tokens, from - position, SyntaxKind.Plain);
            Add(tokens, to - from, SyntaxScopes.KindOf(result.Tokens[i].Scopes));
            position = to;
        }

        Add(tokens, text.Length - position, SyntaxKind.Plain);
        return ([.. tokens], result.RuleStack);
    }

    private static SyntaxToken[] Plain(string text) => text.Length == 0 ? [] : [new SyntaxToken(text.Length, SyntaxKind.Plain)];

    // Adds a run, joined to the one before when it is of the same kind.
    private static void Add(List<SyntaxToken> tokens, int length, SyntaxKind kind)
    {
        if (length <= 0)
        {
            return;
        }

        if (tokens.Count > 0 && tokens[^1].Kind == kind)
        {
            tokens[^1] = tokens[^1] with { Length = tokens[^1].Length + length };
        }
        else
        {
            tokens.Add(new SyntaxToken(length, kind));
        }
    }
}
