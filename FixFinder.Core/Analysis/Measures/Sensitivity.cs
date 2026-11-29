using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>One kind of sensitive data a function's names say it handles, with the first name of it: money, by `salary`.</summary>
public sealed record SensitiveKind(string Kind, string Name);

/// <summary>
/// What kinds of sensitive data the names in a function say it handles - the V7 plan's data sensitivity: money, credentials,
/// medical records, permissions and personal details. The names are the function's own, its parameters', those of the
/// variables it gives values and the names it reads, the fields it reads or sets, and the text keys it looks up - row["email"]
/// - each split into its words, so password_hash and userPassword are read as holding password, and compass is not.
/// </summary>
/// <remarks>
/// Read from the names alone: a function keeping a password under the name x is not seen, and one with a field named
/// salary is, whatever it does with it - what it says is what the code's names say, never what the data is. A word that
/// also names something else programs commonly have is left out: balance, a tree's as well as an account's, and withdraw,
/// which a Tk window does to hide.
/// </remarks>
public static partial class Sensitivity
{
    /// <summary>Each kind, and the words of a name that say it: a word of the name, whole, not a part of one.</summary>
    private static readonly (string Kind, string[] Words)[] Kinds =
    [
        ("money", ["salary", "salaries", "wage", "wages", "payment", "payments", "payroll", "invoice", "invoices", "iban", "deposit", "deposits",
                   "withdrawal", "withdrawals", "price", "prices", "refund", "refunds", "tax", "taxes", "currency", "bank", "banking", "loan",
                   "loans", "mortgage"]),
        ("credentials", ["password", "passwords", "passwd", "passphrase", "secret", "secrets", "credential", "credentials", "apikey"]),
        ("medical records", ["patient", "patients", "diagnosis", "diagnoses", "prescription", "prescriptions", "dosage", "medication", "medications",
                             "medical", "symptom", "symptoms", "allergy", "allergies"]),
        ("permissions", ["permission", "permissions", "privilege", "privileges", "admin", "admins", "administrator"]),
        ("personal details", ["email", "emails", "phone", "phones", "ssn", "passport", "birthday", "birthdate", "dob", "surname", "postcode", "zipcode"]),
    ];

    /// <summary>The kinds, as a list names them when none is found: "money, credentials, medical records, permissions or personal details".</summary>
    public static string EveryKind => string.Join(", ", Kinds.SkipLast(1).Select(kind => kind.Kind)) + " or " + Kinds[^1].Kind;

    /// <summary>The words of a name, in snake_case or camelCase: userPassword is user and password.</summary>
    [GeneratedRegex(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")]
    private static partial Regex NameWord();

    /// <summary>Each kind of sensitive data the function's names say it handles, in the order of the kinds, each with the first name that says it.</summary>
    public static IReadOnlyList<SensitiveKind> NamedIn(IrFunction function)
    {
        var names = NamesIn(function).ToList();
        var found = new List<SensitiveKind>();

        foreach (var (kind, words) in Kinds)
        {
            if (names.FirstOrDefault(name => WordsOf(name).Any(word => words.Contains(word, StringComparer.Ordinal))) is { } saying)
                found.Add(new SensitiveKind(kind, saying));
        }

        return found;
    }

    /// <summary>The kinds found, as a criticality part says them: "money (`salary`) and credentials (`password`)".</summary>
    public static string Said(IReadOnlyList<SensitiveKind> kinds)
    {
        var each = kinds.Select(kind => $"{kind.Kind} (`{kind.Name}`)").ToList();
        return each.Count == 1 ? each[0] : $"{string.Join(", ", each.SkipLast(1))} and {each[^1]}";
    }

    /// <summary>The function's names, in the order they are written: its own, its parameters', then each in its body.</summary>
    private static IEnumerable<string> NamesIn(IrFunction function)
    {
        yield return function.Name;
        foreach (var parameter in function.Parameters) yield return parameter.Name;

        foreach (var statement in IrWalk.Statements(function.Body))
        {
            if (statement is Declare declared) yield return declared.Variable;

            foreach (var expression in IrWalk.Expressions(statement).SelectMany(IrWalk.Within))
            {
                switch (expression)
                {
                    case Name named:
                        yield return named.Identifier;
                        break;
                    case Member member:
                        yield return member.MemberName;
                        break;
                    case ElementAccess { Key: Literal { Kind: LiteralKind.Text, Value: string key } }:
                        yield return key;
                        break;
                }
            }
        }
    }

    private static IEnumerable<string> WordsOf(string name) => NameWord().Matches(name).Select(word => word.Value.ToLowerInvariant());
}
