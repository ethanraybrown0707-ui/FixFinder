using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>One kind of sensitive data, or of security, a function's names say it handles, with the first name of it: money, by `salary`.</summary>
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
/// <para>
/// The same names say what of security it handles - the plan's security relevance: logins, authorisation, sessions,
/// encryption and tokens. A word that says it only beside another is read as the two together: a token is an access
/// token, a refresh token or an auth token, never a token alone, which a program reading text has as often.
/// </para>
/// </remarks>
public static partial class Sensitivity
{
    /// <summary>
    /// Each kind of sensitive data, and the words of a name that say it: a word of the name, whole, not a part of one, or
    /// words of it one after the other, written with a space between them.
    /// </summary>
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

    /// <summary>Each kind of security, and the words of a name that say it, as <see cref="Kinds"/> has them.</summary>
    private static readonly (string Kind, string[] Words)[] SecurityKinds =
    [
        ("logins", ["login", "logins", "logon", "logout", "signin", "signout", "sign in", "sign out", "authenticate",
                    "authenticated", "authenticates", "authentication", "authenticator"]),
        ("authorisation", ["authorize", "authorise", "authorized", "authorised", "authorizes", "authorises", "authorization", "authorisation",
                           "access control"]),
        ("sessions", ["session", "sessions"]),
        ("encryption", ["encrypt", "encrypts", "encrypted", "encryption", "decrypt", "decrypts", "decrypted", "decryption", "cipher", "ciphers",
                        "ciphertext", "hmac", "bcrypt", "scrypt", "pbkdf"]),
        ("tokens", ["jwt", "oauth", "bearer", "csrf", "xsrf", "access token", "refresh token", "auth token", "api token", "id token"]),
    ];

    /// <summary>The kinds, as a list names them when none is found: "money, credentials, medical records, permissions or personal details".</summary>
    public static string EveryKind => EveryKindOf(Kinds);

    /// <summary>The kinds of security, as a list names them when none is found: "logins, authorisation, sessions, encryption or tokens".</summary>
    public static string EverySecurityKind => EveryKindOf(SecurityKinds);

    private static string EveryKindOf((string Kind, string[] Words)[] kinds) =>
        string.Join(", ", kinds.SkipLast(1).Select(kind => kind.Kind)) + " or " + kinds[^1].Kind;

    /// <summary>The words of a name, in snake_case or camelCase: userPassword is user and password.</summary>
    [GeneratedRegex(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")]
    private static partial Regex NameWord();

    /// <summary>Each kind of sensitive data the function's names say it handles, in the order of the kinds, each with the first name that says it.</summary>
    public static IReadOnlyList<SensitiveKind> NamedIn(IrFunction function) => Found(function, KindsInWords);

    /// <summary>Each kind of security the function's names say it handles, in the order of the kinds, each with the first name that says it.</summary>
    public static IReadOnlyList<SensitiveKind> SecurityNamedIn(IrFunction function) => Found(function, SecurityKindsInWords);

    /// <summary>Each kind with each of its phrases split into its words, once for good rather than at every name read.</summary>
    private static readonly (string Kind, string[][] Phrases)[] KindsInWords = InWords(Kinds);
    private static readonly (string Kind, string[][] Phrases)[] SecurityKindsInWords = InWords(SecurityKinds);

    private static (string Kind, string[][] Phrases)[] InWords((string Kind, string[] Words)[] kinds) =>
        [.. kinds.Select(kind => (kind.Kind, kind.Words.Select(phrase => phrase.Split(' ')).ToArray()))];

    private static IReadOnlyList<SensitiveKind> Found(IrFunction function, (string Kind, string[][] Phrases)[] kinds)
    {
        // Each name once, at the first place it is written: a name met again says no more than it did the first time, and
        // the first name that says a kind is the one shown.
        var names = NamesIn(function).Distinct(StringComparer.Ordinal).Select(name => (Name: name, Words: WordsOf(name).ToList())).ToList();
        var found = new List<SensitiveKind>();

        foreach (var (kind, phrases) in kinds)
        {
            var saying = names.FirstOrDefault(name => phrases.Any(phrase => Says(name.Words, phrase)));
            if (saying.Name is { } named) found.Add(new SensitiveKind(kind, named));
        }

        return found;
    }

    /// <summary>Whether the words of a name hold a phrase's words, one after the other: access and token in get_access_token.</summary>
    private static bool Says(IReadOnlyList<string> words, IReadOnlyList<string> phrase)
    {
        for (var start = 0; start + phrase.Count <= words.Count; start++)
        {
            var offset = 0;
            while (offset < phrase.Count && words[start + offset] == phrase[offset]) offset++;
            if (offset == phrase.Count) return true;
        }

        return false;
    }

    /// <summary>The kinds found, as a criticality part says them: "money (`salary`) and credentials (`password`)".</summary>
    public static string Said(IReadOnlyList<SensitiveKind> kinds)
    {
        var each = kinds.Select(kind => $"{kind.Kind} (`{kind.Name}`)").ToList();
        return each.Count == 1 ? each[0] : $"{string.Join(", ", each.SkipLast(1))} and {each[^1]}";
    }

    /// <summary>
    /// The function's names, in the order they are written: its own, its parameters', then each in its body - each variable
    /// as the code names it, as the name that says what it handles is shown.
    /// </summary>
    private static IEnumerable<string> NamesIn(IrFunction function)
    {
        yield return function.Name;
        foreach (var parameter in function.Parameters) yield return IrText.AsWritten(parameter.Name);

        foreach (var statement in IrWalk.Statements(function.Body))
        {
            if (statement is Declare declared) yield return IrText.AsWritten(declared.Variable);

            foreach (var expression in IrWalk.Expressions(statement).SelectMany(IrWalk.Within))
            {
                switch (expression)
                {
                    case Name named:
                        yield return IrText.AsWritten(named.Identifier);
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
