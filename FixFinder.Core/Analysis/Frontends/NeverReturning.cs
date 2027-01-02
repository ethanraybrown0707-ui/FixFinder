using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// The calls that never come back to the code that makes them because what they run always raises: the program's own
/// <c>def fail(message): raise ValueError(message)</c>, a method that says what is wrong and calls sys.exit, and a test
/// library's own - <c>self.fail(...)</c> in a unittest.TestCase, <c>pytest.skip(...)</c>, NUnit's <c>Assert.Fail</c>.
/// </summary>
/// <remarks>
/// Each stays the statement it was, marked <see cref="Evaluate.NeverReturns"/>, and the control-flow graph ends the way
/// there. Without it, <c>if user is None: self.refuse()</c> was read as carrying on with a user that is None.
///
/// A method that raises only to say it is not written yet - NotImplementedError, UnsupportedOperationException - is one a
/// class made from this one is meant to write, so a call to it is taken to come back. So is a call to a name that several
/// functions have, unless each of them always raises.
/// </remarks>
public static class NeverReturning
{
    /// <summary>How many times functions that call others found to raise are looked at again.</summary>
    private const int Rounds = 4;

    private static readonly IReadOnlySet<string> NotWrittenYet = new HashSet<string>(StringComparer.Ordinal)
    {
        "NotImplementedError", "NotImplementedException", "UnsupportedOperationException", "NotSupportedException", "AbstractMethodError",
    };

    /// <summary>What the test libraries call it, as it is written, where the program has no function of the name.</summary>
    private static readonly IReadOnlyDictionary<SourceLanguage, IReadOnlySet<string>> OfTestLibraries = new Dictionary<SourceLanguage, IReadOnlySet<string>>
    {
        [SourceLanguage.Python] = new HashSet<string>(StringComparer.Ordinal) { "pytest.fail", "pytest.skip", "pytest.exit", "pytest.xfail" },
        [SourceLanguage.Java] = new HashSet<string>(StringComparer.Ordinal) { "Assert.fail", "Assertions.fail" },
        [SourceLanguage.CSharp] = new HashSet<string>(StringComparer.Ordinal) { "Assert.Fail", "Assert.Inconclusive", "Assert.Ignore" },
        [SourceLanguage.JavaScript] = new HashSet<string>(StringComparer.Ordinal) { "assert.fail" },
    };

    /// <summary>What a program calls a log, whose error and fatal say something and carry on, whatever the program's own methods of those names do.</summary>
    private static readonly IReadOnlySet<string> Logs = new HashSet<string>(StringComparer.Ordinal) { "log", "logger", "logging", "LOG", "LOGGER", "_log", "_logger", "console" };

    /// <summary>The methods of what Go hands a test - t *testing.T - that stop the test where they are called.</summary>
    private static readonly IReadOnlySet<string> OfAGoTest = new HashSet<string>(StringComparer.Ordinal) { "Fatal", "Fatalf", "FailNow", "Skip", "Skipf", "SkipNow" };

    /// <summary>The methods a unittest.TestCase has that always raise.</summary>
    private static readonly IReadOnlySet<string> OfATestCase = new HashSet<string>(StringComparer.Ordinal) { "fail", "skipTest" };

    /// <param name="elsewhere">
    /// Whether a function the program calls and does not hold - by its key, see <see cref="Checks.MethodsElsewhere"/> - is known
    /// always to raise: one in another part of a file read in parts.
    /// </param>
    public static IrProgram Mark(IrProgram program, Func<string, bool>? elsewhere = null)
    {
        var calls = new Calls(program, elsewhere);
        if (!calls.Any) return program;

        return program with
        {
            Functions = program.Functions.Select(function => function with { Body = Marked(function.Body, function, calls) }).ToList(),
            Classes = program.Classes.Select(type => type with { Methods = type.Methods.Select(method => method with { Body = Marked(method.Body, method, calls) }).ToList() }).ToList(),
        };
    }

    /// <summary>
    /// Whether a method does nothing but say it is not written yet, so the one that runs is a class made from this one's -
    /// which may take other arguments.
    /// </summary>
    public static bool OnlySaysNotWrittenYet(IrFunction function) =>
        function.Body.Where(statement => statement is not Evaluate { Value: Literal }).ToList() is [Throw only] && SaysNotWrittenYet(only);

