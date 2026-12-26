using System.Text;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// What a compiled Java class shows the types compiled with it, read from its .class file: its name, what it extends and
/// implements, its member classes, and the fields and methods another class could use - their names, types, flags,
/// generic signatures, declared exceptions and constant values. Two compiles of one type can then be compared for whether
/// anything another type depends on has changed; what a method does, and what is private to the class, is left out.
/// </summary>
internal static class JavaClassFile
{
    /// <summary>
    /// A class file as read: its binary name; whether no other type can name it - a local or anonymous class, or one the
    /// compiler made itself; and what other types can use of it, or null when it holds something not compared here, such
    /// as annotations, a record's components or a module, so that two of it cannot be said to show the same.
    /// </summary>
    internal sealed record Read(string Name, bool Unnameable, string? Shown);

    private const int AccessPrivate = 0x0002;
    private const int AccessSynthetic = 0x1000;

    /// <summary>The class file read, or null when the bytes are not a class file this can read.</summary>
    public static Read? From(byte[] bytes)
    {
        try
        {
            return new Reader(bytes).ReadClass();
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or InvalidDataException)
        {
            return null;
        }
    }

    private sealed class Reader(byte[] bytes)
    {
        private int _at;
        private string[] _texts = [];
        private int[] _classNames = [];
        private string[] _constants = [];

        private int Byte() => bytes[_at++];

        private int Short()
        {
            var value = (bytes[_at] << 8) | bytes[_at + 1];
            _at += 2;
            return value;
        }

        private int Int()
        {
            var value = (bytes[_at] << 24) | (bytes[_at + 1] << 16) | (bytes[_at + 2] << 8) | bytes[_at + 3];
            _at += 4;
            return value;
        }

        private string Hex(int length)
        {
            var text = Convert.ToHexString(bytes, _at, length);
            _at += length;
            return text;
        }

        private string Text(int index) => _texts[index] ?? throw new InvalidDataException("not a text constant");

        private string ClassName(int index) => index == 0 ? "" : Text(_classNames[index]);

        public Read ReadClass()
        {
            if (Int() != unchecked((int)0xCAFEBABE)) throw new InvalidDataException("not a class file");

            var minor = Short();
            var major = Short();
            ReadConstants();

            var shown = new StringBuilder();
            var supported = true;

            var access = Short();
            var thisClass = Short();
            var name = ClassName(thisClass);
            var superClass = ClassName(Short());
            var unnameable = (access & AccessSynthetic) != 0;

            shown.Append($"class {name} version {major}.{minor} access {access:X4} extends {superClass}\n");
            var interfaceCount = Short();
            for (var each = 0; each < interfaceCount; each++) shown.Append($"implements {ClassName(Short())}\n");

            supported &= ReadMembers("field", shown);
            supported &= ReadMembers("method", shown);

            var attributeCount = Short();
            for (var each = 0; each < attributeCount; each++)
            {
                var attribute = Text(Short());
                var length = Int();
                var end = _at + length;

                switch (attribute)
                {
                    case "SourceFile" or "NestMembers" or "BootstrapMethods" or "SourceDebugExtension":
                        break;
                    case "Synthetic":
                        unnameable = true;
                        break;
                    case "EnclosingMethod":
                        unnameable = true;
                        break;
                    case "Signature":
                        shown.Append($"signature {Text(Short())}\n");
                        break;
                    case "Deprecated":
                        shown.Append("deprecated\n");
                        break;
                    case "NestHost":
                        shown.Append($"nest host {ClassName(Short())}\n");
                        break;
                    case "PermittedSubclasses":
                        var permittedCount = Short();
                        for (var permitted = 0; permitted < permittedCount; permitted++) shown.Append($"permits {ClassName(Short())}\n");
                        break;
                    case "InnerClasses":
                        var entryCount = Short();
                        for (var entry = 0; entry < entryCount; entry++)
                        {
                            var inner = Short();
                            var outer = Short();
                            var simpleName = Short();
                            var innerAccess = Short();

                            if (inner == thisClass)
                            {
                                if (outer == 0 || simpleName == 0) unnameable = true;
                                shown.Append($"member of {ClassName(outer)} access {innerAccess:X4}\n");
                            }
                            else if (outer == thisClass)
                            {
                                shown.Append($"member class {ClassName(inner)} named {(simpleName == 0 ? "" : Text(simpleName))} access {innerAccess:X4}\n");
                            }
                        }
                        break;
                    default:
                        supported = false;
                        break;
                }

                _at = end;
            }

            return new Read(name, unnameable, supported ? shown.ToString() : null);
        }

        private void ReadConstants()
        {
            var count = Short();
            _texts = new string[count];
            _classNames = new int[count];
            _constants = new string[count];

            for (var index = 1; index < count; index++)
            {
                var tag = Byte();
                switch (tag)
                {
                    case 1:
                        var length = Short();
                        _texts[index] = Encoding.Latin1.GetString(bytes, _at, length);
                        _at += length;
                        break;
                    case 3:
                        _constants[index] = "int " + Hex(4);
                        break;
                    case 4:
                        _constants[index] = "float " + Hex(4);
                        break;
                    case 5:
                        _constants[index] = "long " + Hex(8);
                        index++;
                        break;
                    case 6:
                        _constants[index] = "double " + Hex(8);
                        index++;
                        break;
                    case 7:
                        _classNames[index] = Short();
                        break;
                    case 8:
                        _constants[index] = "string #" + Short();
                        break;
                    case 9 or 10 or 11 or 12 or 17 or 18:
                        _at += 4;
                        break;
                    case 15:
                        _at += 3;
                        break;
                    case 16 or 19 or 20:
                        _at += 2;
                        break;
                    default:
                        throw new InvalidDataException($"constant tag {tag}");
                }
            }
        }

        private string ConstantValue(int index)
        {
            var constant = _constants[index] ?? throw new InvalidDataException("not a constant value");
            return constant.StartsWith("string #", StringComparison.Ordinal) ? "string " + Text(int.Parse(constant[8..])) : constant;
        }

        /// <summary>Reads the fields or the methods, noting each another class could use; false when one holds something not compared.</summary>
        private bool ReadMembers(string kind, StringBuilder shown)
        {
            var supported = true;
            var count = Short();

            for (var each = 0; each < count; each++)
            {
                var access = Short();
                var name = Text(Short());
                var descriptor = Text(Short());
                var attributeCount = Short();

                var usable = (access & (AccessPrivate | AccessSynthetic)) == 0;
                var member = new StringBuilder($"{kind} {name} {descriptor} access {access:X4}");

                for (var attributeIndex = 0; attributeIndex < attributeCount; attributeIndex++)
                {
                    var attribute = Text(Short());
                    var length = Int();
                    var end = _at + length;

                    if (usable)
                    {
                        switch (attribute)
                        {
                            case "Code" or "MethodParameters":
                                break;
                            case "Synthetic":
                                usable = false;
                                break;
                            case "ConstantValue":
                                member.Append($" value {ConstantValue(Short())}");
                                break;
                            case "Signature":
                                member.Append($" signature {Text(Short())}");
                                break;
                            case "Deprecated":
                                member.Append(" deprecated");
                                break;
                            case "Exceptions":
                                var thrownCount = Short();
                                for (var thrown = 0; thrown < thrownCount; thrown++) member.Append($" throws {ClassName(Short())}");
                                break;
                            default:
                                supported = false;
                                break;
                        }
                    }

                    _at = end;
                }

                if (usable) shown.Append(member).Append('\n');
            }

            return supported;
        }
    }
}
