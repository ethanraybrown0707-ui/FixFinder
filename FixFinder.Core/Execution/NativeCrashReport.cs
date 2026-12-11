using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.Execution;

/// <summary>
/// Where a C or C++ program gcc built crashed without a word. Windows stops such a program - reading through a null pointer,
/// dividing a whole number by zero, running out of stack - and prints nothing, so Axiom builds a second copy of it with a
/// small crash report of its own (<see cref="ReporterSource"/>) and runs that once more. The report prints which exception
/// stopped the program and, for each call on the stack, where in the program it was; addr2line, from the same toolchain,
/// takes each of those to its function, file and line. It reports an abort the same way: a check of the C++ library's that
/// failed names only the line of the library's header it is on (<see cref="CppLibraryCheckParser"/>), and the calls say
/// which line of the program called it.
/// </summary>
/// <remarks>
/// <para>
/// The exceptions are named as AddressSanitizer names the same crashes - <c>access-violation</c>, <c>int-divide-by-zero</c>,
/// <c>stack-overflow</c> - so the fixes made for its reports apply to these too.
/// </para>
/// <para>
/// Each call is printed as its distance from where the program was loaded, so it means the same wherever Windows put the
/// program; added to the load address the program's file gives, it is the address addr2line knows it by.
/// </para>
/// <para>
/// Seen here with gcc 13.2 (MinGW-w64, Strawberry Perl's) and gcc 15.2 (MinGW-Builds), both 64-bit and built against the UCRT,
/// whose abort() raises SIGABRT and then ends the program with a fast fail. A C++ library built for msvcrt.dll - Git for
/// Windows' own, first on PATH in Git Bash - aborts through msvcrt instead, which the report does not hear. On a 32-bit build
/// the report names only the place an exception happened, and no calls for an abort; no 32-bit gcc was there to try it with.
/// </para>
/// </remarks>
public static partial class NativeCrashReport
{
    /// <summary>What every line the report prints starts with.</summary>
    public const string Marker = "Axiom crash report:";

    /// <summary>The name the report's source is written under, beside the copy of the program built with it.</summary>
    public const string ReporterFileName = "axiom_crash_report.c";

    /// <summary>An address below this is in the first page of memory, which no program is given: a null pointer's field lands there.</summary>
    private const ulong FirstPageEnds = 0x1000;

    /// <summary>The exception: <c>Axiom crash report: exception 0xC0000005 reading address 0000000000000004</c>.</summary>
    [GeneratedRegex(@"^Axiom crash report: exception 0x(?<code>[0-9A-Fa-f]{1,8})(?: (?<access>reading|writing|running) address (?:0x)?(?<address>[0-9A-Fa-f]+))?\s*$")]
    private static partial Regex ExceptionPattern();

    /// <summary>An abort - a check of the C++ library's that failed, or the program's own abort() - with no exception: <c>Axiom crash report: abort</c>.</summary>
    [GeneratedRegex(@"^Axiom crash report: abort\s*$")]
    private static partial Regex AbortPattern();

    /// <summary>What a program that ended in abort() with no message the report reads is said to have stopped with.</summary>
    public const string Abort = "abort";

    /// <summary>One call on the stack, as its distance from where the program was loaded: <c>Axiom crash report: frame 000000000000177C</c>.</summary>
    [GeneratedRegex(@"^Axiom crash report: frame (?:0x)?(?<offset>[0-9A-Fa-f]+)\s*$")]
    private static partial Regex FramePattern();

    /// <summary>
    /// What the report printed: the exception's code, how the address was used and which address, and the calls - or, for an
    /// abort, no code.
    /// </summary>
    public sealed record Report(uint Code, string? Access, ulong? Address, IReadOnlyList<(ulong Offset, string RawLine)> Calls, int FirstLineSequence, string RawText)
    {
        /// <summary>Whether the program ended in abort() rather than an exception.</summary>
        public bool Aborted { get; init; }
    }

    /// <summary>The names AddressSanitizer gives the crashes it shares with Windows, by Windows' code for each.</summary>
    private static readonly Dictionary<uint, string> SanitizerNames = new()
    {
        [0xC0000005] = "access-violation",
        [0xC0000094] = "int-divide-by-zero",
        [0xC00000FD] = "stack-overflow",
    };