    private static bool SaysNotWrittenYet(Throw thrown) => thrown.Exception switch
    {
        Name { Identifier: var type } => NotWrittenYet.Contains(type),
        Call { CalleeName: { } type } => NotWrittenYet.Contains(type),
        NewObject { Type.Name: var type } => NotWrittenYet.Contains(type),
        _ => false,
    };

    /// <summary>
    /// Whether the code after a block can be reached from it: not when it always returns, raises or leaves the loop it is
    /// in, whichever way it goes.
    /// </summary>
    public static bool ComesOutOf(IReadOnlyList<Stmt> block) => ComesOutOf(block, statement => statement.NeverReturns);

    private static bool ComesOutOf(IReadOnlyList<Stmt> block, Func<Evaluate, bool> neverReturns) => block.All(statement => ComesOutOf(statement, neverReturns));

    private static bool ComesOutOf(Stmt statement, Func<Evaluate, bool> neverReturns)
    {
        bool After(IReadOnlyList<Stmt> block) => ComesOutOf(block, neverReturns);

        return statement switch
        {
            Return or Throw or Break or Continue => false,
            Evaluate evaluated => !neverReturns(evaluated),
            If branch => After(branch.Then) || After(branch.Else),
            While { Condition: Literal { Value: true or 1L or 1 } } endless => IrWalk.Statements(endless.Body).Any(inner => inner is Break),
            Try attempt => After(attempt.Finally) && (After(attempt.Body) && After(attempt.Else) || attempt.Handlers.Any(handler => After(handler.Body))),
            Using used => After(used.Body) || Swallows(used),
            _ => true,
        };
    }

    /// <summary>
    /// Whether a with block goes on after an error raised inside it: contextlib.suppress, a test's assertRaises, pytest's
    /// raises - and warnings and logs asserted on the same way are not among them, as they let an error through.
    /// </summary>
    public static bool Swallows(Using used) =>
        used.Resource is Call { CalleeName: "suppress" or "assertRaises" or "assertRaisesRegex" } or
            Call { Callee: Member { Target: Name { Identifier: "pytest" }, MemberName: "raises" } };

    private static IReadOnlyList<Stmt> Marked(IReadOnlyList<Stmt> block, IrFunction function, Calls calls) => block.Select(statement => Marked(statement, function, calls)).ToList();

    private static Stmt Marked(Stmt statement, IrFunction function, Calls calls)
    {
        IReadOnlyList<Stmt> Inside(IReadOnlyList<Stmt> block) => Marked(block, function, calls);

        return statement switch
        {
            Evaluate { Value: Call call } evaluated when calls.NeverComeBack(call, function) => evaluated with { NeverReturns = true },
            If branch => branch with { Then = Inside(branch.Then), Else = Inside(branch.Else) },
            While loop => loop with { Body = Inside(loop.Body), Else = Inside(loop.Else) },
            For loop => loop with { Setup = Inside(loop.Setup), Step = Inside(loop.Step), Body = Inside(loop.Body) },
            ForEach loop => loop with { Body = Inside(loop.Body), Else = Inside(loop.Else) },
            Try attempt => attempt with
            {
                Body = Inside(attempt.Body),
                Handlers = attempt.Handlers.Select(handler => handler with { Body = Inside(handler.Body) }).ToList(),
                Else = Inside(attempt.Else),
                Finally = Inside(attempt.Finally),
            },
            Switch choice => choice with { Cases = choice.Cases.Select(option => option with { Body = Inside(option.Body) }).ToList() },
            Using used => used with { Body = Inside(used.Body) },
            Labeled labeled => labeled with { Body = Inside(labeled.Body) },
            _ => statement,
        };
    }

    /// <summary>Which of a program's calls run code that always raises.</summary>
    private sealed class Calls
    {
        private readonly SourceLanguage _language;
        private readonly IReadOnlySet<string> _ofTestLibraries;
        private readonly ILookup<string, IrClass> _classes;
        private readonly ILookup<string, IrFunction> _named;
        private readonly HashSet<IrFunction> _alwaysRaise = new(ReferenceEqualityComparer.Instance);
        private readonly Func<string, bool>? _elsewhere;

        /// <summary>Whether the program has any such call: a function of its own that always raises, or a test library's.</summary>
        public bool Any { get; }

