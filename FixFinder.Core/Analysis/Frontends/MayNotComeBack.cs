using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// The calls that may not come back, for all the program says: <c>if (list == NULL) give_up("no readings");</c>, where give_up is
/// written somewhere Axiom does not read, and Flask's <c>if user is None: abort(404)</c>. Such a call can end the program or raise, and
/// written last in what an if guards it most often does.
/// </summary>
/// <remarks>
/// What the test found is then no reason to say anything of the code below: past the call, what was asked about and what the if's ways
/// give a value to is taken as not known, and where the if has a way on without such a call, nothing that goes wrong only on the way
/// through the call is claimed. A call that is known to come back - one of the program's own, one that prints or logs,
/// one that adds to a list - changes nothing: <c>if user is None: print("nobody")</c> does go on with a user that is None.
/// </remarks>
public static class MayNotComeBack
{
    /// <summary>What a call is made on that says something, to a person or a log, and carries on, whatever the method is called.</summary>
    private static readonly HashSet<string> SayThings = new(StringComparer.Ordinal)
    {
        "log", "logger", "logging", "LOG", "LOGGER", "Log", "Logger", "_log", "_logger", "console", "Console", "Debug", "Trace", "messages", "messagebox", "QMessageBox",
        "JOptionPane", "MessageBox", "warnings", "winston", "fmt", "out", "err", "stdout", "stderr", "System", "time", "Thread", "Alert",
    };

    /// <summary>Methods and functions by the names they have in the languages' own libraries, and in those most used, that come back to what calls them.</summary>
    private static readonly HashSet<string> ComeBack = new(StringComparer.Ordinal)
    {
        // what prints, logs or shows
        "print", "println", "printf", "puts", "putchar", "fprintf", "fputs", "fputc", "perror", "fflush", "Print", "Println", "Printf", "Fprint", "Fprintln", "Fprintf", "log", "Log", "Logf",
        "Error", "Errorf", "warn", "warning", "Warn", "Warnf", "info", "Info", "Infof", "debug", "Debug", "Debugf", "trace", "Trace", "WriteLine", "Write", "write", "writelines",
        "writeln", "display", "show", "Show", "showerror", "showinfo", "showwarning", "showMessageDialog", "alert", "setText", "config", "configure", "echo", "printStackTrace",

        // what changes a collection
        "append", "appendleft", "add", "addAll", "addFirst", "addLast", "push", "push_back", "push_front", "emplace_back", "emplace", "insert", "extend", "update", "unshift", "offer",
        "enqueue", "put", "putAll", "set", "remove", "removeAll", "discard", "delete", "del", "erase", "pop", "pop_back", "popleft", "shift", "clear", "sort", "reverse", "fill",
        "Add", "AddRange", "Push", "Enqueue", "Insert", "Remove", "RemoveAt", "Clear", "Pop", "Dequeue", "Sort", "setdefault", "setattr", "delattr",

        // what a file, a connection or a program waiting does
        "close", "Close", "Dispose", "flush", "Flush", "open", "seek", "commit", "rollback", "sleep", "Sleep", "usleep", "input", "start", "Start", "join", "acquire", "release",
        "lock", "unlock", "Lock", "Unlock", "wait", "notify", "notifyAll", "emit", "setTimeout", "setInterval", "clearTimeout", "clearInterval", "srand", "seed", "free",

        // what answers a request without leaving the code that does, and what is handed on to
        "send", "sendStatus", "sendFile", "json", "end", "render", "status", "header", "setHeader", "next", "done", "callback", "cb", "resolve", "reject",
    };

    /// <summary>Methods that answer a request and carry on where they are called on the answer, and that raise where they are called by themselves.</summary>
    private static readonly HashSet<string> ComeBackOnAnObject = new(StringComparer.Ordinal) { "redirect", "sendRedirect", "sendError" };

