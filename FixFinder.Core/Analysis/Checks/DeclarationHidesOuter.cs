using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// A variable declared again inside a block - <c>int total = ...</c> in C or C++, <c>total := ...</c> in Go, <c>let total = ...</c>
/// in JavaScript - while the variable of the same name outside the block is read after it. The new variable is given the
/// value and is gone when the block ends; the outer one, which no line gives another value, is what the later line reads.
/// </summary>
/// <remarks>
/// Said only when nothing else could have changed the outer variable: no line of the function gives it a value after it is
/// declared, its address is never taken, no function written inside this one uses it, no method is called on it, and it is
/// neither a C array, which a call can fill, nor declared constant, which no line was meant to change. In C++ it must not be
/// handed to a call either, unless the call takes it by value, as a reference parameter can change it. The block must be able
/// to carry on to the later read - one that returns or throws after the declaration leaves the outer variable to the other
/// ways - and the new variable must be given a value. Java and C# refuse a local declared again inside its own scope, and
/// Python has no blocks, so it does not arise there; JavaScript's <c>var</c> declared again is the same variable.
/// </remarks>
internal static class DeclarationHidesOuter
{
    public const string CheckId = "analysis-declaration-hides-outer";

    /// <summary>C's printing calls, which are handed their values and cannot change them.</summary>
    private static readonly HashSet<string> TakesValuesOnly = new(StringComparer.Ordinal)
    {
        "printf", "fprintf", "sprintf", "snprintf", "puts", "putchar", "std::printf", "std::to_string", "to_string",
    };

    /// <summary>A declaration that takes the name of a variable declared in a block around it, and where each one stands.</summary>
    private sealed record Hiding(Declare Inner, IReadOnlyList<Stmt> InnerHolder, int InnerIndex, Stmt? InnerOpener, Declare Outer,
        IReadOnlyList<Stmt> OuterHolder, int StatementHoldingInner);

    /// <summary>The variables one block declares, by the name the program writes, and which of its statements the walk is at.</summary>
    private sealed class Scope(IReadOnlyList<Stmt> holder, Stmt? opener)
    {
        public IReadOnlyList<Stmt> Holder { get; } = holder;

        /// <summary>The statement whose block this is - a loop, an if - or none for the function's own body.</summary>
        public Stmt? Opener { get; } = opener;

        public Dictionary<string, Declare> Declared { get; } = new(StringComparer.Ordinal);

        public int At { get; set; }
    }

    public static IEnumerable<AnalysisFinding> Find(IrProgram program, Nesting nesting, SourceText source, string foundBy)
    {
        if (program.Language is not (SourceLanguage.C or SourceLanguage.Cpp or SourceLanguage.Go or SourceLanguage.JavaScript)) yield break;

        foreach (var function in program.AllFunctions)
        {
            var hidings = new List<Hiding>();
            Walk(function.Body, null, [], hidings);
            if (hidings.Count == 0) continue;

            var usedByInnerFunctions = nesting.Volatile(function);
            foreach (var hiding in hidings)
            {
                if (Said(hiding, function, program, usedByInnerFunctions, source) is not { } said) continue;
                yield return new AnalysisFinding(CheckId, hiding.Inner.Span, said.Message, said.Severity, said.Confidence, FindingKind.Logic, foundBy)
                {
                    Function = function.FullName,
                };
            }
        }
    }

    /// <summary>Every declaration in a block, however deep, that takes the name of a variable declared in a block around it.</summary>
    private static void Walk(IReadOnlyList<Stmt> block, Stmt? opener, List<Scope> around, List<Hiding> hidings)
    {
        var scope = new Scope(block, opener);
        around.Add(scope);

        for (var index = 0; index < block.Count; index++)
        {
            scope.At = index;
            var statement = block[index];
            if (statement is Declare declared) Declaring(declared, block, index, around, hidings);

            if (statement is For counted)
            {
                // A counted loop's setup declares its counter in a scope of the loop's own, around the loop's body.
                var loopScope = new Scope(counted.Setup, counted);
                around.Add(loopScope);
                for (var setupIndex = 0; setupIndex < counted.Setup.Count; setupIndex++)
                {
                    loopScope.At = setupIndex;
                    if (counted.Setup[setupIndex] is Declare counter) Declaring(counter, counted.Setup, setupIndex, around, hidings);
                }

                loopScope.At = counted.Setup.Count;
                Walk(counted.Body, counted, around, hidings);
                around.RemoveAt(around.Count - 1);
                continue;
            }

            foreach (var inner in ReplacedEachTimeRound.Blocks(statement)) Walk(inner, statement, around, hidings);
        }

        around.RemoveAt(around.Count - 1);
    }

