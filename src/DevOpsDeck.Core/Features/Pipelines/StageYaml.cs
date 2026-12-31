namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>A stage as the run's YAML declares it: its name and the names of the stages it waits for.</summary>
public sealed record DeclaredStage(string Name, IReadOnlyList<string> WaitsFor);

/// <summary>Every stage of a run's YAML, in the order of the file.</summary>
public sealed record DeclaredStages(IReadOnlyList<DeclaredStage> Stages);

/// <summary>Why a run's YAML gave no stages. It never holds text of the YAML.</summary>
public enum NoStagesReason
{
    /// <summary>It has no <c>stages:</c> line.</summary>
    NoStages,

    /// <summary>A form the reader does not know.</summary>
    UnknownForm,

    /// <summary>An anchor or an alias among the lines that matter.</summary>
    AnchorOrAlias,

    /// <summary>Two stages of one name.</summary>
    NameTwice,

    /// <summary>A stage waits for one that is not there.</summary>
    UnknownName,

    /// <summary>Stages wait for each other in a circle.</summary>
    Cycle,
}

/// <summary>The stages of a run's YAML could not be read with certainty.</summary>
public sealed record NoStagesRead(NoStagesReason Reason);

/// <summary>What reading a run's YAML gave.</summary>
public union StageYaml(DeclaredStages, NoStagesRead);

/// <summary>
/// Reads from a run's expanded YAML only its stages and their <c>dependsOn</c>. Never a guess: whatever it does not know
/// gives no answer. A stage without <c>dependsOn</c> waits for the one before it in the file (documented), the first for
/// nothing. Deeper lines (jobs, scripts in block scalars) are never looked at.
/// </summary>
public static class StageYamlReader
{
    private sealed class Refused(NoStagesReason reason) : Exception
    {
        public NoStagesReason Reason { get; } = reason;
    }

    public static StageYaml Read(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        try
        {
            return new DeclaredStages(Check(Parse(lines)));
        }
        catch (Refused refused)
        {
            return new NoStagesRead(refused.Reason);
        }
    }

    // The stages as written: null dependsOn means the key was not there.
    private static List<(string Name, List<string>? DependsOn)> Parse(IReadOnlyList<string> lines)
    {
        var start = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = Clean(lines[i], i);
            if (line.StartsWith("stages:", StringComparison.Ordinal))
            {
                if (WithoutComment(line["stages:".Length..]).Length > 0)
                {
                    throw new Refused(line["stages:".Length..].TrimStart().StartsWith('*') ? NoStagesReason.AnchorOrAlias : NoStagesReason.UnknownForm);
                }

                if (start >= 0)
                {
                    throw new Refused(NoStagesReason.UnknownForm);
                }

                start = i + 1;
            }
        }

        if (start < 0)
        {
            throw new Refused(NoStagesReason.NoStages);
        }

        var stages = new List<(string Name, List<string>? DependsOn)>();
        var itemIndent = -1;
        var keyIndent = -1;
        for (var i = start; i < lines.Count; i++)
        {
            var line = Clean(lines[i], i);
            if (IsBlank(line))
            {
                continue;
            }

            var indent = Indent(line);
            var text = line[indent..];
            // How far in it stands is not known. Deeper than the stages' keys it is part of a value either way.
            if (text.StartsWith('\t') && (keyIndent < 0 || indent <= keyIndent))
            {
                throw new Refused(NoStagesReason.UnknownForm);
            }

            var isItem = text == "-" || text.StartsWith("- ", StringComparison.Ordinal);
            if (itemIndent < 0)
            {
                if (!isItem)
                {
                    throw new Refused(NoStagesReason.UnknownForm);
                }

                itemIndent = indent;
            }

            if (indent < itemIndent || (indent == itemIndent && !isItem))
            {
                if (indent != 0)
                {
                    throw new Refused(NoStagesReason.UnknownForm);
                }

                break; // the next key of the file
            }

            if (indent == itemIndent)
            {
                stages.Add((ItemName(text), null));
                // The stage's own keys stand in the column of its first one; anything deeper belongs to a value.
                keyIndent = indent + text.Length - text[1..].TrimStart().Length;
                continue;
            }

            if (indent < keyIndent)
            {
                throw new Refused(NoStagesReason.UnknownForm);
            }

            if (indent > keyIndent)
            {
                continue;
            }

            if (isItem)
            {
                continue; // a list of one of the stage's keys, such as jobs
            }

            if (text.StartsWith('&') || text.StartsWith('*') || text.StartsWith("<<", StringComparison.Ordinal))
            {
                throw new Refused(NoStagesReason.AnchorOrAlias);
            }

            var colon = text.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0 || (colon + 1 < text.Length && text[colon + 1] != ' '))
            {
                throw new Refused(NoStagesReason.UnknownForm);
            }

            var key = text[..colon].TrimEnd();
            // A key written another way could be the dependsOn that is looked for.
            if (key is ['"' or '\'', ..] || (key != "dependsOn" && string.Equals(key, "dependsOn", StringComparison.OrdinalIgnoreCase)))
            {
                throw new Refused(NoStagesReason.UnknownForm);
            }

