using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;

namespace FixFinder.Core.Checking;

/// <summary>
/// What calls the function each finding is in: read from the program's own calls once its code has been read, and given
/// to each finding with a line in one of its functions before the report is made.
/// </summary>
public sealed partial class ProgramChecker
{
    /// <summary>The program as its code was read, and which of its functions call which; null until it is read, or when it could not be.</summary>
    private (IrProgram Program, CallGraph Graph)? _callGraph;

    /// <summary>Keeps which of the program's functions call which, from the program as its code was read.</summary>
    private void KeepCallGraph(IrProgram program)
    {
        var graph = CallGraph.Of(program);
        lock (_gate) _callGraph = (program, graph);
    }

    /// <summary>
    /// Gives each finding whose line is in one of the program's functions what calls that function, nearest first - so a
    /// mistake in a helper says what else it reaches.
    /// </summary>
    private void LinkWhatCallsEachFinding()
    {
        lock (_gate)
        {
            if (_callGraph is not { } read) return;

            for (var index = 0; index < _findings.Count; index++)
            {
                var finding = _findings[index];
                if (finding.Line is not { } line || finding.CalledBy.Count > 0) continue;

                var callers = read.Graph.CallersSaid(read.Program, finding.File, line);
                if (callers.Count > 0) _findings[index] = finding with { CalledBy = callers };
            }
        }
    }
}