    /// <param name="heldElsewhere">Whether the file may write the function of a key in a part of it that the program does not hold.</param>
    public static IrProgram Mark(IrProgram program, Func<string, bool>? heldElsewhere = null)
    {
        // A Bash script's own reader says which commands may end the script.
        if (program.Language == SourceLanguage.Bash) return program;

        var marking = new Marking(program, heldElsewhere).EndingSo();
        return program with
        {
            Functions = program.Functions.Select(marking.Of).ToList(),
            Classes = program.Classes.Select(type => type with { Methods = type.Methods.Select(marking.Of).ToList() }).ToList(),
        };
    }

    private sealed class Marking(IrProgram program, Func<string, bool>? heldElsewhere)
    {
        private readonly HashSet<string> _named = program.AllFunctions.Select(function => function.Name).ToHashSet(StringComparer.Ordinal);
        private readonly HashSet<string> _endsSo = new(StringComparer.Ordinal);
        private string _owner = "";

        /// <summary>
        /// Finds the program's own functions that end in such a call: void refuse(char *why) { puts(why); give_up(); }. One that gives a value
        /// back comes back to give it.
        /// </summary>
        public Marking EndingSo()
        {
            var ending = program.AllFunctions.Where(function => function.Name != IrFunction.ModuleBody && function.Body.LastOrDefault() is Evaluate { Value: Call } &&
                                                               !IrWalk.Statements(function.Body).Any(statement => statement is Return)).ToList();
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var function in ending)
                {
                    _owner = function.Owner ?? "";
                    if (MayEnd((Call)((Evaluate)function.Body[^1]).Value)) grew |= _endsSo.Add(function.Name);
                }
            }

