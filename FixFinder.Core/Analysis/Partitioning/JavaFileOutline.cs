using System.Text;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// A Java file read once, from start to end, a line at a time - never held whole - for what its parts need: every class's
/// declaration, fields and methods, the package and imports, and where the file is cut into parts, each of whole members.
/// </summary>
public sealed class JavaFileOutline : FileOutline
{
    public required IReadOnlyList<JavaClassOutline> Classes { get; init; }

    public override IReadOnlyList<IClassOutline> ClassesDeclared => Classes;

    /// <summary>The package and imports, on one line.</summary>
    public required string Prologue { get; init; }

    /// <summary>Whether the package and imports were longer than Axiom keeps.</summary>
    public required bool PrologueCut { get; init; }

    private ILookup<string, JavaClassOutline>? _classesByName;

    /// <summary>
    /// Whether the method of a key - "Shop.perBox/0" - is the one method a call by its name and number of arguments runs:
    /// the class's own name is that of one class of the file only, whose body closed, and the class writes no other method
    /// of the name with as many parameters, nor one of the name taking a variable number of arguments. Anything less, and a
    /// call by that name could run another method than the one the key was offered for.
    /// </summary>
    public override bool MethodWrittenOnce(string key) =>
        ClassesNamed(key) is [{ OverloadsNotToldApart: { } notToldApart }] && !CouldBeTakenForAnother(notToldApart, key);

    /// <summary>
    /// Whether a call by the name and number of arguments of a key could run a method of the file other than one a part
    /// holds: a class of the key's own name writes the name more than once with as many parameters, or with a variable
    /// number, or its body never closed. A part's reading does not take such a call to run the one method it holds.
    /// </summary>
    public override bool MayRunAnotherMethod(string key) =>
        ClassesNamed(key).Any(declared => declared.OverloadsNotToldApart is not { } notToldApart || CouldBeTakenForAnother(notToldApart, key));

    public override bool MayHold(string key) => ClassesNamed(key).Count > 0;

    private IReadOnlyDictionary<string, IReadOnlyList<string>>? _enumCases;

    /// <summary>A name that more than one class of the file has is left out, as a part cannot tell which is meant.</summary>
    public override IReadOnlyDictionary<string, IReadOnlyList<string>> EnumCases => _enumCases ??= Classes.GroupBy(declared => declared.Name, StringComparer.Ordinal)
        .Where(named => named.Count() == 1 && named.Single().Constants.Count > 0)
        .ToDictionary(named => named.Key, named => named.Single().Constants, StringComparer.Ordinal);

    public override bool NeverComesBack(string key) =>
        ClassesNamed(key) is [var declared] && declared.AlwaysThrow.Contains(Checks.MethodsElsewhere.MethodAndArgumentsOfKey(key)) && !MayRunAnotherMethod(key);

    private List<JavaClassOutline> ClassesNamed(string key)
    {
        _classesByName ??= Classes.ToLookup(declared => declared.Name, StringComparer.Ordinal);
        return _classesByName[Checks.MethodsElsewhere.ClassOfKey(key)].ToList();
    }

    private static bool CouldBeTakenForAnother(IReadOnlySet<string> notToldApart, string key) =>
        notToldApart.Contains(Checks.MethodsElsewhere.MethodAndArgumentsOfKey(key)) || notToldApart.Contains($"{Checks.MethodsElsewhere.MethodOfKey(key)}/*");

    /// <summary>Reads the file a line at a time and plans its parts, each ending after a whole member; <see cref="FileOutline.PartPlanner"/> says where.</summary>
    public static async Task<JavaFileOutline> ReadAsync(string file, int linesPerPart, long charactersPerPart, CancellationToken stop,
        Action<long, long>? bytesRead = null)
    {
        var members = new JavaMemberReader();
        var planner = new PartPlanner(linesPerPart, charactersPerPart);
        Func<IReadOnlyList<int>> openClasses = members.OpenClasses;
        long characters = 0;

        var read = await ReadLinesAsync(file, line =>
        {
            members.Read(line);
            characters += line.Length;
            if (members.CanCutHere) planner.CanCutAfter(members.LinesRead, characters, members.EndsAMember, openClasses);
        }, stop, bytesRead);

        return new JavaFileOutline
        {
            File = read.File, Bytes = read.Bytes, LastWritten = read.LastWritten, Lines = members.LinesRead,
            Classes = members.Classes, Prologue = members.Prologue, PrologueLine = members.PrologueLine, PrologueCut = members.PrologueCut,
            Parts = planner.Finished(members.LinesRead, characters, members.OpenClasses()),
            EndedOpen = !members.CanCutHere || members.BracesOpen > 0,
        };
    }

    /// <summary>The line the package and imports start on.</summary>
    public required int PrologueLine { get; init; }

    /// <summary>
    /// The line Axiom writes before a part's own lines: the package and imports, then each class open where the part starts -
    /// its declaration, and its fields declared outside the part - with where each piece starts on it and the file's line it
    /// is written on; none for the file's first part, which starts with them.
    /// </summary>
    protected override IReadOnlyList<WrittenLine> HeaderOf(PartPlan part)
    {
        if (part.FirstLine == 1) return [];

        var header = new StringBuilder();
        var places = new List<HeaderPlace>();

        void Add(string piece, int fileLine, bool isClass)
        {
            if (header.Length > 0) header.Append(' ');
            places.Add(new HeaderPlace(header.Length + 1, fileLine, isClass));
            header.Append(piece);
        }

        if (Prologue.Length > 0) Add(Prologue, PrologueLine, false);
        foreach (var classIndex in part.OpenAtStart)
        {
            var open = Classes[classIndex];

            // A part never starts among an enum's constants, so one that starts inside an enum starts after them, and Java
            // reads an enum's other members only after a ; says its constants have ended.
            Add(open.IsEnum ? open.Declaration + " ;" : open.Declaration, open.DeclaredOn, true);
            foreach (var field in open.Fields.Where(field => field.Line < part.FirstLine || field.Line > part.LastLine))
                Add(field.Text, field.Line, false);
        }

        return header.Length == 0 ? [] : [new WrittenLine(header.ToString(), places)];
    }

    protected override IReadOnlyList<WrittenLine> FooterOf(PartPlan part) => [.. part.OpenAtEnd.Select(_ => WrittenLine.ClosingBrace)];
}
