using System.Collections.ObjectModel;
using FixFinder.Core.Logic;

namespace FixFinder.Presentation;

/// <summary>What the program is run with, and what it should print: one run, and any others added.</summary>
public sealed class RunInputs : Observable
{
    private string _arguments = "";
    private string _typed = "";
    private string _expected = "";

    public string Arguments { get => _arguments; set => Set(ref _arguments, value); }

    /// <summary>What is typed into the program, an answer to a line.</summary>
    public string Typed { get => _typed; set => Set(ref _typed, value); }

    public string Expected { get => _expected; set => Set(ref _expected, value); }

    public ObservableCollection<ExpectedRunRow> OtherRuns { get; } = [];

    /// <summary>What is typed in the first run, or null where nothing is.</summary>
    public string? TypedOrNothing => Typed.Length > 0 ? Typed : null;

    public ExpectedBehaviour Behaviour => ExpectedBehaviour.From(
        new[] { new ExpectedRun(TypedOrNothing, Expected) }.Concat(OtherRuns.Select(run => new ExpectedRun(run.Input.Length > 0 ? run.Input : null, run.Expected))),
        Arguments);
}
