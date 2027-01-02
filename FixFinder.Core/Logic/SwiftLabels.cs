using System.Text;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Logic;

/// <summary>
/// Takes the names Swift writes before a call's values out of masked lines, and the ones a function asks its callers to write, with spaces
/// in their place: <c>find(3, in: marks)</c> is then read as <c>find(3,     marks)</c>, as every check reads the calls of other languages.
/// </summary>
internal static partial class SwiftLabels
{
    /// <summary>A name and its colon at the start of an argument, and not the ? and : of a choice, which has a value before it.</summary>
    [GeneratedRegex(@"\G\s*(?<label>[A-Za-z_]\w*\s*:)(?!:)")]
    private static partial Regex InACall();

    /// <summary>The first of two names, which the caller writes: the in of <c>in marks: [Int]</c>, and the _ that stands for none.</summary>
    [GeneratedRegex(@"\G\s*(?<label>[A-Za-z_]\w*)\s+[A-Za-z_]\w*\s*:")]
    private static partial Regex InAHeading();

    [GeneratedRegex(@"(?:\bfunc\s+\w+\s*(?:<[^<>()]*>)?|(?<![\w.])(?:init[?!]?|subscript))\s*$")]
    private static partial Regex BeforeAHeading();

    [GeneratedRegex(@"[\w>\])?!]$")]
    private static partial Regex BeforeACall();

    [GeneratedRegex(@"\b(?:if|while|guard|switch|return|for|in|case|let|var|else|where)\s*$")]
    private static partial Regex BeforeAValue();

    private enum Inside
    {
        Call,
        Heading,
        Other,
    }

    public static IReadOnlyList<string> Blanked(IReadOnlyList<string> masked)
    {
        var lines = new string[masked.Count];
        var open = new Stack<Inside>();

        for (var number = 0; number < masked.Count; number++)
        {
            var line = masked[number];
            StringBuilder? blanked = null;

            // An argument list that goes on from the line above starts its next argument here.
            if (open.TryPeek(out var around) && around != Inside.Other) Blank(0, around);

            for (var at = 0; at < line.Length; at++)
            {
                switch (line[at])
                {
                    case '(':
                        var before = line[..at];
                        open.Push(BeforeAHeading().IsMatch(before) ? Inside.Heading : BeforeACall().IsMatch(before) && !BeforeAValue().IsMatch(before) ? Inside.Call : Inside.Other);
                        Blank(at + 1, open.Peek());
                        break;

                    case '[' or '{':
                        open.Push(Inside.Other);
                        break;

                    case ')' or ']' or '}' when open.Count > 0:
                        open.Pop();
                        break;

                    case ',' when open.TryPeek(out var list):
                        Blank(at + 1, list);
                        break;
                }
            }

            lines[number] = blanked?.ToString() ?? line;

            void Blank(int start, Inside list)
            {
                if (list == Inside.Other || (list == Inside.Call ? InACall() : InAHeading()).Match(line, start) is not { Success: true } argument) return;

                var label = argument.Groups["label"];
                blanked ??= new StringBuilder(line);
                for (var letter = label.Index; letter < label.Index + label.Length; letter++) blanked[letter] = ' ';
            }
        }

        return lines;
    }
}