    /// <summary>
    /// A declaration in the innermost scope: kept as a hiding when a scope around it declares the same name, and kept as that
    /// scope's own. A name declared twice in one scope keeps the first - Go reads <c>if err := f(); ...</c> into the block
    /// around the if, where the outer <c>err</c> is still the one the rest of the block means.
    /// </summary>
    private static void Declaring(Declare declared, IReadOnlyList<Stmt> holder, int index, List<Scope> around, List<Hiding> hidings)
    {
        var written = IrText.AsWritten(declared.Variable);
        if (!declared.WholeFunction)
        {
            for (var outerScope = around.Count - 2; outerScope >= 0; outerScope--)
            {
                if (!around[outerScope].Declared.TryGetValue(written, out var outer)) continue;
                if (outer.Variable != declared.Variable)
                    hidings.Add(new Hiding(declared, holder, index, around[^1].Opener, outer, around[outerScope].Holder, around[outerScope].At));
                break;
            }
        }

        around[^1].Declared.TryAdd(written, declared);
    }

    private static (string Message, Severity Severity, Confidence Confidence)? Said(Hiding hiding, IrFunction function, IrProgram program,
        HashSet<string> usedByInnerFunctions, SourceText source)
    {
        var language = program.Language;
        var (inner, innerHolder, innerIndex, innerOpener, outer, outerHolder, holdingIndex) = hiding;
        var outerName = outer.Variable;

        // A C static keeps what the last call left in it, so what it holds on the way in is not what its line gives it.
        if (outer.Constant || outer.Lifetime == Lifetime.Program || function.AddressTaken.Contains(outerName) || usedByInnerFunctions.Contains(outerName))
            return null;
        if (language is SourceLanguage.C or SourceLanguage.Cpp && outer.Type.Name == "array") return null;
        if (GivenAnotherValue(function.Body, outer) || MethodCalledOn(function.Body, outerName)) return null;
        if (language == SourceLanguage.Cpp && HandedToACallThatMayChangeIt(function.Body, outerName, program)) return null;
        if (!GivenAValue(function.Body, inner) || LeavesAfter(innerHolder, innerIndex)) return null;
        if (FirstReadAfter(outerHolder, holdingIndex, outerName) is not { } laterRead) return null;
        if (IsForItsOwnBlock(inner, innerHolder, innerIndex, outer)) return null;

        var shown = IrText.AsWritten(inner.Variable);
        var inSetup = innerOpener is For setupOf && ReferenceEquals(innerHolder, setupOf.Setup);
        var where = innerOpener switch
        {
            _ when inSetup => $" for the loop on line {innerOpener!.Span.Line}",
            For or ForEach or While => $" inside the loop on line {innerOpener.Span.Line}",
            If => $" inside the if on line {innerOpener.Span.Line}",
            Switch => $" inside the switch on line {innerOpener.Span.Line}",
            Try => $" inside the try on line {innerOpener.Span.Line}",
            _ => " inside a block",
        };
        var stillHolds = outer.Initial switch
        {
            // A value the reader made from the type - Go's var total int is 0 - stands where the name does, and is written as Go writes it.
            Literal { Kind: LiteralKind.Null } made when made.Span == outer.Span => $"it is still {(language == SourceLanguage.Go ? "nil" : IrText.AsWritten(made))}",
            Literal made when made.Span == outer.Span => $"it is still {IrText.AsWritten(made)}",
            Literal starting => $"it is still {Quote(starting, source)}",
            null when language == SourceLanguage.JavaScript => "it is still undefined",
            null => "it has never been given a value",
            CollectionLiteral { Items.Count: 0 } => "it is still empty",
            _ => $"it still holds what line {outer.Span.Line} gave it",
        };
        var readsItself = inner.Initial is { } own && IrWalk.Names(own).Contains(inner.Variable);
        var readsOuter = inner.Initial is { } start && IrWalk.Names(start).Contains(outerName);

        var opening = $"Line {inner.Span.Line} declares a new `{shown}`{where}, so what it is given there is gone when the {(inSetup ? "loop" : "block")} ends, " +
                      $"and line {laterRead} reads the `{shown}` declared on line {outer.Span.Line}, which no line changes - {stillHolds}";

        // JavaScript's let and const cannot be read before their declaration has run, even by the declaration's own value.
        if (language == SourceLanguage.JavaScript && readsItself && inner.Initial is { } read && AlwaysReadsEveryPart(read))
        {
            return ($"{opening}. And `{Quote(read, source)}` on line {inner.Span.Line} reads the new `{shown}` before it has a value, so the " +
                    $"line throws ReferenceError: Cannot access '{shown}' before initialization the first time it runs; {Fix(inner, shown, language, innerHolder, source)}",
                Severity.Error, Confidence.Certain);
        }

        var because = readsItself && language is SourceLanguage.C or SourceLanguage.Cpp
            ? $". `{Quote(inner.Initial!, source)}` there reads the new `{shown}`, which has no value yet, not the one from line {outer.Span.Line}"
            : readsOuter
                ? $". `{Quote(inner.Initial!, source)}` there reads the outer `{shown}`, so each time it starts again from what line {outer.Span.Line} gave it"
                : "";
        return ($"{opening}{because}; {Fix(inner, shown, language, innerHolder, source)}", Severity.Warning, Confidence.Likely);
    }

