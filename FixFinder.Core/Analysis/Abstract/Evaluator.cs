using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>What each expression could be worth, how each step changes the variables, and what a condition tells us.</summary>
public sealed partial class Evaluator(SourceLanguage language)
{
    private static readonly HashSet<string> Builtins = new(StringComparer.Ordinal)
    {
        "len", "print", "range", "int", "float", "str", "bool", "abs", "min", "max", "round", "sum", "input", "list", "tuple",
        "set", "dict", "sorted", "reversed", "enumerate", "zip", "map", "filter", "open", "isinstance", "type", "repr", "ord", "chr",
        "any", "all", "iter", "next", "super", "object", "id", "hash", "format", "divmod", "pow",
    };

    private static readonly HashSet<string> Growing = new(StringComparer.Ordinal)
    {
        "append", "insert", "appendleft", "add", "addFirst", "addLast", "push", "unshift", "offer", "Add", "Insert", "Push", "Enqueue", "AddFirst", "AddLast",
        "push_back", "push_front", "emplace_back", "emplace_front",
    };

    private static readonly HashSet<string> CertainlyShrinking = new(StringComparer.Ordinal)
    {
        "pop", "popleft", "shift", "RemoveAt", "removeFirst", "removeLast", "Pop", "Dequeue", "RemoveFirst", "RemoveLast", "pop_back", "pop_front",
    };

    private static readonly HashSet<string> MaybeShrinking = new(StringComparer.Ordinal) { "remove", "discard", "Remove", "poll", "splice" };


    public SourceLanguage Language => language;

    /// <summary>Whether a name is one of the Python builtins the evaluator knows.</summary>
    public static bool IsBuiltin(string name) => Builtins.Contains(name);

    /// <summary>Variables other code can change at any call; they are never treated as known.</summary>
    public IReadOnlySet<string> Volatile { get; init; } = new HashSet<string>();

    /// <summary>
    /// The variables whose address a C or C++ function hands out - &amp;end to strtoll - and what can change them: what is
    /// known of one holds until a call given its address runs, or something is written through a pointer that holds it.
    /// </summary>
    public HandedAddresses Addresses { get; init; } = HandedAddresses.None;

    /// <summary>Collections that are aliased or handed on, so their length can change out of sight.</summary>
    public IReadOnlySet<string> Escaping { get; init; } = new HashSet<string>();

    /// <summary>The function's own variables; anything else belongs to other code, which any call may change.</summary>
    public IReadOnlySet<string>? Locals { get; init; }

    /// <summary>What a call to one of the program's own functions can return, from that function's summary; null when not known.</summary>
    public Func<Call, AbstractValue?>? CallReturns { get; init; }

    /// <summary>
    /// Whether a call certainly leaves the collection given as its argument at a place as it was - a call to one of the
    /// program's own functions that only looks at it - so what was known of its length and keys still holds after the
    /// call; null when no call is known to.
    /// </summary>
    public Func<Call, int, bool>? LeavesArgumentAlone { get; init; }

    /// <summary>
    /// Whether the program's own code may take something out of the collection given as a call's argument at a place, so that a test
    /// before the call - that it is not empty - says nothing of it after; null when no call is known to.
    /// </summary>
    public Func<Call, int, bool>? MayTakeSomethingFrom { get; init; }

    /// <summary>The function whose code is worked out, where it is one of the program's.</summary>
    public IrFunction? Within { get; init; }

    /// <summary>Types the program declared for its variables; in Java and C# a variable can only ever hold its declared type.</summary>
    public IReadOnlyDictionary<string, IrType> DeclaredTypes { get; init; } = new Dictionary<string, IrType>();

    /// <summary>
    /// The classes and structs the program defines itself. A Stack the program writes is its own object, whatever it
    /// is called: its push and pop do what its code says, not what java.util.Stack's do.
    /// </summary>
    public IReadOnlySet<string> OwnTypes { get; init; } = new HashSet<string>();

    /// <summary>The cases of each of the program's enums whose values are always one of them, by the enum's name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> EnumCases { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>
    /// The C++ references the function declares and takes: what is written to a name is written to every other name of
    /// its variable, and a name that may be another code's variable is forgotten whenever other code runs.
    /// </summary>
    public References References { get; init; } = References.None;

    /// <summary>
    /// In Java and C# a field can be written this.count or just count; both mean the same field unless a local variable
    /// of that name hides it, so both are followed under the one name.
    /// </summary>
    private string? FieldName(Expr expression) =>
        !IsPython && expression is Member { Target: Name { Identifier: "this" }, MemberName: var field } && Locals is not null && !Locals.Contains(field)
            ? field
            : null;

    /// <summary>
    /// What is now known about the object a name holds - after a change to it, or a test of it - which is as true of every
    /// other name holding the same object. Giving a name a new object is <see cref="Rebind"/>.
    /// </summary>
    public AbstractState Store(AbstractState state, string name, AbstractValue value)
    {
        var sharing = state.AliasesOf(name).Concat(References.Same(name)).Distinct(StringComparer.Ordinal).Where(other => other != name).ToList();

        state = StoreOne(state, name, value);
        foreach (var alias in sharing) state = StoreOne(state, alias, value);
        return ForgetOne(state, References.Maybe(name));
    }

    /// <summary>
    /// A name given a new value: whatever object it shared before, it shares no longer - and a key written with it, or a map
    /// reached through it, is no longer known to be anything, nor is how it stands to a bound. So it is for every other
    /// name a C++ reference gives the variable, and one that may be another name for it is no longer known at all.
    /// </summary>
    public AbstractState Rebind(AbstractState state, string name, AbstractValue value) =>
        ForgetOne(References.Same(name).Aggregate(RebindOne(state, name, value), (writing, same) => RebindOne(writing, same, value)), References.Maybe(name));

    private AbstractState RebindOne(AbstractState state, string name, AbstractValue value) =>
        StoreOne(state.Unaliased(name).WithoutKeysNaming(name).WithoutPastNaming(name), name, value);

    private AbstractState StoreOne(AbstractState state, string name, AbstractValue value)
    {
        if (IsVolatile(name)) return state.Without(name);
        if (Escaping.Contains(name) && value.MayBe(Shared) && !KeepsItsSize(name)) value = OfAnySize(value);
        return state.With(name, value);
    }

    /// <summary>Whether a variable holds one of Java's arrays, which have as many places as they were made with whoever is given them.</summary>
    internal bool KeepsItsSize(string name) => language == SourceLanguage.Java && DeclaredTypes.TryGetValue(name, out var type) && type.Name == "array";

    /// <summary>Whether a variable holds its list itself, and no other name or object does: one given another's is given a copy.</summary>
    internal bool HoldsCopies => language is SourceLanguage.Cpp or SourceLanguage.Php or SourceLanguage.Bash or SourceLanguage.Rust or SourceLanguage.Swift;

    /// <summary>Whether other code can change a variable at any call: one a function written inside this one uses, by any of its names.</summary>
    private bool IsVolatile(string name) => Volatile.Contains(name) || Volatile.Count > 0 && References.Sharing(name).Any(Volatile.Contains);

    /// <summary>What was known of these names is lost - only of these, which <see cref="Forget"/> leaves to its caller.</summary>
    private static AbstractState ForgetOne(AbstractState state, IEnumerable<string> names) =>
        names.Aggregate(state, (forgetting, name) => forgetting.Without(name));

    /// <summary>The kinds of collection whose length other code can change once it has been handed one.</summary>
    /// <remarks>
    /// Rust lets nothing be changed through one name while another can read it, Swift hands over a copy, and what a call is lent to change in
    /// either the reader forgets.
    /// </remarks>
    private ValueKind Shared => IsRust || IsSwift ? ValueKind.Nothing : Failures.ListsKeepTheirLength(language)
        ? ValueKind.Set | ValueKind.Dictionary
        : ValueKind.List | ValueKind.Set | ValueKind.Dictionary;

    private bool IsPython => language == SourceLanguage.Python;

    public AbstractValue Evaluate(Expr expression, AbstractState state) =>
        (IsPowerShell ? PowerShellValue(expression, state) : IsRust ? RustValue(expression, state) : IsPhp ? PhpValue(expression, state) : IsBash ? BashValue(expression, state) : IsKotlin ? KotlinValue(expression, state) : IsSwift ? SwiftValue(expression, state) : null) ?? EvaluateAsShared(expression, state);

    private static AbstractValue SizeOf(AbstractValue measured) => AbstractValue.Integer(measured.Length.Meet(Interval.NonNegative)) with { SizeForgotten = measured.SizeForgotten };

    private AbstractValue EvaluateAsShared(Expr expression, AbstractState state) => expression switch
    {
        Literal literal => Constant(literal),
        Cast cast => CastValue(cast, state),
        Member field when FieldName(field) is { } named && state.Knows(named) => state[named],
        Member { MemberName: "length" or "Length" or "Count" } measured when Evaluate(measured.Target, state).IsOnly(ValueKind.Sized) =>
            SizeOf(Evaluate(measured.Target, state)),
        Name { SaidToBeThere: true } there when state[there.Identifier] is { MayBeNull: true, IsNull: false } value => value.WithoutNull() with { NullnessKnown = false },
        Name or Member or Call when IsALimitOfTheLanguage(expression, state) && NamedLimits.ValueOf(expression, language) is { } limit => Constant(limit),
        Name name => state.Knows(name.Identifier) ? state[name.Identifier]
            : IsPython && Builtins.Contains(name.Identifier) ? AbstractValue.Of(ValueKind.Function)
            : AbstractValue.Unknown,
        Unary unary => UnaryValue(unary, state),
        Binary binary => BinaryValue(binary, state),
        Conditional { Test: Binary { Operator: BinaryOperator.NotEqual, Left: var tested, Right: Literal { Kind: LiteralKind.Null } }, WhenTrue: var kept } coalesced
            when ReferenceEquals(tested, kept) =>
            Evaluate(kept, Assume(state, coalesced.Test, true)).WithoutNull().Join(Evaluate(coalesced.WhenFalse, Assume(state, coalesced.Test, false))),
        Conditional choice => Evaluate(choice.WhenTrue, Assume(state, choice.Test, true))
            .Join(Evaluate(choice.WhenFalse, Assume(state, choice.Test, false))),
        Call call => CallValue(call, state),
        ElementAccess element => ElementValue(Evaluate(element.Target, state)),
        Slice slice => Evaluate(slice.Target, state) is var sliced && sliced.IsOnly(ValueKind.Text | ValueKind.List | ValueKind.Tuple)
            ? sliced with { Length = new Interval(0, sliced.Length.High) }
            : AbstractValue.Unknown,
        NewObject created => NewValue(created, state),
        CollectionLiteral collection => AbstractValue.Sized(collection.Kind switch
        {
            CollectionKind.List or CollectionKind.Array => ValueKind.List,
            CollectionKind.Tuple => ValueKind.Tuple,
            CollectionKind.Set => ValueKind.Set,
            _ => ValueKind.Dictionary,
        }, Interval.Exactly(collection.Items.Count)),
        AssignValue { ValueBeforeAssigning: true } assigned => Evaluate(assigned.Target, state).Join(Evaluate(assigned.Value, state)),
        AssignValue assigned => Evaluate(assigned.Value, state),
        MoreItems => AbstractValue.Boolean,
        NextItem next => ItemOf(Evaluate(next.Items, state)),
        Opaque opaque => OpaqueValue(opaque),
        _ => AbstractValue.Unknown,
    };

    /// <summary>Whether a name can only be the language's own: not a variable's, and not of a type the program writes.</summary>
    private bool IsALimitOfTheLanguage(Expr expression, AbstractState state) => expression switch
    {
        Name { Identifier: var name } => IsC && !state.Knows(name) && Locals?.Contains(name) != true,
        Member { Target: Name { Identifier: var type } } => !state.Knows(type) && !OwnTypes.Contains(type),
        Call { Arguments.Count: 0 } => language == SourceLanguage.Cpp,
        _ => false,
    };

    private bool IsC => language is SourceLanguage.C or SourceLanguage.Cpp;

    private AbstractValue Constant(Literal literal) => literal.Kind switch
    {
        LiteralKind.Character when !IsPython && literal.Value is string { Length: 1 } character =>
            AbstractValue.Integer(Interval.Exactly(character[0])),
        LiteralKind.Integer => AbstractValue.Integer(Interval.Exactly(Convert.ToDouble(literal.Value))),
        LiteralKind.Real => AbstractValue.Real(Interval.Exactly(Convert.ToDouble(literal.Value))),
        LiteralKind.Boolean => new AbstractValue(ValueKind.Boolean, Interval.Exactly(literal.Value is true ? 1 : 0), Interval.Empty),
        LiteralKind.Text => AbstractValue.Text(Interval.Exactly(((string?)literal.Value ?? "").Length)),
        LiteralKind.Character => AbstractValue.Text(Interval.Exactly(1)),
        LiteralKind.Null => AbstractValue.NullOf(literal.Nothing),
        _ => AbstractValue.Null,
    };

    private static AbstractValue OpaqueValue(Opaque opaque) => opaque.What switch
    {
        "formatted text" => AbstractValue.Text(Interval.NonNegative),
        "list comprehension" or "a list" => AbstractValue.Of(ValueKind.List),
        "an object" => AbstractValue.Of(ValueKind.Dictionary),
        "set comprehension" => AbstractValue.Of(ValueKind.Set),
        "dictionary comprehension" => AbstractValue.Of(ValueKind.Dictionary),
        "lambda" or "function" => AbstractValue.Of(ValueKind.Function),
        "class" or "generator" or "AssertionError" or "lambda expression" or "anonymous class" or GoForms.InAnInterface or "address of" => AbstractValue.Of(ValueKind.Object),
        "instanceof" or "is pattern" => AbstractValue.Boolean,
        "void" => AbstractValue.NullOf(NothingKind.Undefined),
        "typed whole number" or "position" => AbstractValue.Integer(Interval.Top),
        "typed number" => AbstractValue.Real(Interval.Top),
        "typed text" => AbstractValue.Text(Interval.NonNegative),
        var what when what.StartsWith("module ", StringComparison.Ordinal) => AbstractValue.Of(ValueKind.Module),
        var what when what.StartsWith("caught ", StringComparison.Ordinal) => AbstractValue.Of(ValueKind.Object),
        _ => AbstractValue.Unknown,
    };

    private AbstractValue UnaryValue(Unary unary, AbstractState state)
    {
        var operand = Evaluate(unary.Operand, state);

        return unary.Operator switch
        {
            UnaryOperator.Not => AbstractValue.Boolean,
            UnaryOperator.Negate when operand.IsNumber => Numeric(operand.Kinds, WithoutASign(unary, operand.Kinds, Negated(operand))),
            UnaryOperator.Plus when operand.IsNumber => operand,
            UnaryOperator.BitNot when operand.IsNumber => AbstractValue.Integer(Interval.Top),
            _ => AbstractValue.Unknown,
        };
    }

