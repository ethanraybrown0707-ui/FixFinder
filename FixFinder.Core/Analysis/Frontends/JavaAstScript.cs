namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Compiled once and run with the program's own JDK: parses each file with javac's public tree API and writes the trees
/// as JSON. Every getter of a com.sun.source.tree interface becomes a field, so the dump follows javac exactly - except a
/// node's place, written as one <c>"at":[line,column,endLine,endColumn]</c> rather than four named fields, as the four
/// names were 12.8 MB of the 32 MB a 28,604-line part of a large file was written as. Each file's tree is written on a
/// line of its own as it is parsed, never held whole first, so a file can be read one tree at a time; and the lines are
/// written to a file of their own, moved to the name asked for only once every file is written, so a reader that ran out
/// of memory part-way leaves no half-written file behind.
/// </summary>
internal static class JavaAstScript
{
    public const string ClassName = "FixFinderAst";

    public const string Source = """
        import com.sun.source.tree.*;
        import com.sun.source.util.*;
        import java.io.*;
        import java.lang.reflect.Method;
        import java.nio.charset.StandardCharsets;
        import java.nio.file.*;
        import java.util.*;
        import javax.lang.model.element.Name;
        import javax.tools.*;

        public class FixFinderAst {
            private final CompilationUnitTree unit;
            private final SourcePositions positions;
            private final Writer json;

            private FixFinderAst(CompilationUnitTree unit, SourcePositions positions, Writer json) {
                this.unit = unit;
                this.positions = positions;
                this.json = json;
            }

            public static void main(String[] args) throws Exception {
                // The files come in a file of their own, one path to a line: a program's worth of paths can be longer than a
                // command line may be.
                List<String> files = new ArrayList<>();
                for (String line : Files.readAllLines(Paths.get(args[1]), StandardCharsets.UTF_8))
                    if (!line.isEmpty()) files.add(line);

                // javac's own options for the program, one to a line - --enable-preview, for a program built with its preview
                // features - so its code is read as the program's build reads it.
                List<String> options = new ArrayList<>(List.of("-proc:none"));
                if (args.length > 2)
                    for (String line : Files.readAllLines(Paths.get(args[2]), StandardCharsets.UTF_8))
                        if (!line.isEmpty()) options.add(line);

                JavaCompiler compiler = ToolProvider.getSystemJavaCompiler();
                StandardJavaFileManager fileManager = compiler.getStandardFileManager(null, null, StandardCharsets.UTF_8);
                Path finished = Paths.get(args[0]);
                Path beingWritten = Paths.get(args[0] + ".partial");

                try (Writer json = new BufferedWriter(new OutputStreamWriter(Files.newOutputStream(beingWritten), StandardCharsets.UTF_8), 1 << 20)) {
                for (int i = 0; i < files.size(); i++) {
                    json.write("{\"path\":");
                    json.write(quote(files.get(i)));

                    DiagnosticCollector<JavaFileObject> diagnostics = new DiagnosticCollector<>();
                    JavacTask task = (JavacTask) compiler.getTask(null, fileManager, diagnostics, options, null,
                        fileManager.getJavaFileObjects(files.get(i)));
                    Iterable<? extends CompilationUnitTree> units = task.parse();

                    List<String> problems = new ArrayList<>();
                    for (Diagnostic<? extends JavaFileObject> diagnostic : diagnostics.getDiagnostics())
                        if (diagnostic.getKind() == Diagnostic.Kind.ERROR)
                            problems.add("line " + diagnostic.getLineNumber() + ": " + diagnostic.getMessage(Locale.ENGLISH));

                    if (!problems.isEmpty()) {
                        json.write(",\"problem\":");
                        json.write(quote(String.join("; ", problems)));
                    } else {
                        for (CompilationUnitTree unit : units) {
                            json.write(",\"tree\":");
                            new FixFinderAst(unit, Trees.instance(task).getSourcePositions(), json).write(unit);
                        }
                    }
                    // A newline only ever ends a file's line: quote writes each one inside a name or text escaped.
                    json.write("}\n");
                }
                }

                Files.move(beingWritten, finished, StandardCopyOption.REPLACE_EXISTING);
            }

            private void write(Object value) throws IOException {
                if (value == null) { json.write("null"); return; }
                if (value instanceof Tree tree) { writeTree(tree); return; }
                if (value instanceof Collection<?> items) {
                    json.write('[');
                    boolean first = true;
                    for (Object item : items) {
                        if (!first) json.write(',');
                        first = false;
                        write(item);
                    }
                    json.write(']');
                    return;
                }
                if (value instanceof Boolean || value instanceof Integer || value instanceof Long) { json.write(value.toString()); return; }
                if (value instanceof Float || value instanceof Double) {
                    double number = ((Number) value).doubleValue();
                    json.write(Double.isFinite(number) ? Double.toString(number) : quote(value.toString()));
                    return;
                }
                if (value instanceof Character character) { json.write("{\"char\":" + (int) character.charValue() + "}"); return; }
                if (value instanceof Name || value instanceof String || value instanceof Enum<?>) { json.write(quote(value.toString())); return; }
                json.write(quote(value.toString()));
            }

            private void writeTree(Tree tree) throws IOException {
                json.write("{\"kind\":");
                json.write(quote(tree.getKind().name()));

                // Where it is: line and column of its start, then of its end, 0 for either javac does not know.
                long start = positions.getStartPosition(unit, tree);
                long end = positions.getEndPosition(unit, tree);
                LineMap lines = unit.getLineMap();
                json.write(",\"at\":[");
                json.write(start >= 0 ? lines.getLineNumber(start) + "," + (lines.getColumnNumber(start) - 1) : "0,0");
                json.write(',');
                json.write(end >= 0 ? lines.getLineNumber(end) + "," + (lines.getColumnNumber(end) - 1) : "0,0");
                json.write(']');

                Set<String> seen = new HashSet<>();
                for (Class<?> type : interfacesOf(tree.getClass())) {
                    if (!type.getPackageName().equals("com.sun.source.tree")) continue;
                    for (Method method : type.getMethods()) {
                        if (method.getParameterCount() != 0 || method.getDeclaringClass() == Object.class) continue;
                        String name = method.getName();
                        if (name.equals("getKind") || name.equals("accept") || name.equals("getLineMap") || name.equals("getSourceFile")
                            || name.equals("getDocComments") || name.equals("getPackage")) continue;
                        String field = name.startsWith("get") ? name.substring(3) : name.startsWith("is") ? name.substring(2) : null;
                        if (field == null || field.isEmpty() || !seen.add(field)) continue;
                        field = Character.toLowerCase(field.charAt(0)) + field.substring(1);

                        Object value;
                        try { value = method.invoke(tree); } catch (Exception ignored) { continue; }
                        json.write(',');
                        json.write(quote(field));
                        json.write(':');
                        write(value);
                    }
                }

                json.write('}');
            }

            private static List<Class<?>> interfacesOf(Class<?> type) {
                List<Class<?>> found = new ArrayList<>();
                Deque<Class<?>> pending = new ArrayDeque<>();
                for (Class<?> c = type; c != null; c = c.getSuperclass()) pending.addAll(Arrays.asList(c.getInterfaces()));
                while (!pending.isEmpty()) {
                    Class<?> next = pending.pop();
                    if (found.contains(next)) continue;
                    found.add(next);
                    pending.addAll(Arrays.asList(next.getInterfaces()));
                }
                return found;
            }

            private static String quote(String text) {
                StringBuilder quoted = new StringBuilder("\"");
                for (char c : text.toCharArray()) {
                    switch (c) {
                        case '"' -> quoted.append("\\\"");
                        case '\\' -> quoted.append("\\\\");
                        case '\n' -> quoted.append("\\n");
                        case '\r' -> quoted.append("\\r");
                        case '\t' -> quoted.append("\\t");
                        default -> {
                            if (c < 0x20) quoted.append(String.format("\\u%04x", (int) c)); else quoted.append(c);
                        }
                    }
                }
                return quoted.append('"').toString();
            }
        }
        """;
}
