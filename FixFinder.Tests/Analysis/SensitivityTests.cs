using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;

namespace FixFinder.Tests;

/// <summary>
/// What kinds of sensitive data a function's names say it handles - money, credentials, medical records, permissions and
/// personal details - read from its own name, its parameters, the names in its body, the fields it reads or sets and the
/// text keys it looks up, each split into its words; and the criticality part they make, 2 points a kind, up to 10.
/// </summary>
public class SensitivityTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrFunction?> FunctionAsync(string code, string name)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "bank.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        var program = await PythonFrontend.ReadAsync([path], python);
        return program.AllFunctions.Single(function => function.Name == name);
    }

    [Fact]
    public async Task EachKindIsSaidWithTheFirstNameThatSaysIt()
    {
        const string code = "def pay(account, amount):\n    account.deposit(amount)\n    send(account.owner_email)\n    return account.password_hash\n";
        if (await FunctionAsync(code, "pay") is not { } pay) return;

        var kinds = Sensitivity.NamedIn(pay);

        Assert.Equal([new SensitiveKind("money", "deposit"), new SensitiveKind("credentials", "password_hash"), new SensitiveKind("personal details", "owner_email")], kinds);
        Assert.Equal("money (`deposit`), credentials (`password_hash`) and personal details (`owner_email`)", Sensitivity.Said(kinds));
    }

    [Fact]
    public async Task ATextKeyAndACamelCaseNameAreReadForTheirWords()
    {
        const string code = "def contact(row, isAdmin):\n    if isAdmin:\n        return row[\"email\"]\n    return None\n";
        if (await FunctionAsync(code, "contact") is not { } contact) return;

        Assert.Equal([new SensitiveKind("permissions", "isAdmin"), new SensitiveKind("personal details", "email")], Sensitivity.NamedIn(contact));
    }

    [Fact]
    public async Task OnlyAWholeWordOfANameSaysIt()
    {
        // compass holds pass, taxonomy tax and passwordless password, but none of them is the word.
        const string code = "def steer(compass, taxonomy):\n    passwordless = compass.heading\n    return taxonomy[passwordless]\n";
        if (await FunctionAsync(code, "steer") is not { } steer) return;

        Assert.Empty(Sensitivity.NamedIn(steer));
    }

    [Fact]
    public async Task ATreesBalanceIsNotMoney()
    {
        // balance names a tree's as often as an account's, so it is not read as money.
        const string code = "def rebalance(node):\n    node.balance = height(node.left) - height(node.right)\n    return node\n";
        if (await FunctionAsync(code, "rebalance") is not { } rebalance) return;

        Assert.Empty(Sensitivity.NamedIn(rebalance));
    }

    [Fact]
    public async Task ATkWindowWithdrawnIsNotMoney()
    {
        // A Tk window withdraws to hide, so withdraw is not read as money - withdrawal is.
        const string code = "def hide(root, cash_withdrawal):\n    root.withdraw()\n    return cash_withdrawal\n";
        if (await FunctionAsync(code, "hide") is not { } hide) return;

        Assert.Equal([new SensitiveKind("money", "cash_withdrawal")], Sensitivity.NamedIn(hide));
    }

    [Fact]
    public async Task EachKindIsTwoPointsOfTheCriticalityScoreUpToTen()
    {
        const string code = "def pay(account, amount):\n    account.deposit(amount)\n    send(account.owner_email)\n    return account.password_hash\n\n\n" +
                            "def everything(patient, salary, password, admin, email):\n    return patient, salary, password, admin, email\n\n\n" +
                            "def add(a, b):\n    return a + b\n";
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Path.Combine(_temp.Path, "bank.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        var program = await PythonFrontend.ReadAsync([path], python);
        var graph = CallGraph.Of(program);

        CriticalityPart PartOf(string name) => Criticality.Of(program, graph, path, commitsByFile: null, problemLines: [])
            .Single(function => function.Function.Name == name).Parts.Single(part => part.Measured.Contains("names that say", StringComparison.Ordinal));

        Assert.Equal(new CriticalityPart("names that say it handles money (`deposit`), credentials (`password_hash`) and personal details (`owner_email`)", 6, 10),
            PartOf("pay"));
        Assert.Equal(10, PartOf("everything").Points);
        Assert.DoesNotContain(Criticality.Of(program, graph, path, commitsByFile: null, problemLines: []), function => function.Function.Name == "add");
    }
}