    /// <summary>
    /// A number with its sign changed. The lowest number a type holds has no opposite in it, so -n is n again there, and below 0 still; and
    /// an unsigned number's opposite in C and Go is above 0.
    /// </summary>
    private Interval Negated(AbstractValue operand)
    {
        var mayWrap = Failures.NumbersWrapRound(language) && operand.MayBe(ValueKind.Integer) && !operand.Number.IsEmpty &&
                      (operand.Number.Low <= int.MinValue || language is SourceLanguage.C or SourceLanguage.Cpp or SourceLanguage.Go && double.IsPositiveInfinity(operand.Number.High));
        return mayWrap ? Interval.Top : operand.Number.Negate();
    }

    /// <summary>
    /// A whole number made one of another type. One the type has no room for comes out as another number of it: int64(u) is below 0 for a uint64 past
    /// half way, (byte) 300 is 44. A number with no limit known fits only where the type is the widest there is and nothing is unsigned: Java's long.
    /// </summary>
    private Interval MadeToFit(Interval number, IrType type, Interval room)
    {
        // Rust's sums stop the program rather than go round, but its as cuts a number to the type it names.
        if (!Failures.NumbersWrapRound(language) && !IsRust || number.IsEmpty) return number;
        if (number.IsExact && !double.IsInfinity(room.Low) && !double.IsInfinity(room.High)) return OneOf(number, room);
        if (!double.IsInfinity(room.Low) && !double.IsInfinity(room.High)) return number.Low >= room.Low && number.High <= room.High ? number : AnyOf(room, number);

        // A long has 64 bits, but for C's and C++'s, which has 32 on Windows. An unsigned one of theirs still holds every uint.
        double most = (type.Name, language) switch
        {
            ("long" or "Int64" or "ulong" or "UInt64", not (SourceLanguage.C or SourceLanguage.Cpp)) => long.MaxValue / 2,
            ("ulong", _) => uint.MaxValue,
            _ => int.MaxValue,
        };
        return number.Low >= Math.Max(-most, room.Low) && number.High <= most ? number : AnyOf(room, number);
    }

    /// <summary>What a type without a sign makes of a sum: one below 0, or past the most it holds, goes round to a number it has room for.</summary>
    private Interval WithoutASign(Expr worked, ValueKind kinds, Interval number) =>
        (kinds & ValueKind.Real) == 0 && Unsigned.BitsOf(worked) is { } bits ? GoneRound(number, bits) : number;

    private static Interval GoneRound(Interval number, int bits)
    {
        // A number of 64 bits is taken to have no limit above, as no counter gets there. C's unsigned long has 32 on Windows,
        // so one that went below 0 is known only to be no less than it is there.
        var past = bits == 64 ? double.PositiveInfinity : (double)UnsignedNumbers.PastTheLargest(bits);
        if (number.IsEmpty || number.Low >= 0 && (number.High < past || double.IsPositiveInfinity(past))) return number;
        if (number.Low >= 0 && double.IsPositiveInfinity(number.High) && bits >= 32) return new Interval(number.Low, past - 1);
        if (number.IsExact) return bits == 64 ? new Interval(Math.Max(0, uint.MaxValue + 1.0 + number.Low), double.PositiveInfinity) : Interval.Exactly(number.Low - Math.Floor(number.Low / past) * past);
        return AnyOf(new Interval(Interval.ZeroOfItsType, past - 1), number);
    }

    /// <summary>
    /// The numbers a type has room for, of which one is made or kept there that may not fit. That 0 may be among them is known when
    /// it was known of the number itself: a length of 0 is 0 in a byte too.
    /// </summary>
    private static Interval AnyOf(Interval room, Interval number) =>
        room.StartsWhereItsTypeDoes && number.Low == 0 && !number.StartsWhereItsTypeDoes ? room with { Low = 0 } : room;

    private UnsignedNumbers? _unsigned;

    /// <summary>The 0 that a type without a sign starts at. Dividing by a usize is asked about in Rust, where 0 stops the program.</summary>
    private double FirstWithoutASign => IsRust || IsPowerShell ? 0 : Interval.ZeroOfItsType;

    private UnsignedNumbers Unsigned => _unsigned ??= new UnsignedNumbers(language, DeclaredTypes);

    private Fractions? _fractional;

    internal WholeNumberAnswers WholeByType => _wholeByType ??= new WholeNumberAnswers(language, DeclaredTypes, Within);

    private WholeNumberAnswers? _wholeByType;

    private Fractions Fractional => _fractional ??= new Fractions(language, DeclaredTypes);

    /// <summary>Two numbers as they are once each is made what the other is, where they are of different types.</summary>
    private (AbstractValue Left, AbstractValue Right) Beside(Binary both, AbstractValue left, AbstractValue right) =>
        (left with { Number = Fractional.Beside(both.Left, both.Right, left.Number) }, right with { Number = Fractional.Beside(both.Right, both.Left, right.Number) });

    /// <summary>
    /// A whole number kept in a variable of a type. One the type has no room for goes round, as it does when it is made one of the type. A number
    /// with no limit above is a counter, which is taken to stop where the type does - but for one of 8 or 16 bits, which a loop
    /// does count past.
    /// </summary>
    private Interval KeptIn(IrType type, Interval number)
    {
        if (!Failures.NumbersWrapRound(language) || number.IsEmpty) return number;
        if (type.Name == "int" && language is SourceLanguage.C or SourceLanguage.Cpp)
            return FitsWhereItEnds(number) ? number : number.IsExact ? Interval.Exactly(RoundTo(number.Low, Ints)) : Interval.Top;

        var room = FromType(type).Number;
        if (room.IsEmpty || double.IsNegativeInfinity(room.Low)) return number;

        var counts = double.IsPositiveInfinity(number.High) && room.High > ushort.MaxValue;
        if (number.Low >= room.Low && (number.High <= room.High || counts)) return number with { High = Math.Min(number.High, room.High) };
        return number.IsExact ? OneOf(number, room) : AnyOf(room, number);
    }

    private static readonly Interval Ints = new(int.MinValue, int.MaxValue);

    /// <summary>Whether an int has room for the ends a number is known to have.</summary>
    private static bool FitsWhereItEnds(Interval number) =>
        (double.IsInfinity(number.Low) || number.Low >= int.MinValue && number.Low <= int.MaxValue) &&
        (double.IsInfinity(number.High) || number.High <= int.MaxValue && number.High >= int.MinValue);

    /// <summary>One known number as a type has it.</summary>
    private static Interval OneOf(Interval number, Interval room) =>
        room.High > uint.MaxValue ? GoneRound(number, 64) : Interval.Exactly(RoundTo(number.Low, room));

    /// <summary>The number of a type that has the same last bits as one past its limits: 44 for 300 in a byte.</summary>
    private static double RoundTo(double number, Interval room)
    {
        var size = room.High - room.Low + 1;
        return number - Math.Floor((number - room.Low) / size) * size;
    }

    /// <summary>Whether an expression asks how many a list, a text or a map holds: names.size(), marks.len(), scores.Count, strlen(word).</summary>
    private bool AsksHowMany(Expr expression) => expression switch
    {
        Call { Callee: Member { MemberName: "size" or "length" or "len" or "count" }, Arguments.Count: 0 } => true,
        Call { Callee: Name { Identifier: "len" } } => true,
        Call call => Unsigned.IsStrlen(call),
        Member { MemberName: "Count" or "Length" or "length" } => true,
        _ => false,
    };

    private AbstractValue CastValue(Cast cast, AbstractState state)
    {
        var value = Evaluate(cast.Value, state);
        var target = FromType(cast.Type);

        if (target.IsOnly(ValueKind.Integer) && value.IsNumber)
        {
            // (int) names.size() is taken to have room for the length, as int count = names.size() is: a length of 0 is still 0.
            if (AsksHowMany(cast.Value) && value.Number.Low >= 0 && double.IsPositiveInfinity(value.Number.High) && target.Number.High > ushort.MaxValue)
                return AbstractValue.Integer(value.Number with { High = target.Number.High });

            // A fraction with no limit known is taken to be one an int or a long has room for, as a counter is.
            var keepsItsValue = value.IsOnly(ValueKind.Real) && double.IsNegativeInfinity(target.Number.Low) && FitsWhereItEnds(value.Number)
                || language == SourceLanguage.Java && cast.Type.Name is "long" or "Long";
            return AbstractValue.Integer(keepsItsValue ? value.Number.Truncate() : MadeToFit(value.Number.Truncate(), cast.Type, target.Number));
        }
        if (target.IsOnly(ValueKind.Real) && value.IsNumber) return AbstractValue.Real(Fractional.KeptIn(cast.Type, value.Number));
        return target.IsUnknown ? value : target with { NullnessKnown = value.NullnessKnown && !value.MayBeNull, Kinds = target.Kinds | (value.Kinds & ValueKind.Null) };
    }

    private AbstractValue NewValue(NewObject created, AbstractState state)
    {
        var name = created.Type.Name;
        var arguments = created.Arguments.Select(a => Evaluate(a.Value, state)).ToList();

        if (name == "array")
            return AbstractValue.Sized(ValueKind.List, arguments is [{ IsNumber: true } size] ? size.Number.Meet(Interval.NonNegative) : Interval.NonNegative);

        var kind = OwnTypes.Contains(name) ? ValueKind.Nothing : name switch
        {
            "ArrayList" or "LinkedList" or "List" or "Vector" or "Stack" or "ArrayDeque" or "Queue" or "LinkedHashSet" => ValueKind.List,
            "HashMap" or "TreeMap" or "LinkedHashMap" or "Dictionary" or "SortedDictionary" or "Hashtable" => ValueKind.Dictionary,
            "HashSet" or "TreeSet" or "SortedSet" => ValueKind.Set,
            "String" or "string" => ValueKind.Text,
            _ => ValueKind.Nothing,
        };

        if (kind == ValueKind.Nothing) return AbstractValue.Of(ValueKind.Object);
        if (kind == ValueKind.Text) return AbstractValue.Text(Interval.NonNegative);

        var copiesAnother = arguments.Any(a => a.MayBe(ValueKind.Sized));
        return AbstractValue.Sized(kind, copiesAnother ? Interval.NonNegative : Interval.Exactly(0));
    }

    /// <summary>
    /// Outside Python a whole number that grows past what an int holds wraps round to a negative one - which is exactly
    /// what overflow checks like (offset + length) &lt; 0 look for. A result could wrap when a finite end passes an int's
    /// limit, or when a value with no limit is added to one that has none or may be large, as digit is to zone * 10; a
    /// counter with no limit going up by one is not evidence.
    /// </summary>
    private Interval Wrapped(ValueKind kinds, Interval left, Interval right, Interval result, bool multiplying = false)
    {
        if (!Failures.NumbersWrapRound(language) || (kinds & ValueKind.Real) != 0 || result.IsEmpty) return result;

        // All of a number known to be past 2,147,483,646 goes round when 1 is added to it.
        var passesALimit = PastAnInt(result.Low) || PastAnInt(result.High);
        var bothUnlimited = multiplying
            ? (Unlimited(left) && Grows(right)) || (Unlimited(right) && Grows(left))
            : GoPast(left.High, right.High) || GoPast(-left.Low, -right.Low);

        return passesALimit || bothUnlimited ? Interval.Top : result;

        static bool PastAnInt(double end) => !double.IsInfinity(end) && end is < int.MinValue or > int.MaxValue;
        static bool GoPast(double one, double other) => double.IsPositiveInfinity(one) && other > MostOfAStep || double.IsPositiveInfinity(other) && one > MostOfAStep;
        static bool Unlimited(Interval range) => double.IsInfinity(range.Low) || double.IsInfinity(range.High);
        static bool Grows(Interval factor) => !(factor.IsExact && Math.Abs(factor.Low) <= 1);
    }

    /// <summary>
    /// A test's value, true or false where the state decides it - n > n is false whatever n is, and n > 0 || n < 10 true -
    /// worked out as a branch on the test would be: assumed to hold, and assumed not to, and either one found impossible.
    /// </summary>
    private AbstractValue Decided(Expr test, AbstractState state)
    {
        var canBeTrue = Assume(state, test, true).IsReachable;
        var canBeFalse = Assume(state, test, false).IsReachable;
        return canBeTrue == canBeFalse ? AbstractValue.Boolean : new AbstractValue(ValueKind.Boolean, Interval.Exactly(canBeTrue ? 1 : 0), Interval.Empty);
    }

    private static AbstractValue Numeric(ValueKind kinds, Interval range) =>
        (kinds & ValueKind.Real) != 0 ? AbstractValue.Real(range) : AbstractValue.Integer(range);