    /// <summary>The report a run printed, or null when it printed none.</summary>
    public static Report? Read(IReadOnlyList<CapturedLine> lines)
    {
        // Every run's output is read for it, so a line is looked at closely only once it holds the report's first words.
        var exceptionIndex = -1;
        for (var index = 0; index < lines.Count && exceptionIndex < 0; index++)
            if (lines[index].Text.Contains(Marker, StringComparison.Ordinal) &&
                (ExceptionPattern().IsMatch(lines[index].Text.Trim()) || AbortPattern().IsMatch(lines[index].Text.Trim()))) exceptionIndex = index;
        if (exceptionIndex < 0) return null;

        var exception = ExceptionPattern().Match(lines[exceptionIndex].Text.Trim());
        var reportLines = new List<string> { lines[exceptionIndex].Text.Trim() };
        var calls = new List<(ulong Offset, string RawLine)>();

        // The report's lines all go to the error stream, but what the program printed to its output can arrive between them.
        for (var index = exceptionIndex + 1; index < lines.Count; index++)
        {
            if (!lines[index].Text.Contains(Marker, StringComparison.Ordinal) || FramePattern().Match(lines[index].Text.Trim()) is not { Success: true } frame) continue;

            calls.Add((ulong.Parse(frame.Groups["offset"].Value, NumberStyles.HexNumber), lines[index].Text.Trim()));
            reportLines.Add(lines[index].Text.Trim());
        }

        if (!exception.Success)
            return new Report(0, null, null, calls, lines[exceptionIndex].Sequence, string.Join(Environment.NewLine, reportLines)) { Aborted = true };

        return new Report(
            uint.Parse(exception.Groups["code"].Value, NumberStyles.HexNumber),
            exception.Groups["access"].Success ? exception.Groups["access"].Value : null,
            exception.Groups["address"].Success ? ulong.Parse(exception.Groups["address"].Value, NumberStyles.HexNumber) : null,
            calls,
            lines[exceptionIndex].Sequence,
            string.Join(Environment.NewLine, reportLines));
    }

    /// <summary>The addr2line that reads the report's places back to lines: the one beside the gcc or g++ that built the copy.</summary>
    public static string? Addr2Line() =>
        ProgramAddresses.Addr2LineBeside(Toolchains.FindGnu(cpp: false)?.Program ?? Toolchains.FindGnu(cpp: true)?.Program);

    /// <summary>
    /// The crash the report a run printed describes, with the calls that led there that addr2line takes to a line of a file
    /// that is here, innermost first - null when the run printed no report. An abort is the check of the C++ library's the
    /// run printed before it, when it printed one, else abort.
    /// </summary>
    public static ParsedError? Located(IReadOnlyList<CapturedLine> lines, TargetSpec run)
    {
        if (Read(lines) is not { } report) return null;

        if (report.Aborted)
        {
            // What was printed before the abort says why: a check of the C++ library's, or an assert of the program's own.
            IReadOnlyList<CapturedLine> before = [.. lines.Where(line => line.Sequence < report.FirstLineSequence)];
            var check = CppLibraryCheckParser.LastIn(before);
            var asserted = check is null ? new CAssertParser().Parse(before) : null;

            return new ParsedError
            {
                LanguageId = "gcc",
                Confidence = 90,
                RawText = (check?.Check.RawLine ?? asserted?.RawText) is { } said ? said + Environment.NewLine + report.RawText : report.RawText,
                FirstLineSequence = check?.Line.Sequence ?? asserted?.FirstLineSequence ?? report.FirstLineSequence,
                ExceptionType = check is not null ? CppLibraryCheckParser.LibraryCheck : asserted?.ExceptionType ?? Abort,
                Message = check?.Check.Message ?? asserted?.Message ?? "abort() ended the program",
                Frames = Frames(report, run),
            };
        }

        return new ParsedError
        {
            LanguageId = "gcc",
            Confidence = 90,
            RawText = report.RawText,
            FirstLineSequence = report.FirstLineSequence,
            ExceptionType = SanitizerNames.GetValueOrDefault(report.Code) ?? $"exception 0x{report.Code:X8}",
            Message = MessageOf(report),
            Frames = Frames(report, run),
        };
    }

    /// <summary>
    /// What stopped the program, as Windows names it, with the address for an access violation:
    /// <c>access violation (0xC0000005) reading address 0x4 (a null pointer)</c>.
    /// </summary>
    public static string MessageOf(Report report)
    {
        if (report.Aborted) return "abort() ended the program";

        var meaning = RunClassifier.MeaningOf(unchecked((int)report.Code)) ?? $"exception 0x{report.Code:X8}";
        if (report is not { Access: { } access, Address: { } address }) return meaning;

        return $"{meaning} {access} address 0x{address:x}{(address < FirstPageEnds ? " (a null pointer)" : "")}";
    }

    /// <summary>The calls addr2line places at a line of a file that is here, innermost first, each once where a call repeats itself.</summary>
    private static IReadOnlyList<ErrorFrame> Frames(Report report, TargetSpec run)
    {
        if (report.Calls.Count == 0 || ProgramAddresses.ImageOf(run.ExecutablePath) is not { } image) return [];
        if (Addr2Line() is not { } addr2line) return [];

        // A call that calls itself until the stack runs out is listed as many times as the report had room for: once is enough.
        var calls = report.Calls.Where((call, index) => index == 0 || call.Offset != report.Calls[index - 1].Offset).ToList();

        var places = ProgramAddresses.PlacesOf(addr2line, run.ExecutablePath, calls.Select(call => image.Base + call.Offset).ToList());
        if (places is null) return [];

        var frames = new List<ErrorFrame>();
        for (var index = 0; index < calls.Count; index++)
        {
            if (places[index] is not { } place || place.Line <= 0) continue;

            var file = Path.GetFullPath(Path.IsPathRooted(place.File) ? place.File : Path.Combine(run.WorkingDirectory, place.File));
            if (!File.Exists(file)) continue;

            frames.Add(new ErrorFrame { Order = frames.Count, Symbol = place.Function, File = file, Line = place.Line, RawLine = calls[index].RawLine });
        }

        return frames;
    }