            var value = WithoutComment(text[(colon + 1)..]);
            CheckValue(value);
            if (key == "dependsOn")
            {
                var (name, before) = stages[^1];
                if (before is not null)
                {
                    throw new Refused(NoStagesReason.UnknownForm);
                }

                stages[^1] = (name, value.Length > 0 ? Inline(value) : Block(lines, ref i, keyIndent));
            }
        }

        return stages.Count > 0 ? stages : throw new Refused(NoStagesReason.UnknownForm);
    }

    private static string ItemName(string item)
    {
        var text = item[1..].TrimStart();
        if (!text.StartsWith("stage:", StringComparison.Ordinal))
        {
            throw new Refused(text.StartsWith('*') || text.StartsWith('&') ? NoStagesReason.AnchorOrAlias : NoStagesReason.UnknownForm);
        }

        var value = WithoutComment(text["stage:".Length..]);
        CheckValue(value);
        return Scalar(value);
    }

    // An anchor, an alias, or a quoted text that goes on over the next lines: none of them is read.
    private static void CheckValue(string value)
    {
        if (value.StartsWith('&') || value.StartsWith('*'))
        {
            throw new Refused(NoStagesReason.AnchorOrAlias);
        }

        if (value.Length > 0 && value[0] is '"' or '\'' && (value.Length < 2 || value[^1] != value[0]))
        {
            throw new Refused(NoStagesReason.UnknownForm);
        }
    }

    private static List<string> Inline(string value)
    {
        if (value.StartsWith('['))
        {
            if (!value.EndsWith(']'))
            {
                throw new Refused(NoStagesReason.UnknownForm);
            }

            var inner = value[1..^1].Trim();
            return inner.Length == 0 ? [] : [.. inner.Split(',').Select(part => Scalar(Checked(part.Trim())))];
        }

        return [Scalar(value)];
    }

    private static string Checked(string value)
    {
        CheckValue(value);
        return value;
    }

    // The lines "- name" under a key without a value, at the key's column or further in.
    private static List<string> Block(IReadOnlyList<string> lines, ref int at, int keyIndent)
    {
        var names = new List<string>();
        var listIndent = -1;
        for (var i = at + 1; i < lines.Count; i++)
        {
            var line = Clean(lines[i], i);
            if (IsBlank(line))
            {
                continue;
            }

            var indent = Indent(line);
            var text = line[indent..];
            if (indent <= keyIndent && text.StartsWith('\t'))
            {
                throw new Refused(NoStagesReason.UnknownForm);
            }

            if (indent < keyIndent || !text.StartsWith('-') || (listIndent >= 0 && indent != listIndent))
            {
                if (listIndent >= 0 && indent > listIndent)
                {
                    throw new Refused(NoStagesReason.UnknownForm);
                }

                break;
            }

            listIndent = indent;
            if (!text.StartsWith("- ", StringComparison.Ordinal))
            {
                throw new Refused(NoStagesReason.UnknownForm);
            }

            names.Add(Scalar(Checked(WithoutComment(text[2..]))));
            at = i;
        }

        return names.Count > 0 ? names : throw new Refused(NoStagesReason.UnknownForm);
    }

    // A plain or quoted name; nothing that could be another structure.
    private static string Scalar(string value)
    {
        if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0])
        {
            var quoted = value[1..^1];
            if (quoted.Length == 0 || quoted.Contains(value[0], StringComparison.Ordinal) || quoted.Contains('\\', StringComparison.Ordinal))
            {
                throw new Refused(NoStagesReason.UnknownForm);
            }

            return quoted;
        }

        if (value.Length == 0 || value.IndexOfAny(['{', '}', '[', ']', '$', '|', '>', ',', '"', '\'', '#']) >= 0 || value.Contains(": ", StringComparison.Ordinal)
            || value[0] is '-' or '?' or '!' or '%' or '@' or '`')
        {
            throw new Refused(NoStagesReason.UnknownForm);
        }

        return value;
    }

    private static List<DeclaredStage> Check(List<(string Name, List<string>? DependsOn)> stages)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!stages.All(s => names.Add(s.Name)))
        {
            throw new Refused(NoStagesReason.NameTwice);
        }

        var result = stages.Select((stage, i) => new DeclaredStage(
            stage.Name, stage.DependsOn is { } said ? [.. said.Distinct(StringComparer.OrdinalIgnoreCase)] : i == 0 ? [] : [stages[i - 1].Name])).ToList();
        if (result.Any(s => s.WaitsFor.Any(w => !names.Contains(w))))
        {
            throw new Refused(NoStagesReason.UnknownName);
        }

        // Every stage must be reachable in an order where those it waits for come first.
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (done.Count < result.Count)
        {
            var before = done.Count;
            foreach (var stage in result.Where(s => !done.Contains(s.Name) && s.WaitsFor.All(done.Contains)))
            {
                done.Add(stage.Name);
            }

            if (done.Count == before)
            {
                throw new Refused(NoStagesReason.Cycle);
            }
        }

        return result;
    }

    private static string Clean(string line, int index)
    {
        line = index == 0 ? line.TrimStart('﻿') : line;
        line = line.TrimEnd();
        return line.Length > 0 && line[0] == '\t' ? throw new Refused(NoStagesReason.UnknownForm) : line;
    }

    private static bool IsBlank(string line)
    {
        var text = line.AsSpan().TrimStart();
        return text.IsEmpty || text[0] == '#';
    }

    private static int Indent(string line)
    {
        var indent = 0;
        while (indent < line.Length && line[indent] == ' ')
        {
            indent++;
        }

        return indent;
    }

    // The value without a comment after it, trimmed. A # inside quotes is part of the value.
    private static string WithoutComment(string rest)
    {
        var quote = '\0';
        for (var i = 0; i < rest.Length; i++)
        {
            var c = rest[i];
            if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
            }
            else if (c is '"' or '\'' && rest.AsSpan(0, i).TrimStart() is [] or [.., '[' or ',' or '-'])
            {
                quote = c;
            }
            else if (c == '#' && (i == 0 || rest[i - 1] is ' ' or '\t'))
            {
                return rest[..i].Trim();
            }
        }

        return rest.Trim();
    }
}