    private AbstractValue BinaryValue(Binary binary, AbstractState state)
    {
        if (binary.Operator is BinaryOperator.And or BinaryOperator.Or)
        {
            // Python's and JavaScript's give back one of their sides, not true or false: user && user.name is user where there is none.
            if (!IsPython && language != SourceLanguage.JavaScript) return Decided(binary, state);
            var kept = TruthOf(Evaluate(binary.Left, state), holds: binary.Operator == BinaryOperator.Or);
            var otherwise = Evaluate(binary.Right, Assume(state, binary.Left, binary.Operator == BinaryOperator.And));
            return kept.IsImpossible ? otherwise : kept.Join(otherwise);
        }

        if (binary.Operator is BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less or BinaryOperator.LessOrEqual
            or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual)
            return Decided(binary, state);

        if (binary.Operator is BinaryOperator.In or BinaryOperator.NotIn or BinaryOperator.Is or BinaryOperator.IsNot)
            return AbstractValue.Boolean;

        var left = Evaluate(binary.Left, state);
        var right = Evaluate(binary.Right, state);

        if (left.IsNumber && right.IsNumber)
        {
            var real = ((left.Kinds | right.Kinds) & ValueKind.Real) != 0;
            var kinds = real ? ValueKind.Real : ValueKind.Integer;

            // Where a sum has no sign both its numbers lose theirs before it is worked out: -1 / 2u is 2,147,483,647 in C.
            if (binary.Operator is BinaryOperator.Divide or BinaryOperator.Modulo && !real && Unsigned.BitsOf(binary) is { } bits)
                (left, right) = (left with { Number = GoneRound(left.Number, bits) }, right with { Number = GoneRound(right.Number, bits) });

            if (real) (left, right) = Beside(binary, left, right);

            // One not known to be a fraction may be a whole number, which wraps round where a fraction does not.
            var asItMayBe = left.MayBe(ValueKind.Integer) && right.MayBe(ValueKind.Integer) ? ValueKind.Integer : kinds;

            var answer = binary.Operator switch
            {
                BinaryOperator.Add => Numeric(kinds, WithoutASign(binary, kinds, Wrapped(asItMayBe, left.Number, right.Number, left.Number.Add(right.Number)))),
                BinaryOperator.Subtract =>
                    Numeric(kinds, WithoutASign(binary, kinds, Wrapped(asItMayBe, left.Number, right.Number.Negate(), left.Number.Subtract(right.Number)))),
                BinaryOperator.Multiply =>
                    Numeric(kinds, WithoutASign(binary, kinds, Wrapped(asItMayBe, left.Number, right.Number, left.Number.Multiply(right.Number), multiplying: true))),
                BinaryOperator.Divide when Failures.DivisionGivesReal(language) || real => AbstractValue.Real(left.Number.Divide(right.Number)),
                BinaryOperator.Divide => AbstractValue.Integer(left.Number.Divide(right.Number).Truncate()),
                BinaryOperator.FloorDivide => Numeric(kinds, left.Number.Divide(right.Number).Floor()),
                BinaryOperator.Modulo => Numeric(kinds, left.Number.Modulo(right.Number, signFollowsDivisor: IsPython)),
                _ => Numeric(kinds, Interval.Top),
            };
            return answer.IsOnly(ValueKind.Real) ? answer with { Number = Fractional.WorkedOut(binary, left.Number, right.Number, answer.Number) } : answer;
        }

        if (binary.Operator == BinaryOperator.Add)
        {
            if (left.IsOnly(ValueKind.Text) && right.IsOnly(ValueKind.Text)) return AbstractValue.Text(left.Length.Add(right.Length));
            if (!IsPython && (left.IsOnly(ValueKind.Text) || right.IsOnly(ValueKind.Text))) return AbstractValue.Text(Interval.NonNegative);
            if (left.IsOnly(ValueKind.List) && right.IsOnly(ValueKind.List)) return AbstractValue.Sized(ValueKind.List, left.Length.Add(right.Length));
            if (left.IsOnly(ValueKind.Tuple) && right.IsOnly(ValueKind.Tuple)) return AbstractValue.Sized(ValueKind.Tuple, left.Length.Add(right.Length));
        }

        if (binary.Operator == BinaryOperator.Multiply && IsPython)
        {
            var (sized, count) = left.IsOnly(ValueKind.Text | ValueKind.List) && right.IsOnly(ValueKind.Integer | ValueKind.Boolean) ? (left, right)
                : right.IsOnly(ValueKind.Text | ValueKind.List) && left.IsOnly(ValueKind.Integer | ValueKind.Boolean) ? (right, left)
                : (null, null);

            if (sized is not null)
                return AbstractValue.Sized(sized.Kinds, sized.Length.Multiply(count!.Number.Meet(Interval.NonNegative)).Meet(Interval.NonNegative));
        }

        return AbstractValue.Unknown;
    }

    /// <summary>Whether it is one of the two calls Go makes an error with, which never give nil: errors.New and fmt.Errorf.</summary>
    internal static bool MakesAGoError(Call call) =>
        call.Callee is Member { Target: Name { Identifier: var package }, MemberName: var maker } && (package, maker) is ("errors", "New") or ("fmt", "Errorf");

    private AbstractValue CallValue(Call call, AbstractState state)
    {
        if (CallReturns?.Invoke(call) is { } summarised) return summarised;

        var arguments = call.Arguments.Where(a => a.Name is null).Select(a => Evaluate(a.Value, state)).ToList();

        if (call.Callee is Name { Identifier: var function } && IsPython && !state.Knows(function))
            return BuiltinCall(function, arguments, call);

        if (language == SourceLanguage.Go && MakesAGoError(call) && !state.Knows(((Name)((Member)call.Callee).Target).Identifier)) return AbstractValue.Of(ValueKind.Object);

        if (call.Chooses is { } which) return BuiltinCall(which, arguments, call);

        // Asking for memory can come back with nothing, which is why C code checks what it was given.
        if (language is SourceLanguage.C or SourceLanguage.Cpp && call.Callee is Name { Identifier: var asked } &&
            asked is "malloc" or "calloc" or "realloc" or "strdup" or "strndup")
            return AbstractValue.Of(ValueKind.Object).Join(AbstractValue.Null);

        // The length of one of the function's own texts may be 0; that of a text written once for the whole file is what it is.
        if (Unsigned.IsStrlen(call))
            return AbstractValue.Integer(call.Arguments is [{ Value: Name { Identifier: var measured } }] && Locals?.Contains(measured) == true
                ? Interval.NonNegative
                : new Interval(Interval.ZeroOfItsType, double.PositiveInfinity));

        if (!IsPython && call.Callee is Member { Target: Name { Identifier: var type }, MemberName: var helper } && !state.Knows(type) &&
            StaticHelper(type, helper, arguments, call) is { } helped)
            return helped;

        if (call.Callee is Member { Target: var receiverExpression, MemberName: var method })
        {
            var receiver = Evaluate(receiverExpression, state);

            // random.nextInt(6) is one of 0 to 5, and random.nextInt(1, 7) one of 1 to 6.
            if (call.ReadsIn == ReadIn.Nothing && method is "nextInt" or "nextLong" && arguments.Count is 1 or 2 && arguments.All(argument => argument.IsOnly(ValueKind.Integer)))
            {
                var picked = new Interval(arguments.Count == 1 ? 0 : arguments[0].Number.Low, arguments[^1].Number.High - 1);
                return AbstractValue.Integer(picked.IsEmpty ? Interval.Top : picked);
            }

            if (receiverExpression is Name { Identifier: "re" } && (receiver.IsOnly(ValueKind.Module) || !state.Knows("re")) &&
                method is "match" or "search" or "fullmatch")
                return PatternTexts.AlwaysFindSomething(call) ? AbstractValue.Of(ValueKind.Object) : AbstractValue.Of(ValueKind.Object).Join(AbstractValue.Null);

            if (receiver.IsOnly(ValueKind.Text))
                return IsPython ? TextMethod(method)
                    : language == SourceLanguage.JavaScript ? JavaScriptTextMethod(method)
                    : language == SourceLanguage.Cpp ? CppTextMethod(method, receiver)
                    : ManagedTextMethod(method, receiver);

            if (!IsPython && receiver.IsOnly(ValueKind.List | ValueKind.Set | ValueKind.Dictionary))
            {
                if (method == "size" || method == "Count" && call.Arguments.Count == 0) return SizeOf(receiver);
                if (method == "Count") return AbstractValue.Integer(new Interval(0, receiver.Length.High));
                if (method is "isEmpty" or "contains" or "containsKey" or "Contains" or "ContainsKey" or "Any") return AbstractValue.Boolean;
                if (method is "indexOf" or "IndexOf") return AbstractValue.Integer(new Interval(-1, double.PositiveInfinity));
            }

            // A key put in the map, or tested for, finds something: dp.get(i - 1) inside if (dp.containsKey(i - 1)). Taking it out
            // gives what it held, and null where the map had no such key.
            if (receiver.IsOnly(ValueKind.Dictionary) && (method == "get" || method == "remove" && !IsPython && call.Arguments.Count == 1))
                return call.Arguments.Count >= 2 ? AbstractValue.Unknown.Join(Evaluate(call.Arguments[1].Value, state))
                    : call.Arguments is [{ Value: var key }] && state.HasKey(IrText.Of(receiverExpression), IrText.Of(key)) ? AbstractValue.Unknown
                    : AbstractValue.Unknown.Join(AbstractValue.Null);

            if (receiver.IsOnly(ValueKind.List | ValueKind.Set | ValueKind.Dictionary))
            {
                if (IsPython && method is "append" or "extend" or "insert" or "remove" or "sort" or "reverse" or "clear" or "add" or "discard" or "update")
                    return AbstractValue.Null;
                if (SaysWhetherItChanged(method, call.Arguments.Count, receiver)) return AbstractValue.Boolean;
                if (method is "index" or "count") return AbstractValue.Integer(Interval.NonNegative);
                if (method == "copy") return receiver;
            }
        }

        return AbstractValue.Unknown;
    }

    /// <summary>
    /// Whether a collection's method gives true or false for whether it changed anything: Java's add and C#'s Remove do. Java's
    /// remove does for a set, while a list's gives the item that stood at that place and a map's what the key held.
    /// </summary>
    private bool SaysWhetherItChanged(string method, int arguments, AbstractValue collection) => language switch
    {
        SourceLanguage.Java => method is "add" or "addAll" or "removeAll" or "retainAll" or "offer" || method == "remove" && (arguments == 2 || collection.IsOnly(ValueKind.Set)),
        SourceLanguage.CSharp => method is "Remove" || method == "Add" && collection.IsOnly(ValueKind.Set),
        _ => false,
    };

    /// <summary>Java and C# library calls on a type rather than a value: Math.max, int.Parse, String.valueOf.</summary>
    private static AbstractValue? StaticHelper(string type, string method, IReadOnlyList<AbstractValue> arguments, Call call) => (type, method) switch
    {
        // Java's Math.abs of the lowest int is that int again, which is below 0; C#'s stops the program instead.
        ("Math", "abs") when arguments is [{ Number.Low: <= int.MinValue } lowest] && lowest.IsOnly(ValueKind.Integer) => AbstractValue.Integer(Interval.Top),
        ("Math", "Abs" or "abs") => BuiltinCall("abs", arguments, call),
        ("Math" or "std", "Max" or "max") => BuiltinCall("max", arguments, call),
        ("Math" or "std", "Min" or "min") => BuiltinCall("min", arguments, call),
        ("int" or "long" or "short" or "Int32" or "Int64" or "Integer" or "Long", "Parse" or "parseInt" or "parseLong" or "valueOf") =>
            AbstractValue.Integer(Interval.Top),
        ("double" or "float" or "decimal" or "Double" or "Float" or "Decimal", "Parse" or "parseDouble" or "parseFloat" or "valueOf") =>
            AbstractValue.Real(Interval.Top),
        (_, "TryParse" or "IsNullOrEmpty" or "IsNullOrWhiteSpace") => AbstractValue.Boolean,
        ("Math", "floor" or "ceil" or "round" or "trunc") => AbstractValue.Integer(Interval.Top),
        ("Math", "random") => AbstractValue.Real(new Interval(0, 1)),
        ("Array", "isArray") => AbstractValue.Boolean,
        ("Object", "keys" or "values" or "entries") => AbstractValue.Sized(ValueKind.List, Interval.NonNegative),
        ("JSON", "stringify") => AbstractValue.Text(Interval.NonNegative),
        ("string" or "String", "Join" or "Format" or "Concat" or "join" or "format" or "valueOf") => AbstractValue.Text(Interval.NonNegative),
        _ => null,
    };

    private static AbstractValue ManagedTextMethod(string method, AbstractValue text) => method switch
    {
        "length" => AbstractValue.Integer(text.Length.Meet(Interval.NonNegative)),
        "charAt" => AbstractValue.Integer(new Interval(0, 65535)),
        "indexOf" or "lastIndexOf" or "IndexOf" or "LastIndexOf" => AbstractValue.Integer(new Interval(-1, double.PositiveInfinity)),
        "compareTo" or "CompareTo" or "compareToIgnoreCase" => AbstractValue.Integer(Interval.Top),
        "equals" or "equalsIgnoreCase" or "Equals" or "isEmpty" or "isBlank" or "contains" or "Contains" or "startsWith" or "StartsWith"
            or "endsWith" or "EndsWith" or "matches" or "includes" => AbstractValue.Boolean,
        "split" or "Split" or "toCharArray" or "ToCharArray" => AbstractValue.Sized(ValueKind.List, Interval.NonNegative),
        _ => AbstractValue.Text(Interval.NonNegative),
    };

    /// <summary>
    /// What a std::string's own methods give. A find that finds nothing gives the largest size there is, which is -1 in an int, so
    /// nothing is said of the number it gives.
    /// </summary>
    private static AbstractValue CppTextMethod(string method, AbstractValue text) => method switch
    {
        "size" or "length" => AbstractValue.Integer(text.Length.Meet(Interval.NonNegative)),
        "find" or "rfind" or "find_first_of" or "find_last_of" or "find_first_not_of" or "find_last_not_of" or "compare" => AbstractValue.Integer(Interval.Top),
        "empty" or "starts_with" or "ends_with" or "contains" => AbstractValue.Boolean,
        "substr" => AbstractValue.Text(Interval.NonNegative),
        _ => AbstractValue.Unknown,
    };

    /// <summary>What a text's own methods give in JavaScript. One that may find nothing - match, at - is left as not known.</summary>
    private static AbstractValue JavaScriptTextMethod(string method) => method switch
    {
        "indexOf" or "lastIndexOf" or "search" => AbstractValue.Integer(new Interval(-1, double.PositiveInfinity)),
        "localeCompare" => AbstractValue.Integer(Interval.Top),
        "startsWith" or "endsWith" or "includes" or "isWellFormed" => AbstractValue.Boolean,
        "split" => AbstractValue.Sized(ValueKind.List, Interval.NonNegative),
        "charAt" or "concat" or "normalize" or "padEnd" or "padStart" or "repeat" or "replace" or "replaceAll" or "slice" or "substr" or "substring"
            or "toLocaleLowerCase" or "toLocaleUpperCase" or "toLowerCase" or "toString" or "toUpperCase" or "toWellFormed" or "trim" or "trimEnd"
            or "trimLeft" or "trimRight" or "trimStart" or "valueOf" => AbstractValue.Text(Interval.NonNegative),
        _ => AbstractValue.Unknown,
    };

    private static AbstractValue TextMethod(string method) => method switch
    {
        "split" or "splitlines" or "rsplit" => AbstractValue.Sized(ValueKind.List, new Interval(0, double.PositiveInfinity)),
        "find" or "rfind" => AbstractValue.Integer(new Interval(-1, double.PositiveInfinity)),
        "index" or "rindex" or "count" => AbstractValue.Integer(Interval.NonNegative),
        "startswith" or "endswith" or "isdigit" or "isalpha" or "isalnum" or "isspace" or "isupper" or "islower" or "isnumeric"
            or "isdecimal" or "istitle" => AbstractValue.Boolean,
        "encode" => AbstractValue.Of(ValueKind.Object),
        _ => AbstractValue.Text(Interval.NonNegative),
    };

