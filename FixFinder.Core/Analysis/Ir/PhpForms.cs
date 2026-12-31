namespace FixFinder.Core.Analysis.Ir;

/// <summary>What PHP's reader calls the forms no other language has, for the analyses that follow them.</summary>
public static class PhpForms
{
    /// <summary>
    /// An array with more put at its end or its start: <c>$items[] = 5</c>, <c>array_push($items, 5)</c>. PHP's arrays are values,
    /// so each change is read as the variable being given another array, made from the one it held: first that, then what is added.
    /// </summary>
    public const string OneMore = "an array with more in it";

    /// <summary>What <c>array_pop</c> or <c>array_shift</c> leaves of an array: one item fewer, or none of an empty one.</summary>
    public const string OneFewer = "an array with one taken out";

    /// <summary>What <c>unset($items[$key])</c> leaves of an array: one item fewer where the key was there, and as many where it was not.</summary>
    public const string WithoutAKey = "an array without a key";

    /// <summary>The same items in another order: what <c>sort</c> and its kin leave.</summary>
    public const string Reordered = "an array in another order";

    /// <summary>An array written out with keys: the fewest and the most items it can have, and then each value.</summary>
    public const string KeyedArray = "an array with keys";

    /// <summary><c>range(1, 5)</c>, which holds both its ends, and counts down where the second is smaller.</summary>
    public const string Range = "the numbers from one to another";

    /// <summary>Whether a value is of a kind - <c>is_int($x)</c>, <c>is_array($x)</c> - given the value and the kind PHP calls it.</summary>
    public const string IsOfKind = "is of a kind";

    /// <summary>A constant whose value is not one the reader can say: one of PHP's own, an enum's case, something worked out.</summary>
    public const string Constant = "a constant";

    /// <summary>What <c>clone</c> makes: another object.</summary>
    public const string Clone = "a copy of an object";

    /// <summary><c>throw</c> written where a value is: nothing after it is worked out.</summary>
    public const string Thrown = "an error thrown";

    /// <summary><c>exit</c> and <c>die</c> written where a value is.</summary>
    public const string Ending = "the program ending";

    /// <summary>What a <c>match</c> with no arm for its value comes to: an UnhandledMatchError.</summary>
    public const string NoArm = "a match with no arm for the value";

    /// <summary>What a variable holds once a call has been given it to change.</summary>
    public const string SetByTheCall = Opaque.SetByTheCall;

    /// <summary>The text someone typed: <c>readline()</c>, <c>fgets(STDIN)</c>.</summary>
    public const string TypedText = "typed text";

    /// <summary>How many items an array has: <c>count($items)</c>. No property of a program's own is read by this name: see <see cref="PropertyName"/>.</summary>
    public const string Size = "Length";

    /// <summary>How many bytes a text has: <c>strlen($name)</c>.</summary>
    public const string TextSize = "length";

    /// <summary>A property's name in the IR: one that every language's checks would take for a size is marked, and shown as written.</summary>
    public static string PropertyName(string written) => written is "length" or "Length" or "Count" ? written + IrText.DeclaredAgain : written;
}
