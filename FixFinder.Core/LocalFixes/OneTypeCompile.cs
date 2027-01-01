using System.Collections.Concurrent;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// Whether a copy of a large Java file with one change in it compiles, shown without compiling the whole copy: the file as
/// it is, compiled once, gives every type's class files; then only the top-level type the change is in is compiled
/// against those - the rest of the file left as blank lines - before and after the change.
/// </summary>
/// <remarks>
/// That stands for compiling the whole copy only when all of these hold, and otherwise the whole copy is compiled, as
/// for any other file:
/// <list type="bullet">
/// <item>the file as it is compiles with no error, with the arguments a copy is compiled with;</item>
/// <item>the type compiled alone, before the change, gives class files the same, byte for byte, as compiling the whole
/// file did - so the type was cut out where the compiler reads it to begin and end;</item>
/// <item>the type compiled alone with the change compiles with no error;</item>
/// <item>and what the type shows other types - its member classes, and the names, types, flags, generic signatures,
/// declared exceptions and constant values of everything not private to it - is the same after the change as before.</item>
/// </list>
/// The other types then compile against the changed type as they did against the type as it was, which they did with no
/// error; and the changed type compiles against the others' class files as it would against their source, which declares
/// the same. A file with a Unicode escape, a processor, a module or -Werror is compiled whole: each could make the type
/// read differently alone. Only a copy that compiles is decided this way; one that does not is compiled whole, so the
/// errors reported are the compiler's own for the whole copy.
/// </remarks>
internal static class OneTypeCompile
{
    /// <summary>
    /// A file as it is, compiled once: the copy compiled and the arguments it was compiled with, where its class files are,
    /// and the lines each of its top-level types is on.
    /// </summary>
    private sealed record Compiled(
        string Folder, string Copy, IReadOnlyList<string> Arguments, string ClassFiles, System.Text.Encoding Encoding, JavaCompileServer Server,
        int HeaderEnd, IReadOnlyList<TypeLines> Types)
    {
        /// <summary>What each top-level type showed compiled alone before any change, by the number of its first line.</summary>
        public ConcurrentDictionary<int, Lazy<Task<IReadOnlyDictionary<string, string>?>>> ShownAlone { get; } = new();
    }

    /// <summary>The lines a top-level type is read from: from the line after the type before it ends, or after the package and imports, to the line its closing brace is on.</summary>
    internal sealed record TypeLines(int FirstLine, int LastLine);

    /// <summary>
    /// A file compiled as it is, or why it was not: null when it cannot be used, with <paramref name="AskAgain"/> when that
    /// is only for now - before javac kept running has agreed with javac run on its own often enough to be trusted.
    /// </summary>
    private sealed record WholeCompile(Compiled? Compiled, bool AskAgain);

    /// <summary>The files compiled as they are, by path, with the size and time last written each had.</summary>
    private static readonly ConcurrentDictionary<string, (long Length, DateTime Written, Lazy<Task<WholeCompile>> Compile)> CompiledFiles =
        new(StringComparer.Ordinal);

    private const int MostFilesKept = 4;

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// True when a copy of the file with these lines in place of its own is shown to compile with no error; false when it
    /// could not be shown this way - the copy should be compiled whole. The file as it is is compiled the first time it is
    /// asked about once javac kept running is trusted - until then the answer is at once to compile the copy whole, as
    /// those compiles are what earn the trust - and a copy asked about while that compile goes on waits for it: compiling
    /// the copy whole would take as long, on the same compiler, and slow the compile every later copy needs. Measured on
    /// the 1,500,000-line benchmark on 2026-12-27: without waiting, 12 of its 75 changes were compiled whole, in three
    /// rounds of 15 to 27 seconds, and the check took 83.8 and 83.6 seconds; waiting, 4 were - those that earn the trust -
    /// and it took 70.4 and 70.2, with the same 661 findings, every field the same.
    /// </summary>
    public static async Task<bool> CompilesAsync(SourceFile original, IReadOnlyList<string> changed, CancellationToken cancellationToken)
    {
        if (!Path.GetExtension(original.Path).Equals(".java", StringComparison.OrdinalIgnoreCase)) return false;

        if (CompiledFor(original) is not { } whole) return false;
        if ((await whole.WaitAsync(cancellationToken)).Compiled is not { } compiled) return false;

        if (ChangedLines(original.Lines, changed) is not var (firstChanged, lastChanged)) return false;

        var typeIndex = -1;
        for (var index = 0; index < compiled.Types.Count; index++)
        {
            var type = compiled.Types[index];
            if (firstChanged >= type.FirstLine && firstChanged <= type.LastLine && lastChanged <= type.LastLine) typeIndex = index;
        }

        if (typeIndex < 0) return false;

        var lines = compiled.Types[typeIndex];

        // Every change to the type waits for this one compile, so it belongs to none of them: stopped with the one that asked
        // first, it would stop the others with it, and every later change to the type for as long as the file is kept.
        var before = await compiled.ShownAlone.GetOrAdd(lines.FirstLine,
            _ => new Lazy<Task<IReadOnlyDictionary<string, string>?>>(() => ShownBeforeAsync(compiled, original, lines, CancellationToken.None))).Value.WaitAsync(cancellationToken);
        if (before is null) return false;

        var linesAdded = changed.Count - original.Lines.Count;
        var after = await CompileAloneAsync(compiled, original, changed, lines.FirstLine, lines.LastLine + linesAdded, sameAs: null, cancellationToken);

        return after is not null && after.Count == before.Count &&
               after.All(type => before.TryGetValue(type.Key, out var shownBefore) && shownBefore == type.Value);
    }