    private static AbstractValue BuiltinCall(string function, IReadOnlyList<AbstractValue> arguments, Call call)
    {
        var first = arguments.Count > 0 ? arguments[0] : AbstractValue.Unknown;

        switch (function)
        {
            case "len":
                return first.MayBe(ValueKind.Sized) ? SizeOf(first) : AbstractValue.Integer(Interval.NonNegative);
            case "int":
                return AbstractValue.Integer(first.IsNumber ? first.Number.Truncate() : Interval.Top);
            case "float":
                return AbstractValue.Real(first.IsNumber ? first.Number : Interval.Top);
            case "round":
                return AbstractValue.Integer(first.IsNumber ? first.Number.Floor().Join(first.Number.Floor().Add(Interval.Exactly(1))) : Interval.Top);
            case "abs" when first.IsNumber:
                var magnitude = first.Number.Low >= 0 ? first.Number : first.Number.High <= 0 ? first.Number.Negate()
                    : new Interval(0, Math.Max(-first.Number.Low, first.Number.High));
                return Numeric(first.Kinds, magnitude);
            case "min" or "max" when arguments.Count >= 2 && arguments.All(a => a.IsNumber):
                var low = function == "min" ? arguments.Min(a => a.Number.Low) : arguments.Max(a => a.Number.Low);
                var high = function == "min" ? arguments.Min(a => a.Number.High) : arguments.Max(a => a.Number.High);
                return Numeric(arguments.Aggregate(ValueKind.Nothing, (k, a) => k | a.Kinds), new Interval(low, high));
            case "str" or "repr" or "input" or "chr" or "format":
                return AbstractValue.Text(function == "chr" ? Interval.Exactly(1) : Interval.NonNegative);
            case "bool" or "isinstance" or "any" or "all":
                return AbstractValue.Boolean;
            case "ord" or "hash" or "id":
                return AbstractValue.Integer(Interval.Top);
            case "print":
                return AbstractValue.Null;
            case "range":
                return RangeOf(arguments);
            case "list" or "sorted" or "tuple" or "set":
                var kind = function switch { "tuple" => ValueKind.Tuple, "set" => ValueKind.Set, _ => ValueKind.List };
                return AbstractValue.Sized(kind, first.MayBe(ValueKind.Sized) && call.Arguments.Count > 0 ? first.Length.Meet(Interval.NonNegative) : Interval.NonNegative);
            case "dict":
                return AbstractValue.Of(ValueKind.Dictionary);
            case "open":
                return AbstractValue.Of(ValueKind.File);
            default:
                return AbstractValue.Unknown;
        }
    }

    private static AbstractValue RangeOf(IReadOnlyList<AbstractValue> arguments)
    {
        if (arguments.Count == 0 || arguments.Any(a => !a.IsNumber)) return AbstractValue.Of(ValueKind.Range);

        var (start, stop) = arguments.Count == 1 ? (Interval.Exactly(0), arguments[0].Number) : (arguments[0].Number, arguments[1].Number);
        var stepsUp = arguments.Count < 3 || arguments[2].Number.Low > 0;

        if (!stepsUp) return AbstractValue.Of(ValueKind.Range);

        var items = new Interval(start.Low, stop.High - 1);
        var count = stop.Subtract(start).Meet(Interval.NonNegative);
        if (count.IsEmpty) count = Interval.Exactly(0);

        return new AbstractValue(ValueKind.Range, arguments.Count < 3 ? items : new Interval(start.Low, stop.High - 1), arguments.Count < 3 ? count : Interval.NonNegative);
    }

    /// <remarks>Past the end of a text JavaScript gives undefined, where the other languages fail: ""[0] is undefined.</remarks>
    private AbstractValue ElementValue(AbstractValue target) =>
        target.IsOnly(ValueKind.Text) ? AbstractValue.Text(Interval.Exactly(1)) with { NullnessKnown = language != SourceLanguage.JavaScript }
        : target.IsOnly(ValueKind.Range) ? AbstractValue.Integer(target.Number)
        : AbstractValue.Unknown;

    private static AbstractValue ItemOf(AbstractValue items) =>
        items.IsOnly(ValueKind.Range) ? AbstractValue.Integer(items.Number.IsEmpty ? Interval.Top : items.Number)
        : items.IsOnly(ValueKind.Text) ? AbstractValue.Text(Interval.Exactly(1))
        : items.IsOnly(ValueKind.File) ? AbstractValue.Text(Interval.NonNegative)
        : AbstractValue.Unknown;

    public AbstractValue FromType(IrType type)
    {
        if (IsPhp) return PhpFromType(type);

        var value = OwnTypes.Contains(type.Name) ? AbstractValue.Of(ValueKind.Object) : IsKotlin && KotlinCollection(type.Name) is { } held ? held : IsSwift && SwiftCollection(type.Name) is { } kept ? kept : type.Name switch
        {
            "byte" when language is SourceLanguage.PowerShell or SourceLanguage.Rust => AbstractValue.Integer(new Interval(0, 255)),
            "byte" when language is SourceLanguage.CSharp or SourceLanguage.Go or SourceLanguage.C or SourceLanguage.Cpp => AbstractValue.Integer(new Interval(Interval.ZeroOfItsType, 255)),
            "byte" or "Byte" or "sbyte" => AbstractValue.Integer(new Interval(-128, 127)),
            "short" or "Short" or "Int16" => AbstractValue.Integer(new Interval(short.MinValue, short.MaxValue)),
            "ushort" or "UInt16" => AbstractValue.Integer(new Interval(FirstWithoutASign, ushort.MaxValue)),
            "uint" or "UInt32" => AbstractValue.Integer(new Interval(FirstWithoutASign, uint.MaxValue)),
            "ulong" or "UInt64" => AbstractValue.Integer(new Interval(FirstWithoutASign, double.PositiveInfinity)),
            "int" or "long" or "Integer" or "Long" or "Int32" or "Int64" => AbstractValue.Integer(Interval.Top),
            "char" or "Character" => AbstractValue.Integer(new Interval(0, 65535)),
            "array" => AbstractValue.Of(ValueKind.List),
            "float" or "double" or "Double" or "Float" or "decimal" => AbstractValue.Real(Interval.Top),
            "bool" or "boolean" or "Boolean" => AbstractValue.Boolean,
            "str" or "string" or "String" => AbstractValue.Text(Interval.NonNegative),
            "list" or "List" or "ArrayList" => AbstractValue.Of(ValueKind.List),
            "dict" or "Dictionary" or "Map" or "HashMap" => AbstractValue.Of(ValueKind.Dictionary),
            "set" or "HashSet" or "Set" => AbstractValue.Of(ValueKind.Set),
            "tuple" => AbstractValue.Of(ValueKind.Tuple),
            PowerShellForms.WalkedType when IsPowerShell => AbstractValue.Of(ValueKind.List | ValueKind.Tuple),
            "None" => AbstractValue.Null,
            _ => AbstractValue.Unknown,
        };

        // Kotlin's and Swift's String is never null, as its String? can be, and so with every type but one that is only a name for another.
        if ((IsKotlin || IsSwift) && type.SaidToBeThere) value = value.WithoutNull() with { NullnessKnown = true };
        else if (IsPython || !IsPrimitive(type.Name)) value = value with { NullnessKnown = false };
        return type.Nullable ? value.Join(AbstractValue.NullOf(type.NothingIs)) : value;
    }

    /// <summary>
    /// A number as the variable or function holding it declares it. A whole number kept in a double is a fraction from
    /// then on - 10 / d gives infinity rather than failing when d is 0 - and a fraction kept in a C int loses what is
    /// after the point. Python's hints convert nothing, so there a number stays as it was written.
    /// </summary>
    public AbstractValue AsDeclared(AbstractValue value, IrType declared)
    {
        if (IsPython || !value.IsNumber) return value;

        // C#'s double? and Kotlin's Double? may hold nothing, which a number that may not be there still can be once kept in one.
        var isThere = value.NullnessKnown || IsPrimitive(declared.Name) && !declared.Nullable;
        if (declared.IsFloatingPoint) return AbstractValue.Real(Fractional.KeptIn(declared, value.Number)) with { NullnessKnown = isThere };

        var truncates = language is SourceLanguage.C or SourceLanguage.Cpp && value.IsOnly(ValueKind.Real) && FromType(declared).IsOnly(ValueKind.Integer);
        if (truncates) value = AbstractValue.Integer(value.Number.Truncate());
        return value.IsOnly(ValueKind.Integer) && FromType(declared).IsOnly(ValueKind.Integer)
            ? AbstractValue.Integer(KeptIn(declared, value.Number)) with { NullnessKnown = isThere }
            : value;
    }

    /// <summary>Java and C# value types, which can never hold null.</summary>
    private static bool IsPrimitive(string name) => name is "int" or "long" or "short" or "byte" or "double" or "float" or "boolean" or "bool"
        or "char" or "decimal" or "uint" or "ulong" or "sbyte" or "ushort";

    public AbstractState Apply(AbstractState state, Instruction instruction)
    {
        if (!state.IsReachable) return state;

        switch (instruction)
        {
            case AssignInstruction assign:
                state = Embedded(state, assign.Value);
                if (assign.Target is not Name) state = Embedded(state, assign.Target);
                var assigned = Evaluate(Settled(assign.Value), state);
                state = PastDividing(state, assign.Value);
                var called = ForgetOthersAfterCalls(AfterCalls(state, assign.Value), assign.Value);
                var written = AssignTo(called, assign.Target, assigned, assign.Value);
                if (assign is { Target: Name key, Value: NextItem next } && MapOfTheKeys(next, called) is { } walked) written = written.WithKey(IrText.Of(walked), IrText.Of(key));
                return ChangesOthers(assign.Target) ? Forget(written, Addresses.ChangedByWriteTo(assign.Target)) : written;

            case EvaluateInstruction { Value: Name or Member }:
                return ForgetOthers(state);

            case EvaluateInstruction evaluate:
                state = PastDividing(Embedded(state, evaluate.Value), evaluate.Value);
                return ForgetOthersAfterCalls(AfterCalls(state, evaluate.Value), evaluate.Value);

            case ReleaseInstruction:
                return ForgetOthers(state);

            // A variable made anew is not one a reference was bound to before; a reference is bound by its first value.
            case DeclareInstruction declare:
                return RebindOne(state, declare.Variable, FromType(declare.Type));

            case ForgetInstruction forget:
                return Forget(state, forget.Names);

            default:
                return state;
        }
    }

    /// <summary>
    /// Past total / count, count is not 0, or the line would have failed: what comes after does not fail for it again. C and C++
    /// leave open what dividing by 0 does, and on some computers a program goes on from it.
    /// </summary>
    private AbstractState PastDividing(AbstractState state, Expr worked)
    {
        if (language is SourceLanguage.C or SourceLanguage.Cpp or SourceLanguage.JavaScript || IsBash || IsPowerShell) return state;

        foreach (var division in IrWalk.CertainlyWorkedOut(worked, language).OfType<Binary>())
        {
            if (division is not { Operator: BinaryOperator.Divide or BinaryOperator.FloorDivide or BinaryOperator.Modulo, Right: Name { Identifier: var count } }) continue;

            var (dividend, divisor) = (Evaluate(division.Left, state), Evaluate(division.Right, state));
            if (!dividend.IsNumber || !divisor.IsNumber || !divisor.Number.Contains(0) || divisor.Number.IsExact) continue;

            var whole = divisor.IsOnly(ValueKind.Integer | ValueKind.Boolean);
            if (IsPython || whole && dividend.IsOnly(ValueKind.Integer | ValueKind.Boolean)) state = Store(state, count, divisor with { Number = WithoutZero(divisor.Number, whole) });
        }

        return state;
    }

    /// <summary>
    /// The map whose keys a loop goes through: names, for names.keySet() and names.Keys, and for names itself in Python. Null for a loop over
    /// anything else.
    /// </summary>
    private Expr? MapOfTheKeys(NextItem next, AbstractState state) =>
        next.KeysOf ?? (IsPython && next.Items is Name map && state[map.Identifier].IsOnly(ValueKind.Dictionary) ? map : null);

    /// <summary>The most one number is taken to go up by when it is a step: more than that, added to a number with no limit, may go past what an int holds.</summary>
    private const int MostOfAStep = short.MaxValue;

    /// <summary>Whether giving one variable another's value makes a second one: a C++ string, vector or map is copied, and each changes by itself.</summary>
    private bool IsCopiedByGiving(AbstractValue value) => language == SourceLanguage.Cpp && value.IsOnly(ValueKind.Text | ValueKind.Sized);

