namespace FixFinder.Core.Analysis.Ir;

/// <summary>What an <see cref="Opaque"/> stands for in Go code, where no other part of the IR says it.</summary>
public static class GoForms
{
    /// <summary>
    /// A pointer, function, map or channel kept in an interface - var asked any = person, or return trouble from a function
    /// that gives back an error. The interface holds what type it was given as well, so it is never nil, even when what it
    /// was given is.
    /// </summary>
    public const string InAnInterface = "a value kept in an interface";

    /// <summary>The same for a value whose own type is not certain, which may have been an interface already: nil stays nil then.</summary>
    public const string PerhapsInAnInterface = "a value that may be kept in an interface";
}
