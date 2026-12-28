namespace FixFinder.Core.Analysis.Ir;

/// <summary>What Rust's reader calls the forms no other language has, for the analyses that follow them.</summary>
public static class RustForms
{
    /// <summary>
    /// The numbers a range gives, from the first up to but not the second, and how far apart they are - below 0 when they are
    /// gone through from the last - or without that where the order is not known.
    /// </summary>
    public const string Numbers = "the numbers of a range";

    /// <summary>A copy of a value: <c>names.clone()</c>, or an array given to another name, which then has items of its own.</summary>
    public const string Copy = "a copy";

    /// <summary>What a Some holds where the value written in it is of a type the reader does not know, which could be an Option itself.</summary>
    public const string Something = "what Some holds";

    /// <summary>The text someone typed, read into a String by <c>read_line</c>.</summary>
    public const string TypedText = "typed text";

    /// <summary>The exception a panic is read as.</summary>
    public const string Panic = "panic";

    /// <summary>What an Option holds, taken out with <c>unwrap()</c> or <c>expect(...)</c>, which panic where it is None.</summary>
    public const string TakenOut = "what the Option holds";

    /// <summary>A whole number made another type that may not hold it, which drops what does not fit: 300 as u8 is 44.</summary>
    public const string MadeToFit = "a number made to fit";

    /// <summary>A constant whose value is not a number written out: a table, a text, something worked out as the program is built.</summary>
    public const string Constant = "a constant";

    /// <summary>A whole number worked out in a way that is not followed, <c>base.pow(3)</c>: one number, and not any number.</summary>
    public const string WorkedOut = "worked out";

    /// <summary>The two methods that give what an Option or a Result holds, and panic when it holds nothing.</summary>
    public static bool TakesOut(string method) => method is "unwrap" or "expect";
}
