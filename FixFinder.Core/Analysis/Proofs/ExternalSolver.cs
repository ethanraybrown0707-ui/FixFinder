using System.Diagnostics;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>What a solver said to one question: there are values that answer it, there are none, it could not tell, or it ran out of time.</summary>
public enum SolverAnswer { Sat, Unsat, Unknown, Timeout }

/// <summary>
/// A mature SMT solver installed on this computer - Z3 or cvc5 - asked the same questions Axiom's own solver answered, so a
/// proof does not rest on one solver alone. Axiom needs none to work: its own solver answers every question, and an
/// installed solver only checks those answers. Nothing is ever downloaded for it; one is used only when it is already on
/// PATH, or named by the AXIOM_SMT_SOLVER environment variable.
/// </summary>
public sealed class ExternalSolver
{
    /// <summary>How long one question may take before it counts as timed out.</summary>
    public static readonly TimeSpan MostTime = TimeSpan.FromSeconds(10);

    private readonly string _program;
    private readonly bool _isZ3;

    private ExternalSolver(string program, string version, bool isZ3)
    {
        _program = program;
        Version = version;
        _isZ3 = isZ3;
    }

    /// <summary>The solver as it names itself: "Z3 version 4.13.4 - 64 bit", "This is cvc5 version 1.2.1".</summary>
    public string Version { get; }

    private static readonly Lazy<ExternalSolver?> Installed = new(Find);

    /// <summary>The solver installed on this computer, or null when there is none.</summary>
    public static ExternalSolver? OnThisComputer => Installed.Value;

    private static ExternalSolver? Find()
    {
        var named = Environment.GetEnvironmentVariable("AXIOM_SMT_SOLVER");
        var candidates = named is { Length: > 0 } && File.Exists(named)
            ? [named]
            : new[] { TargetFactory.FindOnPath("z3"), TargetFactory.FindOnPath("cvc5") }.OfType<string>().ToArray();

        foreach (var program in candidates)
        {
            var isZ3 = Path.GetFileNameWithoutExtension(program).StartsWith("z3", StringComparison.OrdinalIgnoreCase);
            if (Run(program, ["--version"], null, TimeSpan.FromSeconds(10)) is { Exited: true } asked && asked.Printed.Trim() is { Length: > 0 } version)
                return new ExternalSolver(program, version.Split('\n')[0].Trim(), isZ3);
        }

        return null;
    }

    /// <summary>Asks one SMT-LIB 2 script, giving it <see cref="MostTime"/>.</summary>
    public SolverAnswer Ask(string script)
    {
        var arguments = _isZ3
            ? new[] { "-smt2", "-in", $"-T:{(int)MostTime.TotalSeconds}" }
            : ["--lang", "smt2", $"--tlimit={(int)MostTime.TotalMilliseconds}", "-"];

        var asked = Run(_program, arguments, script, MostTime + TimeSpan.FromSeconds(5));
        if (asked is null) return SolverAnswer.Unknown;
        if (!asked.Exited) return SolverAnswer.Timeout;

        var firstLine = asked.Printed.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return firstLine switch
        {
            "sat" => SolverAnswer.Sat,
            "unsat" => SolverAnswer.Unsat,
            "timeout" => SolverAnswer.Timeout,
            "unknown" when asked.Printed.Contains("timeout", StringComparison.OrdinalIgnoreCase) => SolverAnswer.Timeout,
            _ => SolverAnswer.Unknown,
        };
    }

    private sealed record Asked(bool Exited, string Printed);

    private static Asked? Run(string program, IReadOnlyList<string> arguments, string? given, TimeSpan allowed)
    {
        try
        {
            var start = new ProcessStartInfo(program)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = given is not null,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);

            using var process = Process.Start(start);
            if (process is null) return null;

            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (given is not null)
            {
                process.StandardInput.Write(given);
                process.StandardInput.Close();
            }

            if (!process.WaitForExit(allowed))
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }

                return new Asked(false, "");
            }

            return output.Wait(ToolOutput.AfterExit) ? new Asked(true, output.Result) : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