    private AbstractState AssignTo(AbstractState state, Expr target, AbstractValue value, Expr? valueExpression)
    {
        switch (target)
        {
            case Name name:
                // PHP holds a parameter to its type as the function is called, and to none after that.
                var given = value;
                if (!IsPython && !IsPhp && !IsBash && DeclaredTypes.TryGetValue(name.Identifier, out var declared))
                    value = value.IsUnknown ? FromType(declared) : AsDeclared(value, declared);

                // int& alias = rows binds alias to rows, whose value it now has; and alias = rows after it changes nothing.
                if (valueExpression is Name { Identifier: var itself } && References.Same(name.Identifier).Contains(itself))
                    return StoreOne(state, name.Identifier, value);

                // b = a: both names now hold the one object, so a change made through either is a change to both. A number the type
                // of b had no room for is another number from then on, and what b turns out to be says nothing of a.
                if (valueExpression is Name { Identifier: var source } && source != name.Identifier && Tracked(source) && Tracked(name.Identifier) &&
                    (!value.IsNumber || value == given) && !IsCopiedByGiving(value))
                    return Rebind(state, name.Identifier, value).Aliasing(name.Identifier, source);

                // items += more extends a Python list in place, where items = items + more makes a new one - and once
                // lowered the two look alike. For a list that other names share, neither is guessed: their lengths are forgotten.
                if (IsPython && valueExpression is Binary { Left: Name { Identifier: var extended } } && extended == name.Identifier &&
                    state.AliasesOf(name.Identifier).Any() && state[name.Identifier].MayBe(ValueKind.List))
                {
                    state = Store(state, name.Identifier, state[name.Identifier] with { Length = Interval.NonNegative });
                }

                return Rebind(state, name.Identifier, value);

            case CollectionLiteral { Kind: CollectionKind.Tuple or CollectionKind.List } unpacked:
                if (valueExpression is CollectionLiteral { Items.Count: var count } packed && count == unpacked.Items.Count &&
                    !unpacked.Items.Concat(packed.Items).Any(item => item is Opaque { What: IrWalk.Unpacked }))
                {
                    var values = packed.Items.Select(item => Evaluate(item, state)).ToList();
                    for (var i = 0; i < count; i++) state = AssignTo(state, unpacked.Items[i], values[i], null);
                    return state;
                }
                return unpacked.Items.Aggregate(state, (s, item) => AssignTo(s, item, AbstractValue.Unknown, null));

            // first, *rest = values: rest is a new list of what the others leave, which can be nothing.
            case Opaque { What: IrWalk.Unpacked, Parts: [var rest] }:
                return AssignTo(state, rest, AbstractValue.Of(ValueKind.List), null);

            case Member field when FieldName(field) is { } named:
                return Rebind(state, named, value);

            // prices[:] = more leaves as many items as more holds; prices[1:] = more leaves those before it too.
            case Slice { Target: Name { Identifier: var cut } } part when IsPython && state[cut].MayBe(ValueKind.Sized):
                return Store(state, cut, part is { Lower: null, Upper: null, Step: null } && value.IsOnly(ValueKind.Sized)
                    ? state[cut] with { Length = value.Length, SizeForgotten = value.SizeForgotten }
                    : OfAnySize(state[cut]));

            // names.length = 1 leaves the first of a JavaScript array, and names.length = 0 none of it.
            case Member { Target: Name { Identifier: var cut }, MemberName: "length" } when language == SourceLanguage.JavaScript && state[cut].MayBe(ValueKind.Sized):
                return Store(state, cut, value.IsOnly(ValueKind.Integer) && value.Number.Meet(Interval.NonNegative) is { IsEmpty: false } left
                    ? state[cut] with { Length = left, SizeForgotten = value.SizeForgotten }
                    : OfAnySize(state[cut]));

            case ElementAccess place when IsPhp:
                return PhpItemGiven(state, place);

            case ElementAccess item when IsBash:
                return BashItemGiven(state, item);

            case ElementAccess { Target: Name owner, Key: var key } when state[owner.Identifier].IsOnly(ValueKind.Dictionary):
                var dictionary = state[owner.Identifier];
                return Store(state, owner.Identifier, dictionary with { Length = new Interval(dictionary.Length.Low, dictionary.Length.High + 1) })
                    .WithKey(IrText.Of(owner), IrText.Of(key));

            // $settings.Name = 'a' puts a key in a hashtable that did not have it, as $settings['Name'] = 'a' does.
            case Member { Target: Name keyed } when IsPowerShell && state[keyed.Identifier].IsOnly(ValueKind.Dictionary):
                var table = state[keyed.Identifier];
                return Store(state, keyed.Identifier, table with { Length = new Interval(table.Length.Low, table.Length.High + 1) });

            default:
                return state;
        }
    }

    /// <summary>Whether a name can be followed as sharing an object: not one that other code can change at any call.</summary>
    private bool Tracked(string name) => !Volatile.Contains(name);

    /// <summary>
    /// What was learned about variables that are not the function's own is lost once other code has run - and so is what
    /// was known of a variable whose address one of the calls was given.
    /// </summary>
    private AbstractState ForgetOthersAfterCalls(AbstractState state, Expr expression) =>
        CallsOtherCode(expression) ? Forget(ForgetOthers(state), Addresses.ChangedByCallsIn(expression)) : state;

    /// <summary>
    /// Entering or leaving a with block runs the resource's own code too - and a lock is where other threads come in. The
    /// hidden copies the code itself makes - the collection a loop walks - are the function's own and no other code can
    /// change them, unless they share their object with something that is forgotten. A C++ reference that may stand for
    /// a variable other code reaches - an int&amp; parameter is the caller's - is not the function's own either.
    /// </summary>
    private AbstractState ForgetOthers(AbstractState state)
    {
        state = Forget(Forget(state, Addresses.Kept), References.Outside);
        if (Locals is null) return state;

        foreach (var name in state.Names.Where(name => !Locals.Contains(name) && !IsHidden(name)).ToList())
        {
            var hiddenCopies = state.AliasesOf(name).Where(IsHidden).ToList();
            state = Forget(hiddenCopies.Aggregate(state.Without(name), (s, copy) => s.Without(copy)), References.Sharing(name));
        }

        return state;
    }

    /// <summary>The same reading of the code, with these variables followed though code written inside the function can change them: only how much they hold is not.</summary>
    public Evaluator FollowingToo(IReadOnlySet<string> changedByOthers) => new(language)
    {
        Volatile = Volatile.Except(changedByOthers).ToHashSet(StringComparer.Ordinal),
        Escaping = Escaping.Concat(changedByOthers).ToHashSet(StringComparer.Ordinal),
        Addresses = Addresses,
        Locals = Locals,
        CallReturns = CallReturns,
        LeavesArgumentAlone = LeavesArgumentAlone,
        MayTakeSomethingFrom = MayTakeSomethingFrom,
        DeclaredTypes = DeclaredTypes,
        Within = Within,
        OwnTypes = OwnTypes,
        EnumCases = EnumCases,
        References = References,
        Constants = Constants,
    };

    /// <summary>The control-flow graph's own temporaries - ~items0, ~result2 - which the program never names.</summary>
    private static bool IsHidden(string name) => MadeNames.IsMade(name);

    /// <summary>
    /// What is known of these variables is lost: code that holds their address may have changed them - and so it is by
    /// every other name a C++ reference gives them.
    /// </summary>
    private AbstractState Forget(AbstractState state, IEnumerable<string> changed) =>
        changed.Aggregate(state, (forgetting, name) => ForgetOne(forgetting.Without(name), References.Sharing(name)));

    /// <summary>
    /// A write that goes through a pointer or into something a name holds - *p = 5, p->next = q, values[i] = v - which
    /// can change a variable whose address was handed out. A field of this object, written by name, is not one.
    /// </summary>
    private bool WritesThroughPointer(Expr target) => target is ElementAccess || target is Member && FieldName(target) is null;

    /// <summary>Whether a write can change more than what it is written to: through a pointer, or where a reference names a part of a variable.</summary>
    private bool ChangesOthers(Expr target) => WritesThroughPointer(target) || References.Places.Count > 0;

    /// <summary>Whether working an expression out runs code of the program's own, or of someone else's, that can change what it likes.</summary>
    internal bool CallsOtherCode(Expr expression) => IsBash ? RunsAnOwnFunction(expression) :
        expression is Call { Callee: var callee } called && !(IsPython && callee is Name { Identifier: var builtin } && Builtins.Contains(builtin)) && !(IsPhp && KeepsToItself(called))
        || expression is Opaque { What: "await" or "yield" }
        || IrWalk.Children(expression).Any(CallsOtherCode);

