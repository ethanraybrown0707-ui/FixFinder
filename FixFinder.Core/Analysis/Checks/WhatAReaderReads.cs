using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Whether what Java's or C#'s readers and writers work on is a file, which stays open until they are closed. A FileReader opens one
/// itself; a BufferedReader reads whatever it is put round - a file, but as often System.in, a text or a network connection.
/// </summary>
/// <param name="declared">The type each variable of the function is declared with.</param>
internal sealed partial class WhatAReaderReads(SourceLanguage language, IReadOnlyDictionary<string, IrType> declared)
{
    /// <param name="holdsAFile">Whether a variable holds an open file already: files in new BufferedReader(files).</param>
    public bool IsAFile(Expr opened, Func<string, bool> holdsAFile) => opened switch
    {
        NewObject { Type.Name: "FileReader" or "FileWriter" or "FileInputStream" or "FileOutputStream" or "RandomAccessFile" or "FileStream" } => true,
        NewObject { Type.Name: "Scanner", Arguments: [{ Value: var scanned }, ..] } => IsAFileByItsType(scanned) || IsPutRound(scanned, holdsAFile),
        NewObject { Type.Name: "PrintWriter" or "StreamReader" or "StreamWriter", Arguments: [{ Value: var named }, ..] } =>
            IsAFileByItsType(named) || IsAPath(named) || IsPutRound(named, holdsAFile),
        NewObject { Arguments: [{ Value: var inside }, ..] } => IsPutRound(inside, holdsAFile),
        NewObject => false,
        _ => true,
    };

    private bool IsPutRound(Expr inside, Func<string, bool> holdsAFile) => inside switch
    {
        Name { Identifier: var name } => holdsAFile(name),
        NewObject => IsAFile(inside, holdsAFile),
        Call { Callee: Member { Target: Name { Identifier: "Files" or "File" }, MemberName: var opens } } => OpensAFile().IsMatch(opens),
        _ => false,
    };

    private bool IsAFileByItsType(Expr given) => given switch
    {
        Name { Identifier: var name } => declared.TryGetValue(name, out var type) && type.Name is "File" or "Path" or "FileInfo",
        NewObject { Type.Name: "File" or "FileInfo" } => true,
        Call { Callee: Member { Target: Name { Identifier: "Paths" or "Path" }, MemberName: "get" or "of" } } => true,
        Call { Callee: Member { MemberName: "toPath" or "toFile" } } => true,
        _ => false,
    };

    /// <summary>A text, which these two of C# and Java's PrintWriter take to be the name of a file.</summary>
    private bool IsAPath(Expr given) => given switch
    {
        Literal { Kind: LiteralKind.Text } or Opaque { What: "formatted text" } => true,
        Binary { Operator: BinaryOperator.Add, Left: var left, Right: var right } => IsAPath(left) || IsAPath(right),
        Name { Identifier: var name } when declared.TryGetValue(name, out var type) && !type.IsUnknown => type.Name is "string" or "String",
        Name { Identifier: var name } => NamesAPath().IsMatch(name),
        Member { MemberName: var name } => NamesAPath().IsMatch(name),
        ElementAccess { Target: Name { Identifier: "args" } } => true,
        Call { Callee: Member { Target: Name { Identifier: "Path" } } } => language == SourceLanguage.CSharp,
        _ => false,
    };

    [GeneratedRegex("(?i)^(?:new|open)")]
    private static partial Regex OpensAFile();

    [GeneratedRegex("(?i)(?:path|file|filename)$")]
    private static partial Regex NamesAPath();
}