    /// <summary>
    /// What turns the declaration into giving the outer variable its value, in the program's own words: Go's <c>=</c> in place
    /// of <c>:=</c>, and C, C++ and JavaScript's line without the type or the declaring word, when the line holds it as written.
    /// </summary>
    private static string Fix(Declare inner, string shown, SourceLanguage language, IReadOnlyList<Stmt> holder, SourceText source)
    {
        var meant = $"to give the outer `{shown}` the value";
        if (language == SourceLanguage.Go)
        {
            var declaredWithIt = holder.OfType<Declare>()
                .Where(other => !ReferenceEquals(other, inner) && other.Span.Line == inner.Span.Line)
                .Select(other => $"`{IrText.AsWritten(other.Variable)}`")
                .ToList();
            return declaredWithIt.Count == 0
                ? $"{meant}, use `=` in place of `:=` on line {inner.Span.Line}"
                : $"{meant}, use `=` in place of `:=` on line {inner.Span.Line}, declaring {string.Join(" and ", declaredWithIt)} on a line of its own before it";
        }

        var line = source.Line(inner.Span.File, inner.Span.Line) ?? "";
        var declaringWord = language == SourceLanguage.JavaScript
            ? new[] { "let", "const", "var" }.FirstOrDefault(word => line.Contains($"{word} {shown}", StringComparison.Ordinal))
            : inner.Type.Name is { Length: > 0 } typeName && typeName.All(letter => char.IsLetterOrDigit(letter) || letter is '_' or ' ' or ':') &&
              line.Contains($"{typeName} {shown}", StringComparison.Ordinal)
                ? typeName
                : null;
        return declaringWord is null
            ? $"{meant}, take the declaration off line {inner.Span.Line} and give `{shown}` its value there"
            : $"{meant}, take `{declaringWord}` off line {inner.Span.Line}, so it reads `{shown} = ...`";
    }

    /// <summary>Whether any line other than its declaration gives the variable a value - or any part of it, or through a loop over it.</summary>
    private static bool GivenAnotherValue(IReadOnlyList<Stmt> body, Declare declared) =>
        IrWalk.Statements(body).Any(statement =>
            !ReferenceEquals(statement, declared) &&
            (ReplacedEachTimeRound.GivenNames(statement).Contains(declared.Variable) ||
             statement is ForEach each && IrWalk.Names(each.Target).Contains(declared.Variable) ||
             IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<AssignValue>()
                 .Any(assigned => IrWalk.Names(assigned.Target).Contains(declared.Variable))));

    /// <summary>Whether a method is called on the variable anywhere: one can change what it holds while it keeps its value.</summary>
    private static bool MethodCalledOn(IReadOnlyList<Stmt> body, string name) =>
        IrWalk.Statements(body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within)
            .Any(expression => expression is Call { Callee: Member { Target: Name { Identifier: var receiver } } } && receiver == name);