            return this;
        }

        public IrFunction Of(IrFunction function)
        {
            _owner = function.Owner ?? "";
            return function with { Body = Block(function.Body, null) };
        }

        /// <param name="around">What the ifs around the block asked about or give a value to; null where the code after the block's end is not after them.</param>
        /// <param name="othersGoOn">Whether one of those ifs has a way on that does not end in a call that may not come back.</param>
        private List<Stmt> Block(IReadOnlyList<Stmt> block, HashSet<string>? around, bool othersGoOn = false)
        {
            var last = LastOf(block);
            return block.Select((statement, at) => Marked(statement, at == last ? around : null, othersGoOn)).ToList();
        }

        private static int LastOf(IReadOnlyList<Stmt> block)
        {
            var last = block.Count - 1;
            while (last > 0 && block[last] is Break) last--;
            return last;
        }

        /// <summary>Whether every way through a block ends in a call that may not come back, or leaves the code after it out.</summary>
        private bool EndsSo(IReadOnlyList<Stmt> block) => block.Count > 0 && block[LastOf(block)] switch
        {
            Evaluate { NeverReturns: true } or Return or Throw or Continue => true,
            Evaluate { Value: Call call } => MayEnd(call),
            If branch => EndsSo(branch.Then) && EndsSo(branch.Else),
            _ => false,
        };

        private Stmt Marked(Stmt statement, HashSet<string>? around, bool othersGoOn)
        {
            switch (statement)
            {
                case Evaluate evaluated:
                    var forgets = ForgottenAfter(evaluated.Value, around);
                    return forgets.Count == 0 && evaluated.ForgetsIfItComesBack.Count == 0 ? evaluated : evaluated with { ForgetsIfItComesBack = forgets, MayGuardWhatFollows = othersGoOn || evaluated.Value is Binary };

                case If branch:
                    var asked = Around(around, [branch], branch.Condition);
                    return branch with { Then = Block(branch.Then, asked, othersGoOn || !EndsSo(branch.Else)), Else = Block(branch.Else, asked, othersGoOn || !EndsSo(branch.Then)) };

                case Switch choice:
                    var chosen = Around(around, [choice], choice.Subject);
                    var someGoOn = othersGoOn || !choice.Cases.All(option => EndsSo(option.Body));
                    return choice with { Cases = choice.Cases.Select(option => option with { Body = Block(option.Body, chosen, someGoOn) }).ToList() };

                case Try attempt:
                    var tried = Around(around, [attempt], null);
                    return attempt with
                    {
                        Body = Block(attempt.Body, null), Else = Block(attempt.Else, null), Finally = Block(attempt.Finally, null),
                        Handlers = attempt.Handlers.Select(handler => handler with { Body = Block(handler.Body, tried, othersGoOn: true) }).ToList(),
                    };

                case While loop:
                    return loop with { Body = Block(loop.Body, null), Else = Block(loop.Else, null) };
                case For loop:
                    return loop with { Setup = Block(loop.Setup, null), Step = Block(loop.Step, null), Body = Block(loop.Body, null) };
                case ForEach loop:
                    return loop with { Body = Block(loop.Body, null), Else = Block(loop.Else, null) };
                case Using used:
                    return used with { Body = Block(used.Body, around, othersGoOn) };
                case Labeled labeled:
                    return labeled with { Body = Block(labeled.Body, around, othersGoOn) };
                default:
                    return statement;
            }
        }

        private IReadOnlyList<string> ForgottenAfter(Expr value, HashSet<string>? around) => value switch
        {
            Call call when around is not null && MayEnd(call) => [.. around.Order(StringComparer.Ordinal)],
            Opaque { What: "await", Parts: [Call awaited] } when around is not null && MayEnd(awaited) => [.. around.Order(StringComparer.Ordinal)],

            // $file = fopen($path) or giveUp("no file"); and ready || fail("not ready");
            Binary { Operator: BinaryOperator.Or or BinaryOperator.And, Left: var tested, Right: Call call } when MayEnd(call) =>
                [.. Around(around, [], tested).Order(StringComparer.Ordinal)],
            _ => [],
        };

        private static HashSet<string> Around(HashSet<string>? outer, IReadOnlyList<Stmt> given, Expr? asked)
        {
            var names = new HashSet<string>(outer ?? [], StringComparer.Ordinal);
            names.UnionWith(IrWalk.Statements(given).SelectMany(IrWalk.GivenBy));
            if (asked is null) return names;

            names.UnionWith(IrWalk.Names(asked));
            foreach (var field in IrWalk.Within(asked).OfType<Member>()) names.Add(field.MemberName);
            return names;
        }

        private bool MayEnd(Call call)
        {
            if (call.IsAMacro || call.CalleeName is not { } name) return false;
            if (_named.Contains(name)) return _endsSo.Contains(name);
            if (ComeBack.Contains(name)) return false;
            if (program.Language is SourceLanguage.C or SourceLanguage.Cpp && CppReferenceArguments.LeavesAlone(name)) return false;
            if (program.Language == SourceLanguage.Php && Abstract.Evaluator.KeepsToItself(call) && name.TrimStart('\\') != "trigger_error") return false;
            if (program.Language == SourceLanguage.PowerShell && name.Contains('-') && !name.StartsWith("Stop-", StringComparison.OrdinalIgnoreCase) && !name.Equals("Write-Error", StringComparison.OrdinalIgnoreCase)) return false;

            switch (call.Callee)
            {
                case Name:
                    return !Held(_owner, name, call) && !Held("", name, call);

                case Member { Target: Name { Identifier: "std" } } when program.Language == SourceLanguage.Cpp:
                    return false;

                case Member { Target: var on }:
                    var last = on switch { Name { Identifier: var whole } => whole, Member { MemberName: var part } => part, Call { CalleeName: { } made } => made, _ => "" };
                    return !ComeBackOnAnObject.Contains(name) && !SayThings.Contains(last) && !Held(last is "this" or "self" or "cls" ? _owner : last, name, call);

                default:
                    return true;
            }
        }

        private bool Held(string owner, string name, Call call) => heldElsewhere is not null && heldElsewhere(Checks.MethodsElsewhere.KeyOf(owner, name, call.Arguments.Count));
    }
}
