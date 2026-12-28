using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Profiling;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// What reading a file in parts needs of its language: how the file is outlined and cut, the parser that reads its parts, the
/// memory that was measured to take, and the words for what its parts could and could not show. Everything else - which
/// parts are read when, and by which checks - is the same for every language, and in <see cref="PartitionedAnalysis"/>.
/// </summary>
public abstract class PartsReader
{
    /// <summary>The language's name: "Java".</summary>
    public abstract string Language { get; }

    /// <summary>"Java's parser": what reads the parts, and says the mistakes in how they are written.</summary>
    public string Parser => $"{Language}'s parser";

    /// <summary>The stage the parser's runs are timed as.</summary>
    internal abstract string ParserStage { get; }

    /// <summary>What reading its parts was measured to take, and how many of them one run of the parser reads.</summary>
    public abstract PartsCost Cost { get; }

    /// <summary>What a comment to the end of a line starts with.</summary>
    internal abstract string CommentMark { get; }

    /// <summary>Whether a part, with the lines written round it, compiles on its own - so a change in it is shown to compile there, not in a copy of the whole file.</summary>
    public abstract bool PartsCompileAlone { get; }

    /// <summary>Whether a mistake in how the code is written, once met, leaves the rest of the file as the parser cannot be said to read it: Python stops at the first.</summary>
    internal abstract bool StopsAtTheFirstMistake { get; }

    /// <summary>What a cut falls between, and what it so never splits.</summary>
    internal abstract string CutsSaid { get; }

    /// <summary>What a file that ends unfinished may have left open.</summary>
    internal abstract string LeftOpenSaid { get; }

    /// <summary>What a function another part can call is called: "static method".</summary>
    internal abstract string CalledAcrossParts { get; }

    /// <summary>What such a function gives back more than, for the parts that call it to be read again: "its declared type says".</summary>
    internal abstract (string OfOne, string OfMany) GivesMoreThan { get; }

    /// <summary>The calls from one part to another that are not followed.</summary>
    internal abstract string CallsNotFollowed { get; }

    /// <summary>Reads the file once for where its parts are cut and what each needs of the rest.</summary>
    internal abstract Task<FileOutline> OutlineAsync(string file, int linesPerPart, long charactersPerPart, CancellationToken stop, Action<long, long>? bytesRead);

    /// <summary>Reads parts, each written to a file of its own, into a program each, at the file's own lines.</summary>
    internal abstract Task<IReadOnlyDictionary<string, IrProgram>> ParseAsync(string file, IReadOnlyDictionary<string, FilePart> partFiles, StageClock stages, string partNumbers,
        CancellationToken stop);

    /// <summary>How many findings' changes may be compiled at the same time.</summary>
    internal abstract int ChangesCompiledAtOnce(LargeFileBudget budget, long fileBytes);
}

/// <summary>Java read in parts: cut between the members of its classes, its parts parsed four to a run by the program's JDK.</summary>
public sealed class JavaPartsReader(string javac, string java) : PartsReader
{
    public override string Language => "Java";

    internal override string ParserStage => PartitionedAnalysis.Stages.JavasParser;

    public override PartsCost Cost => PartsCost.OfJava;

    internal override string CommentMark => "//";

    public override bool PartsCompileAlone => false;

    internal override bool StopsAtTheFirstMistake => false;

    internal override string CutsSaid => "two members of a class so no method was split";

    internal override string LeftOpenSaid => "a brace, a comment or a text block";

    internal override string CalledAcrossParts => "static method";

    internal override (string OfOne, string OfMany) GivesMoreThan => ("its declared type says", "their declared types say");

    internal override string CallsNotFollowed =>
        "to a method a subclass can replace, and to a method whose name is written more than once in its class with as many parameters, or with a variable number";

    internal override async Task<FileOutline> OutlineAsync(string file, int linesPerPart, long charactersPerPart, CancellationToken stop, Action<long, long>? bytesRead) =>
        await JavaFileOutline.ReadAsync(file, linesPerPart, charactersPerPart, stop, bytesRead);

    internal override Task<IReadOnlyDictionary<string, IrProgram>> ParseAsync(string file, IReadOnlyDictionary<string, FilePart> partFiles, StageClock stages, string partNumbers,
        CancellationToken stop) =>
        JavaFrontend.ReadPartsAsync([.. partFiles.Keys], javac, java, path => (file, partFiles[path].FileLineOf), stop,
            new JavaFrontend.StagesTimed(stages, ParserStage, PartitionedAnalysis.Stages.IntoAxiomsForm, PartitionedAnalysis.Stages.ReadingInParts, partNumbers));

    internal override int ChangesCompiledAtOnce(LargeFileBudget budget, long fileBytes) => budget.FixCompilesAtOnce(fileBytes, JavaCompileServer.CompilesAtOnce);
}

/// <summary>Python read in parts: cut between the statements of the file and of its classes, each part parsed by a run of its own of the program's Python.</summary>
public sealed class PythonPartsReader(string interpreter) : PartsReader
{
    public override string Language => "Python";

    internal override string ParserStage => PartitionedAnalysis.Stages.PythonsParser;

    public override PartsCost Cost => PartsCost.OfPython;

    internal override string CommentMark => "#";

    public override bool PartsCompileAlone => true;

    internal override bool StopsAtTheFirstMistake => true;

    internal override string CutsSaid => "two statements written directly in the file or in a class so no function was split";

    internal override string LeftOpenSaid => "a bracket or a text";

    internal override string CalledAcrossParts => "function";

    internal override (string OfOne, string OfMany) GivesMoreThan => ("is known without reading it", "is known without reading them");

    internal override string CallsNotFollowed =>
        "to a method of an object, to a class to make one, and to a function whose name the file gives to something more than once, or may import from a module by *";

    internal override async Task<FileOutline> OutlineAsync(string file, int linesPerPart, long charactersPerPart, CancellationToken stop, Action<long, long>? bytesRead) =>
        await PythonFileOutline.ReadAsync(file, linesPerPart, charactersPerPart, stop, bytesRead);

    internal override Task<IReadOnlyDictionary<string, IrProgram>> ParseAsync(string file, IReadOnlyDictionary<string, FilePart> partFiles, StageClock stages, string partNumbers,
        CancellationToken stop) =>
        PythonFrontend.ReadPartsAsync([.. partFiles.Keys], interpreter, path => (file, partFiles[path].FileLineOf), stages, partNumbers, stop);

    /// <summary>Each compiles its part in a run of Python of its own, so as many as the checks of a large file run at once.</summary>
    internal override int ChangesCompiledAtOnce(LargeFileBudget budget, long fileBytes) => budget.Profile == ResourceProfile.Eco ? 1 : budget.MaxConcurrentUnits;
}