        public Calls(IrProgram program, Func<string, bool>? elsewhere)
        {
            _elsewhere = elsewhere;
            _language = program.Language;
            _ofTestLibraries = OfTestLibraries.GetValueOrDefault(program.Language) ?? new HashSet<string>();
            _classes = program.Classes.ToLookup(type => type.Name, StringComparer.Ordinal);
            _named = program.AllFunctions.ToLookup(function => function.Name, StringComparer.Ordinal);

            var mayRaise = program.AllFunctions
                .Where(function => function is { IsGenerator: false, IsAsync: false, IsDecorated: false } && function.Name != IrFunction.ModuleBody && MayAlwaysRaise(function))
                .ToList();

            for (var round = 0; round < Rounds; round++)
            {
                var found = mayRaise.Where(function => !_alwaysRaise.Contains(function) &&
                    !ComesOutOf(function.Body, evaluated => evaluated.Value is Call call && NeverComeBack(call, function))).ToList();
                if (found.Count == 0) break;
                _alwaysRaise.UnionWith(found);
            }

            Any = _alwaysRaise.Count > 0 || program.Language is SourceLanguage.Python or SourceLanguage.Go || _ofTestLibraries.Count > 0;
        }

        /// <summary>
        /// Whether a function could be one: it gives nothing back anywhere, ends in a statement that may raise, and does
        /// not raise only to say it is not written yet.
        /// </summary>
        private static bool MayAlwaysRaise(IrFunction function) =>
            function.Body.Count > 0 && function.Body[^1] is Throw or Evaluate or If or Try or Using or While or Switch or Labeled &&
            IrWalk.Statements(function.Body).All(statement => statement is not Return && !(statement is Throw thrown && SaysNotWrittenYet(thrown)));

        public bool NeverComeBack(Call call, IrFunction caller)
        {
            switch (call.Callee)
            {
                case Name { Identifier: var name }:
                    return AllAlwaysRaise(name, call) || RaisesElsewhere(_language == SourceLanguage.Java ? caller.Owner ?? "" : "", name, call) || _language == SourceLanguage.Java && name == "fail" && !_named[name].Any();

                case Member { Target: Name { Identifier: "self" or "cls" or "this" }, MemberName: var method }:
                    return AllAlwaysRaise(method, call) || caller.Owner is { } of && RaisesElsewhere(of, method, call) || OfATestCase.Contains(method) && !_named[method].Any() && caller.Owner is { } owner && IsATestCase(owner);

                case Member { Target: Name { Identifier: var type }, MemberName: var method }:
                    if (_language == SourceLanguage.Go && OfAGoTest.Contains(method) && caller.Parameters.Any(given => given.Name == type && given.Type.Name.Contains("testing.", StringComparison.Ordinal))) return true;
                    if (_ofTestLibraries.Contains($"{type}.{method}") && !_classes[type].Any()) return true;
                    if (_classes[type].ToList() is [var only]) return only.Methods.Where(held => held.Name == method).ToList() is [var called] && _alwaysRaise.Contains(called);

                    // argparse's and optparse's parser.error(...) prints the usage and exits.
                    if (_language == SourceLanguage.Python && method is "error" or "exit" && type.EndsWith("parser", StringComparison.OrdinalIgnoreCase) && !_named[method].Any()) return true;
                    return !_classes[type].Any() && !Logs.Contains(type) && _named[method].Any(held => held.Owner is not null) && AllAlwaysRaise(method, call);

                default:
                    return false;
            }
        }

        private bool RaisesElsewhere(string owner, string name, Call call) =>
            _elsewhere is not null && !_named[name].Any() && _elsewhere(Checks.MethodsElsewhere.KeyOf(owner, name, call.Arguments.Count));

        /// <summary>Whether every function a call may run always raises: of several with one name, those that take as many arguments as it gives, where any does.</summary>
        private bool AllAlwaysRaise(string name, Call call)
        {
            var named = _named[name].ToList();
            var taking = _language is SourceLanguage.Java or SourceLanguage.CSharp or SourceLanguage.Cpp or SourceLanguage.Kotlin or SourceLanguage.Swift
                ? named.Where(function => function.Parameters.Count == call.Arguments.Count).ToList()
                : [];
            return (taking.Count > 0 ? taking : named) is { Count: > 0 } mayRun && mayRun.All(_alwaysRaise.Contains);
        }

        /// <summary>Whether a Python class is made from unittest's TestCase, directly or through the program's own classes.</summary>
        private bool IsATestCase(string name, int depth = 0) =>
            _language == SourceLanguage.Python && depth < Rounds &&
            _classes[name].SelectMany(type => type.Bases).Any(made => made.EndsWith("TestCase", StringComparison.Ordinal) || IsATestCase(made, depth + 1));
    }
}