    /// <summary>The first and last line of the file the change replaces, counted from 1; for lines only added, the last is the one before the first.</summary>
    internal static (int First, int Last)? ChangedLines(IReadOnlyList<string> original, IReadOnlyList<string> changed)
    {
        var sameAtStart = 0;
        while (sameAtStart < original.Count && sameAtStart < changed.Count && string.Equals(original[sameAtStart], changed[sameAtStart], StringComparison.Ordinal))
            sameAtStart++;

        if (sameAtStart == original.Count && sameAtStart == changed.Count) return null;

        var sameAtEnd = 0;
        while (sameAtEnd < original.Count - sameAtStart && sameAtEnd < changed.Count - sameAtStart &&
               string.Equals(original[original.Count - 1 - sameAtEnd], changed[changed.Count - 1 - sameAtEnd], StringComparison.Ordinal))
            sameAtEnd++;

        return (sameAtStart + 1, original.Count - sameAtEnd);
    }

    private static Task<WholeCompile>? CompiledFor(SourceFile original)
    {
        FileInfo stamp;
        try
        {
            stamp = new FileInfo(original.Path);
            if (!stamp.Exists) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var (length, written) = (stamp.Length, stamp.LastWriteTimeUtc);
        if (CompiledFiles.TryGetValue(original.Path, out var known) && known.Length == length && known.Written == written && !AskedTooSoon(known.Compile))
            return known.Compile.Value;

        var compiling = new Lazy<Task<WholeCompile>>(() => Task.Run(() => CompileWholeAsync(original)));
        if (CompiledFiles.Count >= MostFilesKept)
        {
            foreach (var path in CompiledFiles.Keys) LetGo(path);
        }

        var entry = CompiledFiles.AddOrUpdate(original.Path, (length, written, compiling), (path, replaced) =>
        {
            if (replaced.Length == length && replaced.Written == written && !AskedTooSoon(replaced.Compile)) return replaced;
            ForgetFolder(replaced.Compile);
            return (length, written, compiling);
        });

        return entry.Compile.Value;
    }

    private static bool AskedTooSoon(Lazy<Task<WholeCompile>> compile) =>
        compile.IsValueCreated && compile.Value.IsCompletedSuccessfully && compile.Value.Result.AskAgain;

    private static void LetGo(string path)
    {
        if (CompiledFiles.TryRemove(path, out var removed)) ForgetFolder(removed.Compile);
    }

    private static void ForgetFolder(Lazy<Task<WholeCompile>> compile)
    {
        if (!compile.IsValueCreated) return;

        _ = compile.Value.ContinueWith(task =>
        {
            if (task.IsCompletedSuccessfully && task.Result.Compiled is { } done) AxiomsTempFolders.LetGo(done.Folder);
        }, TaskScheduler.Default);
    }

    /// <summary>The file as it is, compiled whole as a copy is, and its top-level types found; null when it does not compile with no error or cannot be split by type.</summary>
    private static async Task<WholeCompile> CompileWholeAsync(SourceFile original)
    {
        var cannot = new WholeCompile(null, AskAgain: false);

        if (JavaSetup.For(original.Path).Setup is not { } setup || JavaCompileServer.For(setup.Jdk.Javac) is not { } server) return cannot;
        if (!server.Trust.Trusted) return new WholeCompile(null, AskAgain: !server.Trust.Refused);

        if (TypesOf(original.Lines) is not var (headerEnd, types) || types.Count < 2) return cannot;

        var folder = Path.Combine(CompileCheck.Root, "one-type-" + Guid.NewGuid().ToString("N")[..12]);
        var kept = false;

        try
        {
            Directory.CreateDirectory(folder);

            var copy = Path.Combine(folder, Path.GetFileName(original.Path));
            await File.WriteAllBytesAsync(copy, original.Render(original.Lines));

            if (CompileCheck.SpecFor(copy, original.Path, folder, null) is not { } javac || javac.ExecutablePath != setup.Jdk.Javac) return cannot;

            var arguments = CompileCheck.JavacArguments(copy, original.Path, folder);
            if (!Supported(arguments, copy)) return cannot;

            if (await server.CompileAsync(arguments, Timeout, CancellationToken.None) is not { } reply || !Clean(reply, javac.OutputEncoding)) return cannot;

            kept = true;
            AxiomsTempFolders.Hold(folder);
            return new WholeCompile(new Compiled(folder, copy, arguments, Path.Combine(folder, "out"), javac.OutputEncoding, server, headerEnd, types), AskAgain: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return cannot;
        }
        finally
        {
            if (!kept) DeleteFolder(folder);
        }
    }

    /// <summary>What the type showed compiled alone before the change, when its class files are the same as the whole file's.</summary>
    private static Task<IReadOnlyDictionary<string, string>?> ShownBeforeAsync(Compiled compiled, SourceFile original, TypeLines lines, CancellationToken cancellationToken) =>
        CompileAloneAsync(compiled, original, original.Lines, lines.FirstLine, lines.LastLine, sameAs: compiled.ClassFiles, cancellationToken);

    /// <summary>
    /// Compiles the package and imports and the lines of one type, every other line left blank, against the whole file's
    /// class files; and gives back what each class it made that another type could name shows, by name - or null when it
    /// did not compile with no error, held something not compared, or (with <paramref name="sameAs"/>) made a class file
    /// different from the one there.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>?> CompileAloneAsync(
        Compiled compiled, SourceFile original, IReadOnlyList<string> lines, int firstLine, int lastLine, string? sameAs,
        CancellationToken cancellationToken)
    {
        var folder = Path.Combine(CompileCheck.Root, "one-type-" + Guid.NewGuid().ToString("N")[..12]);

        try
        {
            Directory.CreateDirectory(folder);

            var alone = new string[lines.Count];
            for (var index = 0; index < lines.Count; index++)
            {
                var lineNumber = index + 1;
                alone[index] = lineNumber <= compiled.HeaderEnd || (lineNumber >= firstLine && lineNumber <= lastLine) ? lines[index] : "";
            }

            var copy = Path.Combine(folder, Path.GetFileName(original.Path));
            await File.WriteAllBytesAsync(copy, original.Render(alone), cancellationToken);

            var noSources = Path.Combine(folder, "no-sources");
            Directory.CreateDirectory(noSources);

            // The arguments the whole file was compiled with, for this copy and its own folder of class files.
            var made = Path.Combine(folder, "out");
            var copyArguments = compiled.Arguments.Select(argument => argument == compiled.Copy ? copy : argument == compiled.ClassFiles ? made : argument).ToList();

            if (AloneArguments(copyArguments, copy, compiled.ClassFiles, noSources) is not { } arguments) return null;
            if (await compiled.Server.CompileAsync(arguments, Timeout, cancellationToken) is not { } reply || !Clean(reply, compiled.Encoding)) return null;

            var shown = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var classFile in Directory.EnumerateFiles(made, "*.class", SearchOption.AllDirectories))
            {
                var bytes = await File.ReadAllBytesAsync(classFile, cancellationToken);

                if (sameAs is not null)
                {
                    var wholeFiles = Path.Combine(sameAs, Path.GetRelativePath(made, classFile));
                    if (!File.Exists(wholeFiles)) return null;
                    var wholeBytes = await File.ReadAllBytesAsync(wholeFiles, cancellationToken);
                    if (!bytes.AsSpan().SequenceEqual(wholeBytes)) return null;
                }

                if (JavaClassFile.From(bytes) is not { } read) return null;
                if (read.Unnameable) continue;
                if (read.Shown is null) return null;

                shown[read.Name] = read.Shown;
            }

            return shown.Count > 0 ? shown : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    /// <summary>
    /// The arguments a copy is compiled with, for one type alone: no source path but an empty folder, so no other file's
    /// source is read; the whole file's class files first on the class path; and no class file made for anything else.
    /// </summary>
    internal static IReadOnlyList<string>? AloneArguments(IReadOnlyList<string> arguments, string copy, string classFiles, string noSources)
    {
        if (!Supported(arguments, copy)) return null;

        var alone = new List<string>();
        var classPathGiven = false;

        for (var index = 0; index < arguments.Count - 1; index++)
        {
            var argument = arguments[index];

            if (argument is "-sourcepath" or "--source-path")
            {
                alone.AddRange(["-sourcepath", noSources]);
                index++;
            }
            else if (argument is "-cp" or "-classpath" or "--class-path")
            {
                alone.AddRange(["-cp", classFiles + Path.PathSeparator + arguments[index + 1]]);
                classPathGiven = true;
                index++;
            }
            else
            {
                alone.Add(argument);
            }
        }

        if (!classPathGiven) alone.AddRange(["-cp", classFiles]);
        if (!alone.Contains("-sourcepath")) alone.AddRange(["-sourcepath", noSources]);

        alone.AddRange(["-implicit:none", copy]);
        return alone;
    }

    /// <summary>Whether a copy compiled with these arguments can be compiled a type at a time: the copy alone, with no processor, module or warnings made errors.</summary>
    private static bool Supported(IReadOnlyList<string> arguments, string copy) =>
        arguments.Count > 0 && arguments[^1] == copy &&
        !arguments.Any(argument => argument.StartsWith("-processor", StringComparison.Ordinal) ||
                                   argument is "--processor-path" or "--module-path" or "-p" or "--patch-module" or "-Werror" or "--add-modules");

    private static bool Clean(JavaCompileServer.Reply reply, System.Text.Encoding encoding) =>
        reply.ExitCode == 0 && CompileCheck.ErrorsIn(new ParserRegistry(), JavaCompileServer.Lines(reply.Output, encoding)).Count == 0;

    /// <summary>
    /// The last line of the package and imports, and the lines of each top-level type, found from the code with its
    /// comments and quoted text blanked: a type runs from the line after the one before it ends to the line its closing
    /// brace is on. Null when the file holds a Unicode escape, which the compiler reads before anything else, or a type
    /// that does not begin and end on lines of its own.
    /// </summary>
    internal static (int HeaderEnd, IReadOnlyList<TypeLines> Types)? TypesOf(IReadOnlyList<string> lines)
    {
        if (lines.Any(line => line.Contains("\\u", StringComparison.Ordinal))) return null;

        var masked = JavaFeaturesUsed.Masked(string.Join("\n", lines)).Split('\n');
        if (masked.Length != lines.Count) return null;

        var types = new List<TypeLines>();
        var depth = 0;
        var headerEnd = 0;
        var headerEndColumn = -1;
        var typeStartsAfter = -1;

        for (var index = 0; index < masked.Length; index++)
        {
            var line = masked[index];
            var lineNumber = index + 1;

            for (var at = 0; at < line.Length; at++)
            {
                switch (line[at])
                {
                    case ';' when depth == 0 && types.Count == 0 && typeStartsAfter < 0:
                        headerEnd = lineNumber;
                        headerEndColumn = at;
                        break;
                    case '{':
                        if (depth == 0)
                        {
                            // The package and imports end on a line of their own, so the lines kept with every type hold nothing of the first.
                            if (types.Count == 0 && headerEnd > 0 && masked[headerEnd - 1][(headerEndColumn + 1)..].Trim().Length > 0) return null;
                            typeStartsAfter = types.Count == 0 ? headerEnd : types[^1].LastLine;
                        }
                        depth++;
                        break;
                    case '}':
                        depth--;
                        if (depth < 0) return null;
                        if (depth == 0)
                        {
                            if (line[(at + 1)..].Trim().Length > 0) return null;
                            types.Add(new TypeLines(typeStartsAfter + 1, lineNumber));
                            typeStartsAfter = -1;
                        }
                        break;
                }
            }
        }

        return depth == 0 && typeStartsAfter < 0 ? (headerEnd, types) : null;
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