    /// <summary>
    /// The crash report, built into the second copy of the program from this source. It is C that also builds as C++, so it
    /// goes into a C++ program as it is; it runs before main, and when the program crashes, or aborts, it prints its report to
    /// the error stream and lets the program stop as it would have.
    /// </summary>
    public const string ReporterSource = """
        /* Written by Axiom, into the copy of the program it builds again to find where it crashed. When Windows stops the program
           for an exception nothing handled - reading through a null pointer, dividing a whole number by zero, running out of
           stack - this prints which exception it was, and where in the program each call on the stack was, as an offset from
           where the program was loaded. When the program aborts - a check of the C++ library's that failed, or its own
           abort() - it prints the calls that led there. The program then stops as it would have without it. */
        #include <windows.h>
        #include <signal.h>
        #include <stdio.h>

        static HMODULE axiom_program;
        static LPTOP_LEVEL_EXCEPTION_FILTER axiom_handler_before;

        /* One call on the stack, printed only when it is inside the program itself. */
        static void axiom_say_frame(ULONG_PTR address)
        {
            HMODULE holder = NULL;
            if (GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCSTR)address, &holder) &&
                holder == axiom_program)
            {
                fprintf(stderr, "Axiom crash report: frame %p\n", (void *)(address - (ULONG_PTR)axiom_program));
            }
        }

        #if defined(_WIN64)
        /* The calls on the stack, walked back from the place the context holds, the first `skipped` of them not printed. A caller
           is printed one byte before the place it goes on from, so the address falls inside its call. A call through a null
           function pointer stops at address 0, outside the program, so the walk goes on from there to the caller. */
        static void axiom_say_calls(CONTEXT context, int skipped)
        {
            int depth;
            for (depth = 0; depth < 64 + skipped && (context.Rip != 0 || depth == 0); depth++)
            {
                DWORD64 image_base = 0;
                PRUNTIME_FUNCTION function;

                if (depth >= skipped) axiom_say_frame((ULONG_PTR)(depth == 0 ? context.Rip : context.Rip - 1));

                function = RtlLookupFunctionEntry(context.Rip, &image_base, NULL);
                if (function == NULL)
                {
                    context.Rip = *(DWORD64 *)context.Rsp;
                    context.Rsp += 8;
                }
                else
                {
                    PVOID handler_data = NULL;
                    DWORD64 establisher_frame = 0;
                    RtlVirtualUnwind(UNW_FLAG_NHANDLER, image_base, context.Rip, function, &context, &handler_data, &establisher_frame, NULL);
                }
            }
        }
        #endif

        static LONG WINAPI axiom_report(EXCEPTION_POINTERS *exception)
        {
            EXCEPTION_RECORD *record = exception->ExceptionRecord;

            fprintf(stderr, "Axiom crash report: exception 0x%08lX", (unsigned long)record->ExceptionCode);
            if (record->ExceptionCode == EXCEPTION_ACCESS_VIOLATION && record->NumberParameters >= 2)
            {
                const char *access = record->ExceptionInformation[0] == 0 ? "reading" : record->ExceptionInformation[0] == 8 ? "running" : "writing";
                fprintf(stderr, " %s address %p", access, (void *)record->ExceptionInformation[1]);
            }
            fprintf(stderr, "\n");

        #if defined(_WIN64)
            axiom_say_calls(*exception->ContextRecord, 0);
        #else
            axiom_say_frame((ULONG_PTR)record->ExceptionAddress);
        #endif

            fflush(stderr);
            return axiom_handler_before != NULL ? axiom_handler_before(exception) : EXCEPTION_CONTINUE_SEARCH;
        }

        /* abort() raises SIGABRT before it ends the program, and no exception: the calls are walked from here, past this
           function itself, and abort then goes on as it would have. */
        static void axiom_report_abort(int signal_number)
        {
        #if defined(_WIN64)
            CONTEXT context;
        #endif

            (void)signal_number;
            fprintf(stderr, "Axiom crash report: abort\n");

        #if defined(_WIN64)
            RtlCaptureContext(&context);
            axiom_say_calls(context, 1);
        #endif

            fflush(stderr);
        }

        static void axiom_install(void) __attribute__((constructor));

        /* Run before main. The room kept back on the stack is what this has to print with when the program runs out of stack. */
        static void axiom_install(void)
        {
            ULONG room_kept_for_the_report = 64 * 1024;

            axiom_program = GetModuleHandleA(NULL);
            SetThreadStackGuarantee(&room_kept_for_the_report);
            axiom_handler_before = SetUnhandledExceptionFilter(axiom_report);
            signal(SIGABRT, axiom_report_abort);
        }

        """;
}
