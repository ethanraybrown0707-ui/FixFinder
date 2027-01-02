namespace FixFinder.Core.Analysis.Ir;

/// <summary>What Swift does that no other language here has, by the names its reader gives it in the IR.</summary>
public static class SwiftForms
{
    /// <summary>name!, which is the value where it is there and stops the program where it is nil.</summary>
    public const string SaidToBeThere = "what is said to be there";

    /// <summary>
    /// A copy of a value: <c>var more = marks</c>, where marks is an array, a dictionary, a set or a struct. What is done to one of the
    /// two is not done to the other.
    /// </summary>
    public const string Copy = "a copy";

    /// <summary>The numbers of a range used as a value: <c>let marks = 0...100</c>. The second part is the one just past its last.</summary>
    public const string Numbers = "the numbers of a range";

    /// <summary>
    /// A range from one number to another being made, <c>1...count</c>, which stops the program where the second is less than the first:
    /// the one it starts at, and the one just past its last.
    /// </summary>
    public const string RangeMade = "a range made";

    /// <summary>A text put together from pieces: <c>"Hello \(name)"</c>.</summary>
    public const string Text = "formatted text";

    /// <summary>What <c>marks.first</c>, <c>marks.last</c>, <c>marks.max()</c> and <c>marks.min()</c> give: an item, or nil where there is none.</summary>
    public const string AnItemIfAny = "an item if there is any";

    /// <summary>What <c>iterator.next()</c> gives: the next item, or nil where there is none - and nil ever after.</summary>
    public const string NextIfAny = "the next item if there is any";

    /// <summary>The number a text says, <c>Int("42")</c>, or nil where it says none.</summary>
    public const string NumberRead = "a number read from a text";

    /// <summary>A number made another whole number's type, <c>Int8(size)</c>, which stops the program where the type does not hold it.</summary>
    public const string MadeToFit = "a number made to fit";

    /// <summary>A whole number worked out in a way that is not followed, <c>a &amp;+ b</c>: one number, and not any number.</summary>
    public const string WorkedOut = "worked out";

    /// <summary>How many items a collection has or letters a text: what count asks, whatever is asked.</summary>
    public const string Size = "Length";

    /// <summary>The type of one letter, which is no number in Swift, as a char is in other languages.</summary>
    public const string Letter = "one letter";

    /// <summary>
    /// The name a property of the program's own goes by: a road's length is any number, where a list's is how many items it has,
    /// so one of those names is told apart from what the analyses measure with.
    /// </summary>
    public static string PropertyName(string written) => written is "length" or "Length" or "Count" ? written + IrText.DeclaredAgain : written;
}
