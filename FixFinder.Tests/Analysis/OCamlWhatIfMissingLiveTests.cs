using FixFinder.Core;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Execution;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// What an OCaml program does when a function of its own that can give back None does so, as <see cref="WhatIfMissingLiveTests"/>
/// asks of the other languages: the copy is compiled by ocamlc and run, once as the program is and once for each function. What
/// is said is what GitHub's Windows runner gave, with OCaml 5.5.2: Smart App Control refuses OCaml on the computer this was
/// written on. A computer without OCaml passes it over.
/// </summary>
public class OCamlWhatIfMissingLiveTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Team = "let team = [ (\"Ada\", 36); (\"Alan\", 41) ]\n\n(* Finds a member by name. *)\nlet find_member name members =\n  match List.filter (fun (each, _) -> each = name) members with\n  | found :: _ -> Some found\n  | [] -> None\n\nlet rec first_even = function\n  | [] -> None\n  | number :: _ when number mod 2 = 0 -> Some number\n  | _ :: rest -> first_even rest\n\nlet price_of item =\n  if item = \"pen\" then Some 3\n  else None\n\nlet nickname name = if name = \"Augusta\" then Some \"Ada\" else None\n\nlet () =\n  let ada = find_member \"Ada\" team in\n  let _, age = Option.get ada in\n  Printf.printf \"Ada is %d\\n\" age;\n  let even = first_even [ 3; 4; 5 ] in\n  Printf.printf \"First even %d\\n\" (Option.get even);\n  let price = price_of \"pen\" in\n  (match price with\n   | Some price -> Printf.printf \"A pen is %d\\n\" price\n   | None -> print_endline \"No pens\");\n  let known_as = nickname \"Alan\" in\n  print_endline (Option.value known_as ~default:\"no nickname\")\n";

    [Fact]
    public async Task WhatAnOCamlProgramDidWithNoneIsSaid()
    {
        var program = Path.Combine(_temp.Path, "team.ml");
        File.WriteAllText(program, Team);
        if (TargetFactory.FromFile(program) is { Ok: false } launch)
        {
            output.WriteLine($"Not run on this computer: {launch.Problem}");
            return;
        }

        var tried = await WhatIfMissing.TryAsync(program, null, CancellationToken.None);

        foreach (var function in tried) output.WriteLine(function);
        Assert.Equal(
        [
            "`find_member` gives back None on line 7, `| [] -> None`. In a copy of the program in which its call on line 21, which gave back `Some _`, gave back None instead, the program stopped on line 22 with Invalid_argument: option is None - as it is, it runs to its end.",
            "`first_even` gives back None on line 10, `| [] -> None`. In a copy of the program in which the first of its calls to give back a value, which gave back `Some _`, gave back None instead, the program stopped on line 25 with Invalid_argument: option is None - as it is, it runs to its end.",
            "`price_of` gives back None on line 16, `else None`. In a copy of the program in which its call on line 26, which gave back `Some _`, gave back None instead, the program still ended without an error.",
            "`nickname` gives back None on line 18, `let nickname name = if name = \"Augusta\" then Some \"Ada\" else None`. None of its calls gave back anything else when the program ran, so None in place of a value was not tried.",
        ], tried);
        Assert.Equal(Team, File.ReadAllText(program));
    }
}