    /// <summary>
    /// What every call in an expression changes, in the order they run - the pop in <c>last = items.pop()</c> as much as one
    /// written on its own, and the setdefault in <c>groups.setdefault(key, []).append(item)</c>. A call only one way
    /// through a ?: or past an &amp;&amp; makes may not run, so what it changes is joined with what held without it.
    /// </summary>
    internal AbstractState AfterCalls(AbstractState state, Expr expression)
    {
        switch (expression)
        {
            case Conditional choice:
                var tested = AfterCalls(state, choice.Test);
                var afterWhenTrue = AfterCalls(tested, choice.WhenTrue);
                var afterWhenFalse = AfterCalls(tested, choice.WhenFalse);
                return ReferenceEquals(afterWhenTrue, tested) && ReferenceEquals(afterWhenFalse, tested) ? tested : afterWhenTrue.Join(afterWhenFalse);

            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or } shortCircuit:
                var afterLeft = AfterCalls(state, shortCircuit.Left);
                var afterRight = AfterCalls(afterLeft, shortCircuit.Right);
                return ReferenceEquals(afterRight, afterLeft) ? afterLeft : afterLeft.Join(afterRight);

            case Call call:
                foreach (var part in IrWalk.Children(call)) state = AfterCalls(state, part);
                return AfterCall(state, call);

            // A comprehension runs its element's calls once for each item, and a lambda's are run when it is called: how many
            // times is not known, so neither is how many items a collection they change is left with.
            case Opaque { Apart.Count: > 0 } opaque:
                foreach (var part in opaque.Parts) state = AfterCalls(state, part);
                return opaque.Apart.SelectMany(IrWalk.WithinAndApart).Select(apart => apart.Expression).OfType<Call>().Aggregate(state, AnyNumberOfTimes);

            default:
                foreach (var part in IrWalk.Children(expression)) state = AfterCalls(state, part);
                return state;
        }
    }

    private AbstractState AnyNumberOfTimes(AbstractState state, Call call) =>
        call.Callee is Member { Target: Name { Identifier: var owner }, MemberName: var method } && !LeavesTheLength(method) &&
        state[owner] is var collection && collection.IsOnly(ValueKind.List | ValueKind.Set | ValueKind.Dictionary)
            ? Store(state, owner, OfAnySize(collection))
            : state;

    /// <summary>Methods of a collection that leave it with as many items as it had.</summary>
    private static readonly HashSet<string> LeavesLength = new(StringComparer.Ordinal)
    {
        "sort", "reverse", "copy", "index", "count", "get", "keys", "values", "items", "size", "isEmpty", "contains", "containsKey", "indexOf",
        "Contains", "ContainsKey", "IndexOf", "Sort", "Reverse",
    };

    private bool LeavesTheLength(string method) => LeavesLength.Contains(method) || CollectionCalls.OnlyReads(language, method);

    /// <summary>A collection given to code that is not followed, which may have put things in it or taken them out.</summary>
    private static AbstractValue OfAnySize(AbstractValue collection) =>
        collection with { Length = Interval.NonNegative, SizeForgotten = collection.SizeForgotten || collection.Length.Low >= 1 };

    /// <summary>Whether what may be a list is known to have so many items, or fewer, because the code has asked how many.</summary>
    private static bool IsMeasured(AbstractValue value) =>
        value.MayBe(ValueKind.List | ValueKind.Set | ValueKind.Dictionary) && (value.SizeForgotten || value.Length != Interval.NonNegative && !value.Length.IsTop);

    private static bool IsACollection(AbstractState state, Name name) => state[name.Identifier].IsOnly(ValueKind.List | ValueKind.Set | ValueKind.Dictionary);

    private AbstractState WithNothingIn(AbstractState state, Name collection) =>
        state[collection.Identifier].Length.Contains(0) ? Store(state, collection.Identifier, state[collection.Identifier].WithLength(Interval.Exactly(0)) with { SizeForgotten = false }) : AbstractState.Unreachable;

    private AbstractState WithSomethingIn(AbstractState state, Name collection) =>
        state[collection.Identifier] is var held && IsACollection(state, collection) && held.Length.Meet(AtLeastOne) is { IsEmpty: false }
            ? Store(state, collection.Identifier, held.WithLength(AtLeastOne) with { SizeForgotten = false })
            : state;

    /// <summary>A call can change what it is called on, and anything mutable handed to an unknown function.</summary>
    private AbstractState AfterCall(AbstractState state, Call call)
    {
        // map.put(key, value) leaves the key in the map, unless what was put is null; taking anything out leaves no key known.
        if (call.Callee is Member { Target: var map, MemberName: var change })
        {
            if (change is "put" or "putIfAbsent" or "computeIfAbsent" or "Add" or "TryAdd" &&
                call.Arguments is [{ Value: var key }, { Value: var value }] && value is not Literal { Kind: LiteralKind.Null })
                state = state.WithKey(IrText.Of(map), IrText.Of(key));
            else if (change is "remove" or "Remove" or "clear" or "Clear" or "removeIf" or "removeAll" or "retainAll" or "delete" or "pop" or "popitem")
                state = state.WithoutKeysOf(IrText.Of(map));
        }

        // A map handed to other code can have anything taken out of it there - unless that code certainly leaves it alone.
        foreach (var (argument, position) in call.Arguments.Select((argument, position) => (argument, position)))
            if (argument.Value is Name handed && !LeftAlone(call, position)) state = state.WithoutKeysOf(IrText.Of(handed));

        if (call.Callee is Member { Target: Name owner, MemberName: var method } && state[owner.Identifier] is var collection &&
            (collection.IsOnly(ValueKind.List | ValueKind.Set | ValueKind.Dictionary) || IsPython && IsMeasured(collection)))
        {
            var length = collection.Length;
            var changed = method switch
            {
                // Putting something in a queue or a stack always leaves one more; adding to a set may find it there already.
                _ when Growing.Contains(method) => collection.IsOnly(ValueKind.Set) && !(IsPowerShell && method is "Enqueue" or "Push" or "AddFirst" or "AddLast")
                    ? new Interval(length.Low, length.High + 1)
                    : length.Add(Interval.Exactly(1)),
                // A dictionary's pop with something to give back when the key is missing may take nothing out.
                "pop" when IsPython && call.Arguments.Count == 2 => new Interval(Math.Max(0, length.Low - 1), length.High),
                _ when CertainlyShrinking.Contains(method) || IsPython && method == "remove" =>
                    length.Subtract(Interval.Exactly(1)).Meet(Interval.NonNegative) is { IsEmpty: false } fewer ? fewer : Interval.Exactly(0),
                _ when MaybeShrinking.Contains(method) => new Interval(Math.Max(0, length.Low - 1), length.High),
                "clear" => Interval.Exactly(0),
                "Clear" when IsPowerShell => Interval.Exactly(0),
                "extend" or "update" => new Interval(length.Low, double.PositiveInfinity),
                "addAll" when IsSwift => new Interval(length.Low, double.PositiveInfinity),
                _ when LeavesTheLength(method) => length,

                // The key may be there already, and then nothing is put in.
                "setdefault" => new Interval(Math.Max(1, length.Low), length.High + 1),
                "__delitem__" => CollectionCalls.LeftAfterDeletingPart(call, length),
                _ => (Interval?)null,
            };
            state = Store(state, owner.Identifier, changed is { } size ? collection with { Length = size } : OfAnySize(collection));
        }

        // What is only known to have a length may be a list, which its methods change, or a text, which they do not.
        else if (call.Callee is Member { Target: Name { Identifier: var measured }, MemberName: var does } && state[measured] is var sized &&
                 IsMeasured(sized) && !KeepsItsSize(measured) && !LeavesTheLength(does) && !ArgumentsLeftAlone.LookingMethods.Contains(does))
            state = Store(state, measured, OfAnySize(sized));

        // C++ changes a string where it is: after name.push_back(letter) its length is another one.
        if (language == SourceLanguage.Cpp && call.Callee is Member { Target: Name { Identifier: var text }, MemberName: var asked } &&
            state[text] is var held && held.IsOnly(ValueKind.Text) && !CppText.OnlyReads.Contains(asked))
            state = Store(state, text, held with { Length = asked == "clear" ? Interval.Exactly(0) : Interval.NonNegative });

        foreach (var (argument, position) in call.Arguments.Select((argument, position) => (argument, position)))
        {
            if (argument.Value is Name passed && (IsACollection(state, passed) || IsMeasured(state[passed.Identifier])) && state[passed.Identifier].MayBe(Shared) &&
                !(IsPython && call.Callee is Name { Identifier: var builtin } && Builtins.Contains(builtin)) &&
                !LeftAlone(call, position) && !KeepsItsSize(passed.Identifier))
                state = Store(state, passed.Identifier, MayTakeSomethingFrom?.Invoke(call, position) == true
                    ? state[passed.Identifier] with { Length = Interval.NonNegative, SizeForgotten = false }
                    : OfAnySize(state[passed.Identifier]));
        }

        if (CollectionCalls.HasOneOnceBack(language, call) is { } shown) state = WithSomethingIn(state, shown);

        return state;
    }

    private bool LeftAlone(Call call, int position) => LeavesArgumentAlone?.Invoke(call, position) == true;

    /// <summary>
    /// Assignments made inside an expression - Python's :=, C's count++ - happen before the rest of it is used: those in the
    /// value given, and those in the place it is written to, as in lower[lowerCount++] = item, which counts as well as stores.
    /// Only one arm of a ?: runs, and the right of &amp;&amp; or || only when the left does not decide, so what those assign
    /// is joined with what held without it: a variable one arm sets may still hold what it held before.
    /// </summary>
    /// <remarks>
    /// Only a place written through - the array and index of an element, the object or pointer of a member, the call that
    /// gives C++ references to write to, as std::tie(low, high) = range does - is looked into, not a pattern taken apart:
    /// the default in [first = 0] = values is given only when values has no first item. A part that assigns nothing gives
    /// back the very state it was given, so an expression with no assignment in it is joined with nothing.
    /// </remarks>
    private AbstractState Embedded(AbstractState state, Expr expression)
    {
        switch (expression)
        {
            case AssignValue assigned:
                var afterItsParts = Embedded(state, assigned.Value);
                if (assigned.Target is ElementAccess or Member or Call) afterItsParts = Embedded(afterItsParts, assigned.Target);

                var written = AssignTo(afterItsParts, assigned.Target, Evaluate(assigned.Value, state), assigned.Value);
                return ChangesOthers(assigned.Target) ? Forget(written, Addresses.ChangedByWriteTo(assigned.Target)) : written;

            case Conditional choice:
                var tested = Embedded(state, choice.Test);
                var afterWhenTrue = Embedded(tested, choice.WhenTrue);
                var afterWhenFalse = Embedded(tested, choice.WhenFalse);
                return ReferenceEquals(afterWhenTrue, tested) && ReferenceEquals(afterWhenFalse, tested) ? tested : afterWhenTrue.Join(afterWhenFalse);

            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or } shortCircuit:
                var afterLeft = Embedded(state, shortCircuit.Left);
                var afterRight = Embedded(afterLeft, shortCircuit.Right);
                return ReferenceEquals(afterRight, afterLeft) ? afterLeft : afterLeft.Join(afterRight);

            default:
                foreach (var part in IrWalk.Children(expression)) state = Embedded(state, part);
                return state;
        }
    }

    /// <summary>
    /// The state once the assignments made inside an expression have happened, as <see cref="Embedded"/> makes them: for a
    /// check that reads the values after one part of an expression, as a comma list reads its next value.
    /// </summary>
    public AbstractState AfterAssignmentsIn(AbstractState state, Expr expression) => state.IsReachable ? Embedded(state, expression) : state;

    /// <summary>
    /// The expression as it reads once its own assignments have happened: x = y and ++i read as their target, i++ as the
    /// target less the step - so a value is never counted twice.
    /// </summary>
    private static Expr Settled(Expr expression) => expression switch
    {
        AssignValue { ValueBeforeAssigning: false } assigned => assigned.Target,
        AssignValue { Value: Binary { Operator: BinaryOperator.Add or BinaryOperator.Subtract } step } assigned =>
            new Binary(assigned.Span, step.Operator == BinaryOperator.Add ? BinaryOperator.Subtract : BinaryOperator.Add, assigned.Target, step.Right),
        AssignValue assigned => Opaque.Of(assigned.Span, "value before assignment"),
        Binary binary => binary with { Left = Settled(binary.Left), Right = Settled(binary.Right) },
        Unary unary => unary with { Operand = Settled(unary.Operand) },
        _ => expression,
    };

    /// <summary>What must be true of the variables for <paramref name="condition"/> to come out as <paramref name="holds"/>.</summary>
    /// <remarks>
    /// A condition that runs other code - sscanf(line, "%d", &amp;count) == 1 - may change a variable whose address the
    /// call is given, so what was known of it is forgotten before the test is read and again after it.
    /// </remarks>
    public AbstractState Assume(AbstractState state, Expr condition, bool holds)
    {
        if (Addresses.Variables.Count == 0 || !CallsOtherCode(condition)) return Assumed(state, condition, holds);

        var changed = Addresses.ChangedByCallsIn(condition).ToList();
        return Forget(Assumed(Forget(state, changed), condition, holds), changed);
    }

    /// <remarks>
    /// What the condition's own calls change is taken into account once the test has been read: after <c>if stack.pop() == item</c>
    /// the stack has one item fewer, whichever way the test comes out - and so is what the code a call runs may have changed: a
    /// variable that is not the function's own is not known after <c>if (fill())</c>. The parts of &amp;&amp;, || and ! each see to their own.
    /// </remarks>
    private AbstractState Assumed(AbstractState state, Expr condition, bool holds)
    {
        var read = AsRead(state, condition, holds);
        return !read.IsReachable || condition is Binary { Operator: BinaryOperator.And or BinaryOperator.Or } or Unary { Operator: UnaryOperator.Not }
            ? read
            : MayChangeOthers(condition) ? AfterCalls(ForgetOthersAfterCalls(read, condition), condition) : AfterCalls(read, condition);
    }

    /// <summary>Whether a test calls anything but what only asks after a collection: <c>items.size() &gt; 0</c> changes nothing.</summary>
    private bool MayChangeOthers(Expr condition) => condition switch
    {
        Call { Callee: Member { Target: var asked, MemberName: var method } } call when LeavesTheLength(method) =>
            MayChangeOthers(asked) || call.Arguments.Any(argument => MayChangeOthers(argument.Value)),
        Call => CallsOtherCode(condition),
        _ => IrWalk.Children(condition).Any(MayChangeOthers),
    };

    private AbstractState AsRead(AbstractState state, Expr condition, bool holds)
    {
        if (!state.IsReachable) return state;

        // The parts of &&, || and ! make their own assignments as each is assumed below, so a branch knows what the parts
        // that ran assigned: in x && (y = next()), y is next() where the condition holds.
        if (condition is not (Binary { Operator: BinaryOperator.And or BinaryOperator.Or } or Unary { Operator: UnaryOperator.Not }))
        {
            state = Embedded(state, condition);
            condition = Settled(condition);
        }

        switch (condition)
        {
            case Literal literal:
                return Truthy(Constant(literal), language) is { } truth && truth != holds ? AbstractState.Unreachable : state;

            case Unary { Operator: UnaryOperator.Not } negation:
                return Assume(state, negation.Operand, !holds);

            case Binary { Operator: BinaryOperator.And } both when holds:
                return Assume(Assume(state, both.Left, true), both.Right, true);

            case Binary { Operator: BinaryOperator.Or } either when !holds:
                return Assume(Assume(state, either.Left, false), either.Right, false);

            case Binary { Operator: BinaryOperator.And } both:
                return Assume(state, both.Left, false).Join(Assume(Assume(state, both.Left, true), both.Right, false));

            case Binary { Operator: BinaryOperator.Or } either:
                return Assume(state, either.Left, true).Join(Assume(Assume(state, either.Left, false), either.Right, true));

            // typeof x === "number" says what x is, and with it whether x is something.
            case Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual } typed when TypeOfTest(typed) is var (asked, kind):
                return OfKind(state, asked, kind, holds == (typed.Operator == BinaryOperator.Equal));

            // marks?.Any() == true is the test itself. What is not true may be null, and what is false is not: only these say which it was.
            case Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual, Left: Call or Conditional, Right: Literal { Kind: LiteralKind.Boolean, Value: bool wanted } } said
                when language is SourceLanguage.Java or SourceLanguage.CSharp && (wanted || holds == (said.Operator == BinaryOperator.Equal)):
                return Assume(state, said.Left, holds == (said.Operator == BinaryOperator.Equal) == wanted);

            case Binary comparison when Comparison(comparison.Operator):
                return Compare(state, comparison, holds);

            // a?.b holds where a is something and a.b holds; a test that changes a variable as it goes is not gone through twice.
            case Conditional choice when !IrWalk.Within(choice).Any(part => part is AssignValue { ValueBeforeAssigning: true } or AssignValue { Value: Binary }):
                return Assume(Assume(state, choice.Test, true), choice.WhenTrue, holds).Join(Assume(Assume(state, choice.Test, false), choice.WhenFalse, holds));

            // for (const name in object) goes round no names where the object is null or undefined.
            case MoreItems { NamesOf: { } walked } when holds:
                return AssumeSomething(state, walked);

            // Going round for another item, a list nothing in the loop gives another value has one in it.
            case MoreItems { IsKeptAsItWas: true, Items: Name { Identifier: var walkedList } } when holds:
                var stillHolding = state[walkedList].WithoutNull();
                return stillHolding.Length.Meet(AtLeastOne) is { IsEmpty: false } ? Store(state, walkedList, stillHolding.WithLength(AtLeastOne)) : state;

            // is_array($x), is_null($x) and their kin.
            case Opaque { What: PhpForms.IsOfKind, Parts: [var ofKind, Literal { Value: string kindAsked }] }:
                return PhpKindTested(state, ofKind, kindAsked, holds);

            // An instance of anything is not nothing.
            case Opaque { What: "instanceof", Parts: [var instance, ..] } when holds:
                return AssumeSomething(state, instance);

            // A list a program looks a value up in - names.includes(user?.name) - holds values that are there.
            case Call { Callee: Member { MemberName: "includes", Target: var list }, Arguments: [{ Value: var soughtIn }] }
                when holds && language == SourceLanguage.JavaScript && !Failures.HoldsNothing(list):
                return AssumeSomething(state, soughtIn);

            case Call { Callee: Name { Identifier: "isinstance" }, Arguments: [{ Value: Name checkedName }, { Value: var typeExpression }] }
                when IsPython && KindsNamed(typeExpression) is { } kinds:
                var current = state[checkedName.Identifier];
                var remaining = current.Kept(holds ? kinds : ~kinds);

                // Where it is none of the kinds it is seen to be, it is the nothing that was left out only by assumption.
                return Store(state, checkedName.Identifier, !holds && remaining.IsImpossible && !current.NullnessKnown ? AbstractValue.Null : remaining);

            // What an object is an instance of, has a member of its own from, or can be called as, is not None.
            case Call { Callee: Name { Identifier: var asked }, Arguments: [{ Value: var shown }, ..] arguments }
                when holds && IsPython && !state.Knows(asked) && Followed(shown) is { } shownName && Failures.RulesOutNothing(asked, arguments):
                return Store(state, shownName, state[shownName].WithoutNull());

            // if ($marks.Count), and PHP's if (count($marks)), is whether there are any.
            case Member { MemberName: "Count" or "Length" } size when (IsPowerShell || IsPhp) && LengthOf(size, state) is not null:
                return Compare(state, new Binary(size.Span, BinaryOperator.NotEqual, size, new Literal(size.Span, LiteralKind.Integer, 0L)), holds);

            case Name truthName:
                return Store(state, truthName.Identifier, TruthOf(state[truthName.Identifier], holds));

            case Opaque { What: "is pattern", Parts: [var matched, ..] } when holds && Followed(matched) is { } matchedName:
                return Store(state, matchedName, state[matchedName].WithoutNull());

            case Call { Callee: Member { Target: Name { Identifier: "string" or "String" }, MemberName: var test },
                    Arguments: [{ Value: var tested }] } when !holds && test is "IsNullOrEmpty" or "IsNullOrWhiteSpace" && Followed(tested) is { } testedName:
                var present = state[testedName].WithoutNull();
                return Store(state, testedName, test == "IsNullOrEmpty" && present.IsOnly(ValueKind.Text) ? present.WithLength(new Interval(1, double.PositiveInfinity)) : present);

            // A key tested for is in the map, so looking it up finds something: map.containsKey(key), map.has(key), key in map.
            case Call { Callee: Member { Target: var map, MemberName: "containsKey" or "ContainsKey" or "has" }, Arguments: [{ Value: var key }] } when holds:
                return state.WithKey(IrText.Of(map), IrText.Of(key));

            case Binary { Operator: BinaryOperator.In, Left: var key, Right: var map } when holds && IsPython:
                state = state.WithKey(IrText.Of(map), IrText.Of(key));

                // None can be kept in a collection, but a program that looks a value up in one means a value that is there.
                return Followed(key) is { } found && state[found] is { MayBeNull: true, IsNull: false } sought && !Failures.HoldsNothing(map)
                    ? Store(state, found, sought.WithoutNull() with { NullnessKnown = false })
                    : state;

            case Call { Callee: Name { Identifier: "len" }, Arguments: [{ Value: Name sized }] }:
                var measured = state[sized.Identifier];
                return Store(state, sized.Identifier, measured.WithLength(holds ? new Interval(1, double.PositiveInfinity) : Interval.Exactly(0)));

            case Call { Callee: Member { Target: Name anyOf, MemberName: "Any" }, Arguments.Count: 0 } when !holds && language == SourceLanguage.CSharp && IsACollection(state, anyOf):
                return WithNothingIn(state, anyOf);

            case Call asksIfEmpty when CollectionCalls.AskedIfEmpty(language, asksIfEmpty) is { } emptied && IsACollection(state, emptied):
                return holds ? WithNothingIn(state, emptied)
                    : state[emptied.Identifier].Length.Meet(AtLeastOne).IsEmpty ? AbstractState.Unreachable
                    : WithSomethingIn(state, emptied);

            case Call asksForOne when holds && CollectionCalls.HasOneWhere(language, asksForOne) is { } holding:
                return WithSomethingIn(AfterBeingAsked(state, asksForOne.Arguments), holding);

            default:
                if (Truthy(Evaluate(condition, state), language) is { } known) return known == holds ? state : AbstractState.Unreachable;
                return condition is Call { Arguments: var askedAbout } ? AfterBeingAsked(state, askedAbout) : state;
        }
    }

    /// <summary>
    /// What is known once a function whose answer is not known was asked about a value that may be nothing - isReady(user),
    /// !isMissing(user): it may have answered for just that, so on neither way is the value still said to be nothing.
    /// </summary>
    private AbstractState AfterBeingAsked(AbstractState state, IReadOnlyList<Argument> arguments)
    {
        foreach (var argument in arguments)
        {
            if (Followed(argument.Value) is { } name && state[name] is { MayBeNull: true, IsNull: false } value)
                state = Store(state, name, value.WithoutNull() with { NullnessKnown = false });
        }

        return state;
    }

    /// <summary>What a typeof test asks about, and the kind it asks for.</summary>
    internal static (Expr Asked, string Kind)? TypeOfTest(Binary comparison) => (comparison.Left, comparison.Right) switch
    {
        (Opaque { What: "typeof", Parts: [var left] }, Literal { Kind: LiteralKind.Text, Value: string kind }) => (left, kind),
        (Literal { Kind: LiteralKind.Text, Value: string kind }, Opaque { What: "typeof", Parts: [var right] }) => (right, kind),
        _ => null,
    };

    /// <summary>What a typeof test says of whether a value is nothing: typeof null is "object" and typeof undefined "undefined", and no other kind is either's.</summary>
    private AbstractState OfKind(AbstractState state, Expr asked, string kind, bool isOfIt)
    {
        if (isOfIt && kind is not ("undefined" or "object")) return AssumeSomething(state, asked);
        if (Followed(asked) is not { } name) return state;

        return (kind, isOfIt) switch
        {
            ("undefined", true) => Store(state, name, StrictlyEqual(state[name], NothingKind.Undefined)),
            ("undefined", false) or ("object", true) => Store(state, name, StrictlyDifferent(state[name], NothingKind.Undefined)),
            _ => state,
        };
    }

    private static readonly Interval AtLeastOne = new(1, double.PositiveInfinity);

    /// <summary>
    /// The parts of a whole that is not 0: neither side of a &amp; b, or of a * b, is 0 then - so past if (n &amp; (n - 1)) == 0 { return }, n is not.
    /// </summary>
    private AbstractState PartsNotZero(AbstractState state, Expr whole)
    {
        if (whole is not Binary { Operator: BinaryOperator.BitAnd or BinaryOperator.Multiply } joined) return state;
        foreach (var part in new[] { joined.Left, joined.Right })
        {
            var isWhole = Evaluate(part, state).IsOnly(ValueKind.Integer | ValueKind.Boolean);
            state = Refine(PartsNotZero(state, part), part, Interval.Top, Interval.Exactly(0), isWhole);
        }

        return state;
    }

    /// <summary>What must hold for a value to be something: a chain that gives nothing when its start is nothing must have got past it.</summary>
    private AbstractState AssumeSomething(AbstractState state, Expr expression)
    {
        switch (expression)
        {
            case Conditional { WhenFalse: Literal { Kind: LiteralKind.Null } } choice:
                return AssumeSomething(Assume(state, choice.Test, true), choice.WhenTrue);

            case Member member when Followed(expression) is null:
                return AssumeSomething(state, member.Target);

            default:
                return Followed(expression) is { } name ? Store(state, name, state[name].WithoutNull()) : state;
        }
    }

    private static bool Comparison(BinaryOperator op) =>
        op is BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less or BinaryOperator.LessOrEqual
            or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual or BinaryOperator.Is or BinaryOperator.IsNot;

    private static ValueKind? KindsNamed(Expr typeExpression) => typeExpression switch
    {
        Name { Identifier: "int" } => ValueKind.Integer | ValueKind.Boolean,
        Name { Identifier: "float" } => ValueKind.Real,
        Name { Identifier: "str" } => ValueKind.Text,
        Name { Identifier: "bool" } => ValueKind.Boolean,
        Name { Identifier: "list" } => ValueKind.List,
        Name { Identifier: "dict" } => ValueKind.Dictionary,
        Name { Identifier: "tuple" } => ValueKind.Tuple,
        Name { Identifier: "set" } => ValueKind.Set,
        CollectionLiteral { Kind: CollectionKind.Tuple } several => several.Items.Select(KindsNamed).Aggregate(
            (ValueKind?)ValueKind.Nothing, (all, one) => all is null || one is null ? null : all | one),
        _ => null,
    };

    /// <summary>Whether the value is certainly truthy (true), certainly falsy (false), or could be either (null).</summary>
    public static bool? Truthy(AbstractValue value, SourceLanguage language = SourceLanguage.Python)
    {
        var emptyIsFalse = Failures.EmptyIsFalse(language);

        if (value.IsImpossible) return null;
        if (value.IsNull) return false;

        // Nothing that was left out only by assumption is false, so a value whose every kind seen is true may still be false.
        var seen = language switch
        {
            SourceLanguage.PowerShell => PowerShellTruthOfWhatIsSeen(value),
            SourceLanguage.Php => PhpTruthOfWhatIsSeen(value),
            _ => TruthOfWhatIsSeen(value, emptyIsFalse),
        };
        if (!value.NullnessKnown) return seen == false ? false : null;
        return seen;
    }

    private static bool? TruthOfWhatIsSeen(AbstractValue value, bool emptyIsFalse)
    {
        if (value.IsOnly(ValueKind.Numeric) && value.Number.IsExact) return value.Number.Low != 0;
        if (value.IsOnly(ValueKind.Numeric) && !value.Number.Contains(0)) return true;
        if (!emptyIsFalse && value.IsOnly(ValueKind.List | ValueKind.Tuple | ValueKind.Set | ValueKind.Dictionary | ValueKind.Object)) return true;
        if (value.IsOnly(ValueKind.Sized) && value.Length.IsExact && value.Length.Low == 0) return emptyIsFalse ? false : null;
        if (value.IsOnly(ValueKind.Sized) && value.Length.Low > 0) return true;
        if (value.IsOnly(ValueKind.Function | ValueKind.Module | ValueKind.File)) return true;
        return null;
    }

    /// <summary>
    /// Narrows each kind separately: a truthy number is not 0 and a truthy collection is not empty, while a falsy value
    /// can only be 0, empty or null.
    /// </summary>
    private AbstractValue TruthOf(AbstractValue value, bool holds)
    {
        if (IsPowerShell) return PowerShellTruthOf(value, holds);
        if (IsPhp) return PhpTruthOf(value, holds);

        if (!Failures.EmptyIsFalse(language))
        {
            if (!holds)
            {
                var kept = value.Kept(ValueKind.Numeric | ValueKind.Text | ValueKind.Null);
                if (kept.IsImpossible) return value;

                // A 1 or an undefined that was left out only by assumption is the undefined, where it is false.
                var falsy = TruthOfFalsy(kept);
                return falsy.IsImpossible && !value.NullnessKnown ? AbstractValue.Null : falsy;
            }

            // Anything that is not a number, a text or nothing is true in JavaScript, however empty it is.
            var certain = value.Kept(~(ValueKind.Numeric | ValueKind.Text | ValueKind.Null));
            var narrowed = value.Kept(ValueKind.Numeric | ValueKind.Text);
            if (!narrowed.IsImpossible) narrowed = TruthOfTruthy(narrowed);
            return certain.IsImpossible ? narrowed : narrowed.IsImpossible ? certain : certain.Join(narrowed);
        }

        var kinds = holds ? value.Kinds & ~ValueKind.Null : value.Kinds & (ValueKind.Numeric | ValueKind.Sized | ValueKind.Null | ValueKind.Object);
        var number = value.Number;
        var length = value.Length;

        if ((kinds & ValueKind.Numeric) != 0)
        {
            number = holds ? WithoutZero(number, (kinds & ValueKind.Real) == 0) : number.Meet(Interval.Exactly(0));
            if (number.IsEmpty) kinds &= ~ValueKind.Numeric;
        }

        if ((kinds & ValueKind.Sized) != 0)
        {
            length = length.Meet(holds ? new Interval(1, double.PositiveInfinity) : Interval.Exactly(0));
            if (length.IsEmpty) kinds &= ~ValueKind.Sized;
        }

        // Nothing it is seen to be is false, so where it is false it is the nothing that was left out only by assumption.
        if (!holds && kinds == ValueKind.Nothing && !value.NullnessKnown) return AbstractValue.Null;

        return new AbstractValue(kinds, number, length) { NullnessKnown = value.NullnessKnown };
    }

    /// <summary>A number that is not 0, or a text that is not empty.</summary>
    private static AbstractValue TruthOfTruthy(AbstractValue value)
    {
        var kinds = value.Kinds;
        var number = (kinds & ValueKind.Numeric) != 0 ? WithoutZero(value.Number, (kinds & ValueKind.Real) == 0) : value.Number;
        var length = (kinds & ValueKind.Text) != 0 ? value.Length.Meet(new Interval(1, double.PositiveInfinity)) : value.Length;
        if ((kinds & ValueKind.Numeric) != 0 && number.IsEmpty) kinds &= ~ValueKind.Numeric;
        if ((kinds & ValueKind.Text) != 0 && length.IsEmpty) kinds &= ~ValueKind.Text;
        return new AbstractValue(kinds, number, length) { NullnessKnown = value.NullnessKnown };
    }

    /// <summary>In JavaScript only a number, a text or nothing can be false, so a falsy value is one of those.</summary>
    private static AbstractValue TruthOfFalsy(AbstractValue value)
    {
        var number = value.Number.Meet(Interval.Exactly(0));
        var length = value.Length.Meet(Interval.Exactly(0));
        var kinds = value.Kinds;
        if ((kinds & ValueKind.Numeric) != 0 && number.IsEmpty) kinds &= ~ValueKind.Numeric;
        if ((kinds & ValueKind.Text) != 0 && length.IsEmpty) kinds &= ~ValueKind.Text;
        return new AbstractValue(kinds, number, length) { NullnessKnown = value.NullnessKnown };
    }

    private static Interval WithoutZero(Interval range, bool integers)
    {
        if (range.IsExact && range.Low == 0) return Interval.Empty;
        if (range.Low == 0) return new Interval(integers ? 1 : double.Epsilon, range.High);
        if (range.High == 0) return new Interval(range.Low, integers ? -1 : -double.Epsilon);
        return range;
    }

    /// <summary>
    /// The numbers the program's own constants hold - MINIMUM = 100, written once at the top of the file - by name. What a
    /// variable compared with one can be is narrowed by it; the constant itself is not taken as known elsewhere, as a test
    /// of it is there for the day someone changes it.
    /// </summary>
    public IReadOnlyDictionary<string, double> Constants { get; init; } = new Dictionary<string, double>();

    private AbstractValue OrConstant(Expr side, AbstractValue value, Expr comparedWith) =>
        value.IsUnknown && side is Name { Identifier: var name } && Locals?.Contains(name) != true && Constants.TryGetValue(name, out var held) &&
        comparedWith is not Literal && !(comparedWith is Name { Identifier: var other } && Constants.ContainsKey(other))
            ? held == Math.Floor(held) ? AbstractValue.Integer(Interval.Exactly(held)) : AbstractValue.Real(Interval.Exactly(held))
            : value;

    private AbstractState Compare(AbstractState state, Binary comparison, bool holds)
    {
        if ((IsPowerShell ? PowerShellComparison(state, comparison, holds) : IsPhp ? PhpComparison(state, comparison, holds) : IsBash ? BashComparison(state, comparison, holds) : null) is { } compared) return compared;

        var op = holds ? comparison.Operator : Opposite(comparison.Operator);

        if (IsNullLiteral(comparison.Right) || IsNullLiteral(comparison.Left))
        {
            var (other, nothing) = IsNullLiteral(comparison.Right) ? (comparison.Left, (Literal)comparison.Right) : (comparison.Right, (Literal)comparison.Left);
            if (Followed(other) is not { } checkedName)
            {
                // a?.b != null got past a; a?.b !== null need not have, as undefined is not null.
                var gotPast = op == BinaryOperator.NotEqual && (!comparison.Strict || nothing.Nothing == NothingKind.Undefined);
                return gotPast && IsAChain(other) ? AssumeSomething(state, other) : state;
            }

            var value = state[checkedName];

            // A Go list or map with nothing in it may be nil or not: []int{} is not, and one never given a value is.
            if (language == SourceLanguage.Go && value.IsOnly(ValueKind.List | ValueKind.Dictionary) && value.Length.Contains(0))
                return op == BinaryOperator.Equal ? Store(state, checkedName, value with { Length = Interval.Exactly(0) }) : state;

            return op switch
            {
                BinaryOperator.Equal or BinaryOperator.Is =>
                    Store(state, checkedName, comparison.Strict ? StrictlyEqual(value, nothing.Nothing) : value.OnlyNull()),
                BinaryOperator.NotEqual or BinaryOperator.IsNot =>
                    Store(state, checkedName, comparison.Strict ? StrictlyDifferent(value, nothing.Nothing) : value.WithoutNull() with { NullnessKnown = true }),
                _ => state,
            };
        }

        if (op is BinaryOperator.Is or BinaryOperator.IsNot) return state;

        state = PastNothing(PastNothing(state, comparison, comparison.Left, comparison.Right, holds), comparison, comparison.Right, comparison.Left, holds);
        if (!state.IsReachable) return state;

        var ordering = op is BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual;
        var left = OrConstant(comparison.Left, Evaluate(comparison.Left, state), comparison.Right);
        var right = OrConstant(comparison.Right, Evaluate(comparison.Right, state), comparison.Left);
        if (ordering)
        {
            left = AsNumberWhenComparedWithOne(left, right);
            right = AsNumberWhenComparedWithOne(right, left);
        }
        // "1" == 1 holds in JavaScript, so only === says that something equal to a number is one.
        if (op == BinaryOperator.Equal && (language != SourceLanguage.JavaScript || comparison.Strict))
        {
            left = AsTheNumberWrittenOut(left, comparison.Right, right);
            right = AsTheNumberWrittenOut(right, comparison.Left, left);
        }
        if (!left.IsNumber || !right.IsNumber) return state;
        (left, right) = Beside(comparison, left, right);

        // C compares a number that has a sign with one that has none as if it had none either: -1 < size is false, and i < size
        // holds for no i below 0 while size is no more than half of what its type holds, as only then is each such i past it
        // when read without its sign. Where the test does not say that, nothing is learned from it.
        if (Unsigned.BitsComparedIn(comparison) is { } comparedIn && (left.Number.Low < 0 || right.Number.Low < 0))
        {
            var half = (double)UnsignedNumbers.PastTheLargest(comparedIn - 1);
            var mayBeBelowIsTheLess = left.Number.Low < 0 && right.Number.Low >= 0 && right.Number.High < half ? op is BinaryOperator.Less or BinaryOperator.LessOrEqual
                : right.Number.Low < 0 && left.Number.Low >= 0 && left.Number.High < half && op is BinaryOperator.Greater or BinaryOperator.GreaterOrEqual;
            if (!mayBeBelowIsTheLess) return state;

            (left, right) = (left.WithNumber(left.Number.Meet(Interval.NonNegative)), right.WithNumber(right.Number.Meet(Interval.NonNegative)));
            if (left.Number.IsEmpty || right.Number.IsEmpty) return state;
            state = Refine(Refine(state, comparison.Left, Interval.NonNegative, null, integers: true), comparison.Right, Interval.NonNegative, null, integers: true);
        }

        // A number read twice from one variable that nothing else changes is the same number: n > n and n < n hold for no n,
        // not even NaN, and for whole numbers n == n, n <= n and n >= n hold for every n and n != n for none. Read from the
        // test as written, not from op: not n <= n is n > n only where n is not NaN.
        if (comparison.Left is Name { Identifier: var once } && comparison.Right is Name { Identifier: var again } && once == again && !Volatile.Contains(once))
        {
            var whole = left.IsOnly(ValueKind.Integer | ValueKind.Boolean);
            bool? holdsForEvery = comparison.Operator switch
            {
                BinaryOperator.Less or BinaryOperator.Greater => false,
                BinaryOperator.Equal or BinaryOperator.LessOrEqual or BinaryOperator.GreaterOrEqual when whole => true,
                BinaryOperator.NotEqual when whole => false,
                _ => null,
            };
            if (holdsForEvery is { } always) return always == holds ? state : AbstractState.Unreachable;
        }

        if (state.KnowsPast && Contradicts(state, comparison.Left, op, comparison.Right)) return AbstractState.Unreachable;

        state = Known(state, comparison.Left, left);
        state = Known(state, comparison.Right, right);

        var integers = left.IsOnly(ValueKind.Integer | ValueKind.Boolean) && right.IsOnly(ValueKind.Integer | ValueKind.Boolean);
        var leftAllowed = Allowed(op, right.Number, integers);
        var rightAllowed = Allowed(Mirror(op), left.Number, integers);

        if (left.Number.Meet(leftAllowed).IsEmpty || right.Number.Meet(rightAllowed).IsEmpty) return AbstractState.Unreachable;

        state = Refine(state, comparison.Left, leftAllowed, op == BinaryOperator.NotEqual ? right.Number : null, integers);
        state = Refine(state, comparison.Right, rightAllowed, op == BinaryOperator.NotEqual ? left.Number : null, integers);
        if (op == BinaryOperator.NotEqual && right.Number is { IsExact: true, Low: 0 }) state = PartsNotZero(state, comparison.Left);
        return ordering && integers ? Remember(state, comparison.Left, op, comparison.Right) : state;
    }

    /// <summary>
    /// What a comparison that came out true says of a side that may be nothing: equal to a value that is something, it is
    /// something too, and a?.size > 3 or a?.id === b.id got past a, as undefined is neither more nor less than anything.
    /// </summary>
    private AbstractState PastNothing(AbstractState state, Binary comparison, Expr side, Expr other, bool holds)
    {
        var equal = comparison.Operator == (holds ? BinaryOperator.Equal : BinaryOperator.NotEqual);
        if (IsAChain(side)) return equal || holds && comparison.Operator != BinaryOperator.NotEqual ? AssumeSomething(state, side) : state;
        if (!equal || Followed(side) is not { } name || !state[name].MayBeNull) return state;

        var compared = Evaluate(other, state);
        return compared is { MayBeNull: false, NullnessKnown: true, IsImpossible: false } ? AssumeSomething(state, side) : state;
    }

    /// <summary>Whether an expression is a?.b, which is nothing where a is.</summary>
    private static bool IsAChain(Expr expression) => expression is Conditional { WhenFalse: Literal { Kind: LiteralKind.Null } };

    /// <summary>
    /// Whether what is known of a variable past a bound rules out <paramref name="left"/> <paramref name="op"/>
    /// <paramref name="right"/>, read with either side as the variable: past it, it is neither below nor at it.
    /// </summary>
    private static bool Contradicts(AbstractState state, Expr left, BinaryOperator op, Expr right) =>
        Against(state, left, op, right) || Against(state, right, Mirror(op), left);

    private static bool Against(AbstractState state, Expr side, BinaryOperator op, Expr other) =>
        side is Name { Identifier: var name } && op switch
        {
            BinaryOperator.Less => state.IsPast(name, IrText.Of(other), strictly: false),
            BinaryOperator.LessOrEqual or BinaryOperator.Equal => state.IsPast(name, IrText.Of(other), strictly: true),
            _ => false,
        };

    /// <summary>
    /// A comparison of whole numbers that holds, kept as a variable past a bound, which ranges cannot say when neither is
    /// known: i &lt;= first.length() came out false, so i &gt; first.length() - until either is given another value. When the
    /// loop it ends is followed by another testing the same, with i never set back, that loop cannot start.
    /// </summary>
    private AbstractState Remember(AbstractState state, Expr left, BinaryOperator op, Expr right)
    {
        var (past, bound) = op switch
        {
            BinaryOperator.Greater or BinaryOperator.GreaterOrEqual => (left, right),
            BinaryOperator.Less or BinaryOperator.LessOrEqual => (right, left),
            _ => (null, null),
        };

        if (past is not Name { Identifier: var name } || bound is null || !Followable(name) || !state[name].IsOnly(ValueKind.Integer | ValueKind.Boolean) ||
            BoundRead(bound, state) is not { } boundName || boundName == name)
            return state;

        return state.Passed(name, IrText.Of(bound), boundName, strictly: op is BinaryOperator.Greater or BinaryOperator.Less);
    }

    /// <summary>
    /// The variable a bound is read from, when it can only change by being given another value: one of the function's own
    /// variables holding a whole number, or the length of one holding a text, where texts never change - len(s),
    /// s.length(), s.Length. A list grows when something is added to it, and a C++ string when it is appended to, though
    /// neither is given another value; so does a C string written through.
    /// </summary>
    private string? BoundRead(Expr bound, AbstractState state) => bound switch
    {
        Name { Identifier: var name } when Followable(name) && state[name].IsOnly(ValueKind.Integer | ValueKind.Boolean) => name,
        _ when language is not (SourceLanguage.C or SourceLanguage.Cpp) && LengthOf(bound, state) is { Identifier: var text } && Followable(text) &&
               state[text].MayBe(ValueKind.Text) && state[text].IsOnly(ValueKind.Text | ValueKind.Null) => text,
        _ => null,
    };

    /// <summary>
    /// A variable changed only where the function gives it a value: its own, not one a function written inside it uses, and
    /// not one whose address it hands out - under any name a C++ reference gives it, through which it is written as well.
    /// </summary>
    private bool Followable(string name) =>
        Locals is not null && Locals.Contains(name) && !IsVolatile(name) && !Addresses.Variables.Contains(name) &&
        !References.Sharing(name).Any(Addresses.Variables.Contains);

    private static bool IsNullLiteral(Expr expression) => expression is Literal { Kind: LiteralKind.Null };

    /// <summary>
    /// What a value is when x === null - or x === undefined - holds: that nothing. A value whose nothing is the other one
    /// never is, so that way through cannot be taken.
    /// </summary>
    private static AbstractValue StrictlyEqual(AbstractValue value, NothingKind nothing)
    {
        if (value.MayBeNull && Nothings.AreDifferent(value.KnownNothing, nothing)) return value.Kept(ValueKind.Nothing);

        var only = value.OnlyNull();
        return only.IsImpossible || nothing == NothingKind.NullOrUndefined ? only : only with { NothingIs = nothing };
    }

    /// <summary>
    /// What a value is when x !== null - or x !== undefined - holds. Undefined is not null, so a value whose nothing is the
    /// other one keeps it, and one that is nothing alone, of a kind not known, is the other one. A value that may or may not
    /// be nothing, of a kind not known, is taken to be the nothing the program tests for, as it was before === and == were
    /// told apart: the program can know which nothing what it calls gives back, where the analysis does not.
    /// </summary>
    private static AbstractValue StrictlyDifferent(AbstractValue value, NothingKind nothing)
    {
        if (!value.MayBeNull || value.KnownNothing == nothing) return value.WithoutNull();
        if (Nothings.AreDifferent(value.KnownNothing, nothing)) return value;

        var nothingAlone = value.IsNull && value.NullnessKnown && nothing != NothingKind.NullOrUndefined;
        return nothingAlone ? value with { NothingIs = Nothings.Other(nothing) } : value.WithoutNull();
    }

    /// <summary>The name a variable is followed under: its own, or for this.x in Java and C#, the field's.</summary>
    private string? Followed(Expr expression) => expression is Name name ? name.Identifier : FieldName(expression);

    /// <summary>Something ordered against a number must be a number itself, or the comparison would have failed.</summary>
    private static AbstractValue AsNumberWhenComparedWithOne(AbstractValue value, AbstractValue other) =>
        value.IsUnknown && other.IsNumber ? new AbstractValue(ValueKind.Integer | ValueKind.Real, Interval.Top, Interval.Empty) : value;

    /// <summary>Something equal to a number written out is that number: after answer != 1 fails, answer is 1, and so not 2.</summary>
    private static AbstractValue AsTheNumberWrittenOut(AbstractValue value, Expr comparedWith, AbstractValue other) =>
        value.IsUnknown && other.IsNumber && other.Number.IsExact && IsANumberWrittenOut(comparedWith)
            ? new AbstractValue(ValueKind.Integer | ValueKind.Real, other.Number, Interval.Empty)
            : value;

    private static bool IsANumberWrittenOut(Expr expression) =>
        (expression is Unary { Operator: UnaryOperator.Negate, Operand: var negated } ? negated : expression) is Literal { Kind: LiteralKind.Integer or LiteralKind.Real };

    private AbstractState Known(AbstractState state, Expr side, AbstractValue value) =>
        side is Name name && state[name.Identifier].IsUnknown && value.IsNumber ? Store(state, name.Identifier, value) : state;

    private AbstractState Refine(AbstractState state, Expr side, Interval allowed, Interval? excluded, bool integers)
    {
        switch (side)
        {
            case Name name:
                var value = state[name.Identifier];
                if (!value.IsNumber) return state;
                var refined = value.WithNumber(allowed);
                if (excluded is { IsExact: true } single) refined = Excluding(refined, single.Low, integers);
                return Store(state, name.Identifier, refined);

            case var measuring when LengthOf(measuring, state) is { } sized:
                var measured = state[sized.Identifier];

                // $null.Count is 0, so a variable whose count is not 0 is something.
                if (IsPowerShell)
                {
                    var isSomething = !allowed.Contains(0) || excluded is { IsExact: true, Low: 0 };
                    if (measured.MayBeNull && !isSomething) return state;
                    if (isSomething) measured = measured.WithoutNull() with { NullnessKnown = true };
                }

                var lengthAllowed = allowed.Meet(Interval.NonNegative);
                var kept = measured.WithLength(lengthAllowed);
                if (excluded is { IsExact: true } lengthExcluded)
                {
                    var others = Excluding(AbstractValue.Integer(kept.Length), lengthExcluded.Low, true);

                    // Empty and yet not of size 0: no such collection, so the code is never reached this way.
                    if (others.IsImpossible && kept.IsOnly(ValueKind.Sized)) return AbstractState.Unreachable;
                    kept = kept with { Length = others.Number };
                }

                return Store(state, sized.Identifier, kept);

            default:
                return state;
        }
    }

    /// <summary>The variable whose length this expression reads: len(x), x.length, x.length(), x.size(), x.Length or x.Count.</summary>
    private Name? LengthOf(Expr expression, AbstractState state) => expression switch
    {
        _ when IsPowerShell => expression is Member { Target: Name measured, MemberName: "Count" or "Length" } read && MeasuresItself(read.MemberName, state[measured.Identifier]) ? measured : null,
        // ${#names[@]} is how many items an array has, and ${#name} how long a text is.
        _ when IsBash => expression is Member { Target: Name counted, MemberName: BashForms.Items or BashForms.Characters } asked &&
                         state[counted.Identifier].IsOnly(asked.MemberName == BashForms.Items ? BashArray : ValueKind.Text) ? counted : null,
        Call { Callee: Name { Identifier: "len" }, Arguments: [{ Value: Name sized }] } when IsPython => sized,
        Member { Target: Name sized, MemberName: "length" or "Length" or "Count" } when !IsPython => sized,
        Call { Callee: Member { Target: Name sized, MemberName: "length" or "size" or "Count" }, Arguments.Count: 0 } when !IsPython => sized,
        _ => null,
    };

    private static AbstractValue Excluding(AbstractValue value, double point, bool integers)
    {
        var range = value.Number;
        if (range.IsExact && range.Low == point) return value with { Kinds = ValueKind.Nothing };
        if (!integers) return value;
        if (range.Low == point) return value with { Number = new Interval(point + 1, range.High) };
        if (range.High == point) return value with { Number = new Interval(range.Low, point - 1) };
        return value;
    }

    private static Interval Allowed(BinaryOperator op, Interval other, bool integers)
    {
        return op switch
        {
            BinaryOperator.Less => new Interval(double.NegativeInfinity, integers ? other.High - 1 : Math.BitDecrement(other.High)),
            BinaryOperator.LessOrEqual => new Interval(double.NegativeInfinity, other.High),
            BinaryOperator.Greater => new Interval(integers ? other.Low + 1 : Math.BitIncrement(other.Low), double.PositiveInfinity),
            BinaryOperator.GreaterOrEqual => new Interval(other.Low, double.PositiveInfinity),
            BinaryOperator.Equal => other,
            _ => Interval.Top,
        };
    }

    private static BinaryOperator Opposite(BinaryOperator op) => op switch
    {
        BinaryOperator.Less => BinaryOperator.GreaterOrEqual,
        BinaryOperator.LessOrEqual => BinaryOperator.Greater,
        BinaryOperator.Greater => BinaryOperator.LessOrEqual,
        BinaryOperator.GreaterOrEqual => BinaryOperator.Less,
        BinaryOperator.Equal => BinaryOperator.NotEqual,
        BinaryOperator.NotEqual => BinaryOperator.Equal,
        BinaryOperator.Is => BinaryOperator.IsNot,
        BinaryOperator.IsNot => BinaryOperator.Is,
        _ => op,
    };

    private static BinaryOperator Mirror(BinaryOperator op) => op switch
    {
        BinaryOperator.Less => BinaryOperator.Greater,
        BinaryOperator.LessOrEqual => BinaryOperator.GreaterOrEqual,
        BinaryOperator.Greater => BinaryOperator.Less,
        BinaryOperator.GreaterOrEqual => BinaryOperator.LessOrEqual,
        _ => op,
    };
}
