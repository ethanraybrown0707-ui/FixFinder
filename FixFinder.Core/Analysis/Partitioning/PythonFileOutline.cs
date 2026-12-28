using FixFinder.Core.Analysis.Checks;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// A Python file read once, from start to end, a line at a time - never held whole - for what its parts need: its imports,
/// every class's statement and the names its body gives values to, the names the file binds, and where it is cut into parts,
/// each of whole statements. A part is written with lines of the file round it - its imports, and the classes open where it
/// starts - each as the file has it.
/// </summary>
public sealed class PythonFileOutline : FileOutline
{
    public required IReadOnlyList<PythonClassOutline> Classes { get; init; }

    public override IReadOnlyList<IClassOutline> ClassesDeclared => Classes;

    /// <summary>The import statements written directly in the file, each once.</summary>
    public required IReadOnlyList<IReadOnlyList<KeptLine>> Imports { get; init; }

    /// <summary>Whether there were more imports than Axiom keeps.</summary>
    public required bool ImportsLeftOut { get; init; }

    /// <summary>Whether the file has a from ... import *, and whether one is where no part but its own is shown it.</summary>
    public required (bool Anywhere, bool InABlock) ImportsEveryName { get; init; }

    /// <summary>The names the file binds, in itself and in each class.</summary>
    internal NamesBound Names { get; init; } = new();

    /// <summary>The key a call to a function written in the file itself is known by across its parts: Python tells functions apart by name alone, not by their arguments.</summary>
    public static string KeyOf(string function) => MethodsElsewhere.KeyOf(NamesBound.InTheFile, function, 0);

    /// <summary>
    /// Whether a function written in the file itself is what its name stands for everywhere in the file: the file binds the
    /// name once - never again by an assignment, an import, a loop or a function that says it global - and imports no module's
    /// every name, any of which could be this one.
    /// </summary>
    public override bool MethodWrittenOnce(string key) =>
        MethodsElsewhere.ClassOfKey(key).Length == 0 && MayWrite(key) && !MayRunAnotherMethod(key) && !ImportsEveryName.Anywhere;

    /// <summary>Whether a name a part binds once could stand for something else the file binds to it in another part.</summary>
    public override bool MayRunAnotherMethod(string key)
    {
        var owner = MethodsElsewhere.ClassOfKey(key);
        var name = MethodsElsewhere.MethodOfKey(key);
        if (owner.Length == 0) return ImportsEveryName.InABlock || ImportsLeftOut || Names.BindsMoreThanOnce(NamesBound.InTheFile, name);
        return Names.WritesMoreThanOneClassNamed(owner) || Names.BindsMoreThanOnce(owner, name);
    }

    /// <summary>Whether the file itself binds a function's name: a call to print, or to a name of another module, is to nothing a part holds.</summary>
    public override bool MayWrite(string key) => Names.Binds(MethodsElsewhere.ClassOfKey(key), MethodsElsewhere.MethodOfKey(key));

    public override bool NeverComesBack(string key) =>
        Names.NeverComesBack(MethodsElsewhere.ClassOfKey(key), MethodsElsewhere.MethodOfKey(key)) && !MayRunAnotherMethod(key);

    public override bool GivesAValueTo(string name) => Names.Binds(NamesBound.InTheFile, name);

    /// <summary>
    /// Reads the file a line at a time and plans its parts, each ending after the last line of a statement -
    /// <see cref="FileOutline.PartPlanner"/> says which - so what is written above the next one stays with it.
    /// </summary>
    public static async Task<PythonFileOutline> ReadAsync(string file, int linesPerPart, long charactersPerPart, CancellationToken stop,
        Action<long, long>? bytesRead = null)
    {
        var members = new PythonMemberReader();
        var planner = new PartPlanner(linesPerPart, charactersPerPart);
        Func<IReadOnlyList<int>> openClasses = members.OpenClasses;
        long characters = 0, charactersToTheLastCode = 0;

        var read = await ReadLinesAsync(file, line =>
        {
            members.Read(line);
            if (members.CanCutBefore) planner.CanCutAfter(members.LastLineOfCode, charactersToTheLastCode, members.AfterADefinition, openClasses);
            characters += line.Length;
            if (members.HeldCode) charactersToTheLastCode = characters;
        }, stop, bytesRead);
        members.EndTheFile();

        return new PythonFileOutline
        {
            File = read.File, Bytes = read.Bytes, LastWritten = read.LastWritten, Lines = members.LinesRead,
            Classes = members.Classes, Imports = members.Imports, ImportsLeftOut = members.ImportsLeftOut,
            ImportsEveryName = (members.ImportsEveryNameOfAModule, members.ImportsEveryNameInABlock), Names = members.Names,
            Parts = planner.Finished(members.LinesRead, characters, members.OpenClasses()),
            EndedOpen = members.InsideAStatement,
        };
    }

    /// <summary>The imports the file makes before the part, then each class open where it starts: its decorators, its statement, and the names its body gives values to outside the part.</summary>
    protected override IReadOnlyList<WrittenLine> HeaderOf(PartPlan part)
    {
        var header = new List<WrittenLine>();
        foreach (var import in Imports.Where(import => import[0].Line < part.FirstLine)) header.AddRange(import.Select(line => WrittenLine.Of(line, isClass: false)));

        foreach (var classIndex in part.OpenAtStart)
        {
            var open = Classes[classIndex];
            header.AddRange(open.Declaration.Select(line => WrittenLine.Of(line, isClass: true)));
            foreach (var field in open.Fields.Where(field => field[0].Line < part.FirstLine || field[0].Line > part.LastLine))
                header.AddRange(field.Select(line => WrittenLine.Of(line, isClass: false)));
        }

        return header;
    }

    /// <summary>The imports the file makes past the part, which its functions can use when they are called after them.</summary>
    protected override IReadOnlyList<WrittenLine> FooterOf(PartPlan part) =>
        [.. Imports.Where(import => import[0].Line > part.LastLine).SelectMany(import => import).Select(line => WrittenLine.Of(line, isClass: false))];
}