    /// <summary>
    /// Whether a C++ call is handed the variable where a reference parameter could change it: any call but C's printing ones
    /// and the program's own functions that take it by value.
    /// </summary>
    private static bool HandedToACallThatMayChangeIt(IReadOnlyList<Stmt> body, string name, IrProgram program) =>
        IrWalk.Statements(body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>().Any(call =>
        {
            var positions = call.Arguments.Select((argument, position) => (argument, position))
                .Where(pair => pair.argument.Value is Name { Identifier: var handed } && handed == name)
                .Select(pair => pair.position)
                .ToList();
            if (positions.Count == 0 || call.CalleeName is { } callee && TakesValuesOnly.Contains(callee)) return false;

            var own = call.CalleeName is { } calledName
                ? FunctionIndex.Named(program, calledName).Where(candidate => candidate.Parameters.Count == call.Arguments.Count).ToList()
                : [];
            return own.Count == 0 || own.Any(candidate => positions.Any(position => candidate.Parameters[position].ByReference));
        });

    /// <summary>Whether the variable is given a value - by its declaration, or by a line after it.</summary>
    private static bool GivenAValue(IReadOnlyList<Stmt> body, Declare declared) =>
        declared.Initial is not null || IrWalk.Statements(body).Any(statement => ReplacedEachTimeRound.GivenNames(statement).Contains(declared.Variable) &&
                                                                               !ReferenceEquals(statement, declared));

    /// <summary>
    /// Whether the new variable is plainly meant for its own block alone: the block gives it back itself; the if it is declared in asks after
    /// it, as Go's if err := save(); err != nil does; or the outer one was worked out already, and what the new one is given has nothing to do with it.
    /// </summary>
    private static bool IsForItsOwnBlock(Declare inner, IReadOnlyList<Stmt> holder, int index, Declare outer)
    {
        bool Reads(Expr? value) => value is not null && IrWalk.Names(value).Contains(inner.Variable);

        var after = holder.Skip(index + 1).ToList();
        if (IrWalk.Statements(after).OfType<Return>().Any(leave => Reads(leave.Value))) return true;
        if (after.OfType<If>().FirstOrDefault() is { } asks && asks.Span.Line == inner.Span.Line && Reads(asks.Condition)) return true;

        var outerOnlyStarts = outer.Initial is null or Literal or CollectionLiteral { Items.Count: 0 } or NewObject { Arguments.Count: 0 };
        var worksOnFromTheOuter = Reads(inner.Initial) || inner.Initial is Binary or Call && IrWalk.Names(inner.Initial).Contains(outer.Variable);
        return !outerOnlyStarts && !worksOnFromTheOuter;
    }

    /// <summary>Whether the block returns or throws after the declaration, so the way through it never reaches what follows the block.</summary>
    private static bool LeavesAfter(IReadOnlyList<Stmt> holder, int index) =>
        holder.Skip(index + 1).Any(statement => statement is Return or Throw);

    /// <summary>The line of the first statement after the one holding the declaration - however deep in it - that reads the variable.</summary>
    private static int? FirstReadAfter(IReadOnlyList<Stmt> holder, int holdingIndex, string name)
    {
        foreach (var statement in IrWalk.Statements(holder.Skip(holdingIndex + 1)))
        {
            if (IrWalk.Expressions(statement).SelectMany(IrWalk.Names).Contains(name)) return statement.Span.Line;
        }

        return null;
    }

    /// <summary>A value as the program writes it, or as the IR does when its place in the line is not known.</summary>
    private static string Quote(Expr expression, SourceText source) =>
        source.Of(expression.Span) is { Length: > 0 } written && expression.Span.EndColumn > expression.Span.Column ? written : IrText.AsWritten(expression);

    /// <summary>Whether every part of a value is read whenever it is worked out: no ?:, &amp;&amp; or || that can pass a part by, and no function.</summary>
    private static bool AlwaysReadsEveryPart(Expr value) =>
        !IrWalk.Within(value).Any(part => part is Conditional or Opaque or Binary { Operator: BinaryOperator.And or BinaryOperator.Or });
}
