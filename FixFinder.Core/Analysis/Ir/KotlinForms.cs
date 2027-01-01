namespace FixFinder.Core.Analysis.Ir;

/// <summary>What Kotlin does that no other language here has, by the names its reader gives it in the IR.</summary>
public static class KotlinForms
{
    /// <summary>name!!, which is the value where it is there and stops the program where it is null.</summary>
    public const string SaidToBeThere = "what is said to be there";

    /// <summary>The numbers of a range used as a value: val marks = 0..100.</summary>
    public const string Numbers = "the numbers of a range";

    /// <summary>A text put together from pieces: "Hello $name".</summary>
    public const string Text = "formatted text";

    /// <summary>How many items a list has or letters a text: what size and length ask, whatever is asked.</summary>
    public const string Size = "Length";

    /// <summary>
    /// The name a property of the program's own goes by: a road's length is any number, where a list's is how many items it has,
    /// so one of those names is told apart from what the analyses measure with.
    /// </summary>
    public static string PropertyName(string written) => written is "length" or "Length" or "Count" ? written + IrText.DeclaredAgain : written;
}
