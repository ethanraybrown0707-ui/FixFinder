namespace FixFinder.Core.Analysis.Frontends;

/// <summary>Run with the program's own Python: parses each file with <c>ast</c> and writes the trees as JSON.</summary>
internal static class PythonAstScript
{
    public const string Source = """
        import ast
        import json
        import math
        import sys


        def dotnet_column(lines, number, offset):
            # ast counts a column in UTF-8 bytes and .NET in UTF-16 characters; the two differ as soon as a line holds
            # anything outside ASCII, and every quote of the code would then be cut in the wrong place.
            if 1 <= number <= len(lines):
                before = lines[number - 1][:offset].decode("utf-8", errors="replace")
                return len(before.encode("utf-16-le")) // 2
            return offset


        def convert(node, lines):
            if isinstance(node, ast.AST):
                result = {"_": type(node).__name__}
                for field, value in ast.iter_fields(node):
                    result[field] = convert(value, lines)
                for position in ("lineno", "col_offset", "end_lineno", "end_col_offset"):
                    value = getattr(node, position, None)
                    if value is not None:
                        result[position] = value
                for line_field, column_field in (("lineno", "col_offset"), ("end_lineno", "end_col_offset")):
                    if line_field in result and column_field in result:
                        result[column_field] = dotnet_column(lines, result[line_field], result[column_field])
                return result
            if isinstance(node, list):
                return [convert(item, lines) for item in node]
            if node is None or isinstance(node, (bool, str)):
                return node
            if isinstance(node, int):
                return node if -2 ** 63 <= node < 2 ** 63 else {"_": "BigInt", "text": str(node)}
            if isinstance(node, float):
                return node if math.isfinite(node) else {"_": "SpecialFloat", "text": repr(node)}
            if isinstance(node, bytes):
                return {"_": "Bytes", "text": node.decode("latin-1")}
            if node is Ellipsis:
                return {"_": "Ellipsis"}
            return {"_": "Unknown", "text": repr(node)}


        # Up to this many characters of code, a file's tree is written as one text, which json's own C code makes in an eighth of
        # the time - 0.20 seconds rather than 1.63 for a 1 MB file, the same JSON; past it, piece by piece, never all held at once.
        WRITTEN_AT_ONCE = 8 * 1024 * 1024


        def write_entry(handle, entry, characters):
            # Without the spaces json puts after each comma and colon: the same JSON, 352 MB rather than 395 for a 1,000,000-line file.
            if characters <= WRITTEN_AT_ONCE:
                handle.write(json.dumps(entry, separators=(",", ":")))
            else:
                json.dump(entry, handle, separators=(",", ":"))


        def read(path, names_the_mistake):
            characters = 0
            try:
                with open(path, encoding="utf-8-sig") as handle:
                    source = handle.read()
                characters = len(source)
                tree = ast.parse(source, filename=path)
                lines = [line.encode("utf-8") for line in source.split("\n")]
                return {"path": path, "tree": convert(tree, lines)}, characters
            except SyntaxError as error:
                message = "%s: %s" % (type(error).__name__, error.msg) if names_the_mistake else error.msg
                return {"path": path, "problem": "line %s: %s" % (error.lineno, message)}, characters
            except (OSError, ValueError, RecursionError) as error:
                return {"path": path, "problem": str(error)}, characters


        def main():
            # The files come in a file of their own, one path to a line: a program's worth of paths can be longer than a
            # command line may be.
            output, listing = sys.argv[1], sys.argv[2]
            a_line_each = len(sys.argv) > 3 and sys.argv[3] == "a-line-each"
            with open(listing, encoding="utf-8") as handle:
                files = [line for line in handle.read().splitlines() if line]
            with open(output, "w", encoding="utf-8") as handle:
                if a_line_each:
                    for path in files:
                        write_entry(handle, *read(path, names_the_mistake=True))
                        handle.write("\n")
                    return
                handle.write('{"files":[')
                for number, path in enumerate(files):
                    if number:
                        handle.write(",")
                    write_entry(handle, *read(path, names_the_mistake=False))
                handle.write("]}")


        main()
        """;
}
