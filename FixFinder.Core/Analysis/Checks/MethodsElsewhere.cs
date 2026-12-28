using FixFinder.Core.Analysis.Abstract;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// The functions a program calls that are written outside the code read - in a file read in parts, Java's static methods and
/// Python's functions written in its other parts - and what each gives back, as the reading of the part it is written in worked it out. A part's first
/// reading offers what its own static methods give back and asks for the methods it calls but does not hold; a second
/// reading of it, once every part has offered its own, is given what they give back.
/// </summary>
public sealed class MethodsElsewhere
{
    /// <summary>What the method of a key gives back, when another part offered it; null when not, as for any call to code not read.</summary>
    public Func<string, AbstractValue?> Gives { get; init; } = _ => null;

    /// <summary>Told, by its key, what each static method of the program gives back, when that says more than its declared type does.</summary>
    public Action<string, AbstractValue>? Offered { get; init; }

    /// <summary>Told the key of each call to a method the program does not hold, which another part may.</summary>
    public Action<string>? Asked { get; init; }

    /// <summary>
    /// A method's key: its class's own name, its name and how many arguments it takes - "Shop.perBox/0". A function outside
    /// every class has no class's name in its key, and Python, which tells functions apart by name alone, always 0: ".total/0".
    /// </summary>
    public static string KeyOf(string owner, string name, int arguments) => $"{ClassesOwnName(owner)}.{name}/{arguments}";

    /// <summary>A class's own name, without the classes it is written in: "Inner" for "Shop.Inner" or "Shop$Inner".</summary>
    public static string ClassesOwnName(string owner)
    {
        var cut = owner.LastIndexOfAny(['.', '$']);
        return cut < 0 ? owner : owner[(cut + 1)..];
    }

    /// <summary>The class's own name in a key: "Shop" in "Shop.perBox/0".</summary>
    public static string ClassOfKey(string key) => key[..key.IndexOf('.')];

    /// <summary>The method's name and number of arguments in a key: "perBox/0" in "Shop.perBox/0".</summary>
    public static string MethodAndArgumentsOfKey(string key) => key[(key.IndexOf('.') + 1)..];

    /// <summary>The method's name in a key: "perBox" in "Shop.perBox/0".</summary>
    public static string MethodOfKey(string key)
    {
        var dot = key.IndexOf('.');
        return key[(dot + 1)..key.LastIndexOf('/')];
    }
}
