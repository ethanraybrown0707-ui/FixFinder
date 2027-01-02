using System.Text.Json.Serialization;
using FixFinder.Core.Analysis.Checks;

namespace FixFinder.Core.Analysis.ResourceBudgets;

/// <summary>
/// How a file read in parts is paced. Every one reads every line with every check: they differ only in how many parts are
/// read at the same time, and so in how much memory and processor time the reading takes and how long it lasts. Saved as
/// its number, as Axiom's other choices are, so a number this version has no name for is mended to Automatic rather than
/// failing the whole file of preferences.
/// </summary>
public enum ResourceProfile
{
    /// <summary>As many parts at once as half the memory free when the check starts holds - after room is left for everything else - and one fewer than the processors.</summary>
    Automatic,

    /// <summary>One part at a time: the least memory and processor time, and the longest.</summary>
    Eco,

    /// <summary>Half the processors Automatic would use, in the same memory.</summary>
    Balanced,

    /// <summary>One fewer than the processors, in up to three quarters of the memory free when the check starts.</summary>
    Performance,

    /// <summary>The parts at once and the lines in a part chosen in Settings, whatever the memory.</summary>
    Custom,
}

/// <summary>How a file is to be read in parts on this computer now: how many parts at once, how many lines each, and why.</summary>
public sealed record PartsPlan(int PartsAtOnce, int LinesPerPart, string Why);

/// <summary>This computer's memory as the system saw it at one moment: all of it, and what was free.</summary>
public sealed record MemoryNow(long TotalBytes, long FreeBytes)
{
    /// <summary>The memory now: all that this program may use, as .NET reads it, and what of it the system has free; a total of 0 when it could not be read.</summary>
    public static MemoryNow Read()
    {
        var memory = GC.GetGCMemoryInfo();
        var total = memory.TotalAvailableMemoryBytes;
        return new MemoryNow(total, Math.Clamp(MemoryFree.Now() ?? total - memory.MemoryLoadBytes, 0, total));
    }
}

/// <summary>
/// What a check of a large file may spend: how many of its checks run at once, how long each may take, how much memory the
/// work may hold before more of it waits, and how much work following paths may do. Chosen in Settings, kept with the other
/// preferences; a value outside its range is taken as the default, so a hand-edited file cannot turn a limit off.
/// </summary>
public sealed class LargeFileBudget
{
    /// <summary>The budget when nobody has chosen one: half this computer's processors, up to 4, at least 1.</summary>
    public static LargeFileBudget Default => new();

    /// <summary>How many of a large file's checks run at the same time: half this computer's processors, up to 4, unless chosen.</summary>
    public int MaxConcurrentUnits { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <summary>How many seconds one check of a large file may take before it is left unfinished and said so: 60 unless chosen.</summary>
    public int MaxUnitTimeSeconds { get; set; } = 60;

    /// <summary>
    /// How many megabytes the checks' work may hold before the next check waits for one running to finish: 2048, or half
    /// this computer's memory when that is less, unless chosen.
    /// </summary>
    public int MaxAnalysisMemoryMB { get; set; } = DefaultMemoryMB();

    /// <summary>
    /// How much work following paths may do in one check, counted as the solver counts it: 1,000,000 unless chosen - about
    /// five seconds on the computer it was set on.
    /// </summary>
    public long MaxSolverWork { get; set; } = PathFollowing.MostWorkPerProgram;

    /// <summary>
    /// The size, in megabytes, from which a Java file is read in parts rather than whole: as large as a whole reading of it was
    /// measured to fit in half this computer's memory, and never more than <see cref="LocalFixes.SourceFile.LargestRead"/>.
    /// </summary>
    public int ReadInPartsFromMB { get; set; } = DefaultReadInPartsFromMB(MeasuredMemoryPerJavaByte);

    /// <summary>
    /// The size, in megabytes, from which a Python file is read in parts rather than whole, worked out as
    /// <see cref="ReadInPartsFromMB"/> is: Python's trees take more memory for each byte of code than Java's do.
    /// </summary>
    public int ReadPythonInPartsFromMB { get; set; } = DefaultReadInPartsFromMB(MeasuredMemoryPerPythonByte);

    /// <summary>How a file read in parts is paced; with <see cref="ResourceProfile.Custom"/>, by <see cref="PartsAtOnce"/> and <see cref="LinesPerPart"/>.</summary>
    public ResourceProfile Profile { get; set; } = ResourceProfile.Automatic;

    /// <summary>How many parts of a file read in parts are read at the same time with the Custom profile: as many as this computer's memory and processors allow, unless chosen.</summary>
    public int PartsAtOnce { get; set; } = DefaultPartsAtOnce();

    /// <summary>How many lines a part of a file read in parts holds, about: it ends at the end of the member that takes it there.</summary>
    public int LinesPerPart { get; set; } = DefaultLinesPerPart;

    /// <summary>The ranges each limit may be chosen in: below them nothing gets done, above them a limit stops limiting.</summary>
    public static readonly (int Least, int Most) ConcurrentUnitsRange = (1, 64), UnitTimeRange = (5, 3600), MemoryRange = (256, 1_048_576);

    /// <summary>The ranges reading in parts may be chosen in.</summary>
    public static readonly (int Least, int Most) ReadInPartsFromRange = (1, (int)(LocalFixes.SourceFile.LargestRead / (1024 * 1024))),
        PartsAtOnceRange = (1, 64), LinesPerPartRange = (1_000, 1_000_000);

    /// <summary>
    /// The lines a part holds when nobody has chosen: of the sizes measured, it read fastest. With Java's reader as it is now,
    /// 1,001,140 lines (31 MB) of the billion-line file's workload classes - 70 of them, one after another - one part at a
    /// time, took 142 s to 156 s in parts of 20,000 lines (under .NET heap limits of 320 MB to 512 MB), 172 s in parts of
    /// 10,000 and 215 s in parts of 5,000 (each under a limit of 256 MB), with Axiom's Debug build, on 2026-12-23 on a Ryzen 9
    /// 270 laptop. Before the reader was changed, 2,502,850 lines (175 of the classes), 4 parts at once, took 332 s, 229 s and
    /// 233 s in parts of 5,000, 20,000 and 50,000 lines, on 2026-12-21.
    /// </summary>
    public const int DefaultLinesPerPart = 20_000;

    /// <summary>
    /// The most memory a whole check of a Java file was measured to hold for each byte of the file: 2,831 MB for the
    /// 3,402,076-byte file of 150 seeded mistakes in benchmarks/java-mega-150k, on 2026-12-21 - 872.6 bytes for each, taken as 873.
    /// </summary>
    public const int MeasuredMemoryPerJavaByte = 873;

    /// <summary>
    /// The most memory a whole check of a Python file was measured to hold for each byte of the file: 3,070 MB for a file of
    /// 1,414,588 bytes - 40,360 lines of functions and classes of Python 3.13's own library, one after another - on 2026-12-28:
    /// 2,275.7 bytes for each, taken as 2,276. The most of three: such files of 693,014 and 2,856,699 bytes held 894 MB and
    /// 1,885 MB, 1,353 and 692 bytes for each. All with the Release build.
    /// </summary>
    public const int MeasuredMemoryPerPythonByte = 2_276;

    /// <summary>
    /// The memory Axiom's own process was measured to need reading a Python file one part at a time, in megabytes, for parts of
    /// <see cref="DefaultLinesPerPart"/> lines: the most it held, 320 MB, within the least .NET heap limit it finished within,
    /// 192 MB - it did not within 128 MB - reading 80,007 lines of functions and classes of Python 3.13's own library, with the
    /// Release build on 2026-12-28.
    /// </summary>
    public const int MeasuredPythonFirstPartMB = 320;

    /// <summary>
    /// The memory Axiom's own process was measured to need for each Python part read at once past the first, in megabytes: the
    /// same reading finished within a .NET heap limit of 384 MB four parts at a time, and not within 256 MB - (384 - 192) / 3 =
    /// 64 MB a part. Those are the limits tried, not the least it could have finished within.
    /// </summary>
    public const int MeasuredMemoryPerPythonPartMB = 64;

    /// <summary>
    /// The memory one run of Python's own parser was measured to hold, in megabytes: at most 321 MB, reading the parts of that
    /// file, one to a run, with Python 3.13 on 2026-12-28.
    /// </summary>
    public const int MeasuredPythonRunMB = 321;

    /// <summary>
    /// The memory Axiom's own process was measured to need reading a Java file one part at a time, in megabytes, for parts of
    /// <see cref="DefaultLinesPerPart"/> lines: the .NET heap limit it finished within, 320 MB - reading 1,001,140 lines of
    /// the billion-line file's workload classes (70 of them) in 143 s, on 2026-12-23; smaller limits were not tried at this part
    /// size - and the 67 MB it held besides its heap reading 2,502,850 lines with no limit (686 MB held, 619 MB of it heap).
    /// Both were measured with Axiom's Debug build.
    /// </summary>
    public const int MeasuredFirstPartMB = 320 + 67;

    /// <summary>
    /// The memory Axiom's own process was measured to need for each Java part read at once past the first, in megabytes, for parts
    /// of <see cref="DefaultLinesPerPart"/> lines. Reading 1,001,140 lines of the billion-line file's workload classes (70 of them)
    /// finished within .NET heap limits of 320 MB one part at a time, 640 MB four at a time and 1,024 MB eight at a time, on
    /// 2026-12-23, with Axiom's Debug build: (640 - 320) / 3 = 107 MB a part, the larger of the two steps - four to eight took
    /// 96 MB a part. Those are the limits tried that it finished within, not the least it could have finished within.
    /// </summary>
    public const int MeasuredMemoryPerPartMB = 107;

    /// <summary>
    /// The memory one run of Java's reader was measured to hold, in megabytes: 331 MB, reading four parts of 28,604 lines of
    /// the billion-line file's workload classes, with the serial collector it is run with, on 2026-12-23.
    /// </summary>
    public const int MeasuredJavaRunMB = 331;

    /// <summary>
    /// The heap javac was measured to need to compile a Java file, for each byte of the file: the 31,775,370-byte file of
    /// 1,500,000 lines in benchmarks/java-monster-1500k compiled within a heap of 768 MB and not within one of 512 MB, with
    /// javac 21.0.12 on 2026-12-26 - 25.3 bytes for each, taken as 26.
    /// </summary>
    public const int MeasuredJavacHeapPerSourceByte = 26;

    /// <summary>
    /// The memory javac was measured to hold compiling a Java file, for each byte of the file: at most 959 MB compiling that
    /// file within the heap of 768 MB, on 2026-12-26 - 31.6 bytes for each, taken as 32.
    /// </summary>
    public const int MeasuredJavacMemoryPerSourceByte = 32;

    /// <summary>
    /// How many of a file's findings may have their fixes compiled at the same time, each in a copy of the whole file of
    /// <paramref name="fileBytes"/> bytes: no more than Java's compile server compiles at once; no more than fit in the heap its
    /// JVM takes when none is given, a quarter of this computer's memory; and no more than fit in what is free now past the room
    /// left for everything else - counting two compiles for each fix, as until the server has twice given the same answer as
    /// javac run on its own each fix is compiled both ways, and the file's bytes Axiom reads and the copy's it writes. At least
    /// one; one when the memory could not be read.
    /// </summary>
    public int FixCompilesAtOnce(long fileBytes, int compilesAtOnceByTheServer)
    {
        var mostByTheServer = Math.Max(1, compilesAtOnceByTheServer);
        var memory = ReadMemory();
        if (memory.TotalBytes <= 0 || fileBytes <= 0) return 1;

        var byTheServersHeap = memory.TotalBytes / 4 / (fileBytes * MeasuredJavacHeapPerSourceByte);
        var usable = Math.Max(0, memory.FreeBytes - HeadroomBytes(memory.TotalBytes));
        var byTheMemoryFree = usable / (fileBytes * (2L * MeasuredJavacMemoryPerSourceByte + 2));
        return (int)Math.Clamp(Math.Min(Math.Min(byTheServersHeap, byTheMemoryFree), mostByTheServer), 1, mostByTheServer);
    }

    /// <summary>The range the solver's work may be chosen in.</summary>
    public static readonly (long Least, long Most) SolverWorkRange = (10_000, 1_000_000_000);

    /// <summary>The time one check of a large file may take.</summary>
    [JsonIgnore]
    public TimeSpan MostTimeEach => TimeSpan.FromSeconds(MaxUnitTimeSeconds);

    /// <summary>The memory the work may hold, in bytes.</summary>
    [JsonIgnore]
    public long MostMemoryBytes => MaxAnalysisMemoryMB * 1024L * 1024;

    /// <summary>The size from which a Java file is read in parts, in bytes.</summary>
    [JsonIgnore]
    public long ReadInPartsFromBytes => ReadInPartsFromMB * 1024L * 1024;

    /// <summary>The size from which a Python file is read in parts, in bytes.</summary>
    [JsonIgnore]
    public long ReadPythonInPartsFromBytes => ReadPythonInPartsFromMB * 1024L * 1024;

    /// <summary>Reads this computer's memory now - <see cref="MemoryNow.Read"/>, unless a test gives its own - for the plan and while the reading goes on.</summary>
    [JsonIgnore]
    public Func<MemoryNow> ReadMemory { get; set; } = MemoryNow.Read;

    /// <summary>Reads the room on the disk the parts are written to - <see cref="DiskNow.Read"/>, unless a test gives its own - while the reading goes on.</summary>
    [JsonIgnore]
    public Func<DiskNow> ReadDisk { get; set; } = () => DiskNow.Read(Path.GetTempPath());

    /// <summary>This budget with every value outside its range put back to the default.</summary>
    public LargeFileBudget WithinRanges()
    {
        var defaults = Default;
        return new LargeFileBudget
        {
            MaxConcurrentUnits = Within(MaxConcurrentUnits, ConcurrentUnitsRange, defaults.MaxConcurrentUnits),
            MaxUnitTimeSeconds = Within(MaxUnitTimeSeconds, UnitTimeRange, defaults.MaxUnitTimeSeconds),
            MaxAnalysisMemoryMB = Within(MaxAnalysisMemoryMB, MemoryRange, defaults.MaxAnalysisMemoryMB),
            MaxSolverWork = MaxSolverWork >= SolverWorkRange.Least && MaxSolverWork <= SolverWorkRange.Most ? MaxSolverWork : defaults.MaxSolverWork,
            ReadInPartsFromMB = Within(ReadInPartsFromMB, ReadInPartsFromRange, defaults.ReadInPartsFromMB),
            ReadPythonInPartsFromMB = Within(ReadPythonInPartsFromMB, ReadInPartsFromRange, defaults.ReadPythonInPartsFromMB),
            PartsAtOnce = Within(PartsAtOnce, PartsAtOnceRange, defaults.PartsAtOnce),
            LinesPerPart = Within(LinesPerPart, LinesPerPartRange, defaults.LinesPerPart),
            Profile = Enum.IsDefined(Profile) ? Profile : defaults.Profile,
            ReadMemory = ReadMemory,
            ReadDisk = ReadDisk,
        };
    }

    /// <summary>The memory left for everything else while a file is read in parts: 1 GB, or 15% of all of it when that is more.</summary>
    public static long HeadroomBytes(long totalBytes) => Math.Max(1024L * 1024 * 1024, totalBytes * 15 / 100);

    /// <summary>
    /// How to read a file in parts on this computer now, by <see cref="Profile"/>: the parts at once worked out from the
    /// memory free at this moment, what its language's parts were measured to take - Java's, when none is given - and the
    /// processors, the lines in a part as chosen - and fewer only when not even one part of them fits, which is said, as a part
    /// cut smaller can follow fewer calls between its methods.
    /// </summary>
    public PartsPlan PlanNow(PartsCost? cost = null) => PlanFor(ReadMemory(), Environment.ProcessorCount, cost);

    /// <summary>How to read a file in parts with the memory and processors given; see <see cref="PlanNow"/>.</summary>
    public PartsPlan PlanFor(MemoryNow memory, int processors, PartsCost? cost = null) => Plan(Profile, PartsAtOnce, LinesPerPart, memory, processors, cost ?? PartsCost.OfJava);

    private static PartsPlan Plan(ResourceProfile profile, int chosenPartsAtOnce, int chosenLinesPerPart, MemoryNow memory, int processors, PartsCost cost)
    {
        if (profile == ResourceProfile.Custom)
            return new PartsPlan(chosenPartsAtOnce, chosenLinesPerPart,
                $"{chosenPartsAtOnce} {(chosenPartsAtOnce == 1 ? "part" : "parts")} at once of about {chosenLinesPerPart:N0} lines, as chosen in Settings");

        var freeMB = memory.FreeBytes / 1048576;
        var usableBytes = Math.Max(0, memory.FreeBytes - HeadroomBytes(memory.TotalBytes));
        var share = profile == ResourceProfile.Performance ? 0.75 : 0.5;
        var forPartsBytes = (long)(usableBytes * share);
        var byMemory = memory.TotalBytes <= 0 ? 1
            : forPartsBytes < cost.FirstPartBytes ? 0
            : (int)Math.Min(1 + (forPartsBytes - cost.FirstPartBytes) / cost.BytesPerPart, PartsAtOnceRange.Most);
        var byProcessors = profile switch
        {
            ResourceProfile.Eco => 1,
            ResourceProfile.Balanced => Math.Max(1, (processors - 1) / 2),
            _ => Math.Max(1, processors - 1),
        };

        var lines = chosenLinesPerPart;
        var cutSmaller = "";
        if (byMemory < 1)
        {
            // Not even one part of the chosen size fits in what is free: parts of a quarter the lines need about a quarter the memory.
            lines = Math.Max(LinesPerPartRange.Least, chosenLinesPerPart / 4);
            cutSmaller = $"; cut into parts of about {lines:N0} lines rather than {chosenLinesPerPart:N0}, as only {freeMB:N0} MB of memory was free - " +
                         "a smaller part follows fewer of the calls between its methods";
        }

        var parts = Math.Clamp(Math.Min(Math.Max(byMemory, 1), byProcessors), PartsAtOnceRange.Least, PartsAtOnceRange.Most);
        var limitedBy = byMemory < byProcessors ? $"what {freeMB:N0} MB of free memory holds" : profile switch
        {
            ResourceProfile.Eco => "one at a time",
            ResourceProfile.Balanced => $"half of {processors} logical processors",
            _ => $"{processors} logical processors",
        };
        return new PartsPlan(parts, lines, $"{parts} {(parts == 1 ? "part" : "parts")} at once ({profile}: {limitedBy}){cutSmaller}");
    }

    private static int Within(int value, (int Least, int Most) range, int otherwise) => value >= range.Least && value <= range.Most ? value : otherwise;

    /// <summary>
    /// The largest file whose whole reading was measured to fit in half this computer's memory, in megabytes, at the memory
    /// its language takes for each byte - for Java 18 on a computer of 32 GB, 2 on one of 4 GB - at least 1, and never past what
    /// Axiom reads whole.
    /// </summary>
    private static int DefaultReadInPartsFromMB(int memoryPerByte)
    {
        var installed = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var fits = installed > 0 ? installed / 2 / memoryPerByte / (1024 * 1024) : 2;
        return (int)Math.Clamp(fits, ReadInPartsFromRange.Least, ReadInPartsFromRange.Most);
    }

    /// <summary>The parts at once the Custom profile starts from: what Automatic would choose with all this computer's memory free.</summary>
    private static int DefaultPartsAtOnce()
    {
        var installed = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return Plan(ResourceProfile.Automatic, 1, DefaultLinesPerPart, new MemoryNow(installed, installed), Environment.ProcessorCount, PartsCost.OfJava).PartsAtOnce;
    }

    /// <summary>2048 MB, or half this computer's memory when that is less: a 2010 laptop with 2 GB is not asked for all of it.</summary>
    private static int DefaultMemoryMB()
    {
        var installed = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var half = installed > 0 ? installed / 2 / (1024 * 1024) : 2048;
        return (int)Math.Clamp(half, MemoryRange.Least, 2048);
    }
}
