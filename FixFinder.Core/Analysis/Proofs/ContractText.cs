using System.Globalization;
using System.Numerics;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>How a contract is written: a Python lambda's body, a JML clause, or a C# expression.</summary>
public enum ContractSyntax { Python, Jml, CSharp }

/// <summary>A contract Axiom could not read, with what it could not read in it - said to the person, never guessed past.</summary>
public sealed class ContractNotRead(string reason) : Exception(reason);

/// <summary>
/// A contract written as text - the body of the lambda in an icontract or deal decorator, a JML requires or ensures
/// clause - read into the IR's own expressions, so the analyses check it exactly as they check code. Only what each
/// language means plainly is read: comparisons, arithmetic, and, or, not, implication, len and .length, fields, and the
/// value the function gives back. Anything else - JML's \forall and \old, a lambda inside a lambda - is not read at all,
/// and the contract is said to be one Axiom cannot check, rather than read as something it is not.
/// </summary>
public static class ContractText
{
    /// <summary>
    /// The name the value a function gives back is held under while its promises are checked: icontract's result, JML's
    /// \result, C#'s Contract.Result&lt;T&gt;(). It starts with $, which no program's own name can, so it never meets one.
    /// </summary>
    public const string ResultName = MadeNames.Result;

    /// <param name="renamed">
    /// Names to read as others: a deal post-condition's own name for the result - lambda r: r &gt; 0 - read as the result,
    /// or deal's obj read as self.
    /// </param>
    public static Expr Read(string text, SourceSpan at, ContractSyntax syntax, IReadOnlyDictionary<string, string>? renamed = null)
    {
        var reader = new Reader(Tokens(text), at, syntax, renamed ?? new Dictionary<string, string>());
        var read = reader.Whole();
        return read;
    }

    private enum TokenKind { Number, Word, Text, Symbol, End }

    private sealed record Token(TokenKind Kind, string Text);

    private static readonly string[] Symbols =
    [
        "<==>", "==>", "**", "//", "==", "!=", "<=", ">=", "&&", "||", "<", ">", "+", "-", "*", "/", "%", "!", "(", ")", ",", ".", "[", "]", "?", ":",
    ];

    private static List<Token> Tokens(string text)
    {
        var tokens = new List<Token>();
        var position = 0;

        while (position < text.Length)
        {
            var character = text[position];
            if (char.IsWhiteSpace(character))
            {
                position++;
                continue;
            }

            if (char.IsDigit(character))
            {
                var start = position;
                while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] is '.' or '_' ||
                                                  text[position] is '+' or '-' && text[position - 1] is 'e' or 'E' && !text[start..position].StartsWith("0x", StringComparison.OrdinalIgnoreCase)))
                    position++;
                tokens.Add(new Token(TokenKind.Number, text[start..position]));
                continue;
            }

            if (char.IsLetter(character) || character is '_' or '$' or '\\')
            {
                var start = position++;
                while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] is '_' or '$')) position++;
                tokens.Add(new Token(TokenKind.Word, text[start..position]));
                continue;
            }

            if (character is '"' or '\'')
            {
                var start = ++position;
                while (position < text.Length && text[position] != character)
                {
                    if (text[position] == '\\') position++;
                    position++;
                }

                if (position >= text.Length) throw new ContractNotRead("a piece of text in it is never closed");
                tokens.Add(new Token(TokenKind.Text, text[start..position]));
                position++;
                continue;
            }

            var symbol = Symbols.FirstOrDefault(s => string.CompareOrdinal(text, position, s, 0, s.Length) == 0)
                         ?? throw new ContractNotRead($"`{character}` is not something Axiom reads in a contract");
            tokens.Add(new Token(TokenKind.Symbol, symbol));
            position += symbol.Length;
        }

        tokens.Add(new Token(TokenKind.End, ""));
        return tokens;
    }

    /// <summary>A recursive descent through one contract, loosest binding first: implication, choice, or, and, not, comparison, sums, products.</summary>
    private sealed class Reader(List<Token> tokens, SourceSpan at, ContractSyntax syntax, IReadOnlyDictionary<string, string> renamed)
    {
        private int _next;

        private Token Peek(int ahead = 0) => tokens[Math.Min(_next + ahead, tokens.Count - 1)];

        private bool IsPython => syntax == ContractSyntax.Python;

        private bool Takes(string symbolOrWord)
        {
            if (Peek().Kind is TokenKind.Symbol or TokenKind.Word && Peek().Text == symbolOrWord)
            {
                _next++;
                return true;
            }

            return false;
        }

        private void Expect(string symbol)
        {
            if (!Takes(symbol)) throw new ContractNotRead($"`{symbol}` was expected where `{Peek().Text}` is");
        }

        public Expr Whole()
        {
            var read = Implication();
            if (Peek().Kind != TokenKind.End) throw new ContractNotRead($"`{Peek().Text}` is not something Axiom reads at that place");
            return read;
        }

        private Expr Not(Expr expression) => new Unary(at, UnaryOperator.Not, expression);

        private Expr Both(Expr left, Expr right) => new Binary(at, BinaryOperator.And, left, right);

        private Expr Either(Expr left, Expr right) => new Binary(at, BinaryOperator.Or, left, right);

        /// <summary>JML's a ==&gt; b, which holds unless a holds and b does not, and a &lt;==&gt; b, which holds when both agree.</summary>
        private Expr Implication()
        {
            var left = Choice();
            if (Takes("==>")) return Either(Not(left), Implication());
            if (Takes("<==>"))
            {
                var right = Implication();
                return Either(Both(left, right), Both(Not(left), Not(right)));
            }

            return left;
        }

        /// <summary>Python's a if test else b, and JML's and C#'s test ? a : b.</summary>
        private Expr Choice()
        {
            var first = Or();

            if (IsPython && Takes("if"))
            {
                var test = Or();
                Expect("else");
                return new Conditional(at, test, first, Choice());
            }

            if (!IsPython && Takes("?"))
            {
                var whenTrue = Choice();
                Expect(":");
                return new Conditional(at, first, whenTrue, Choice());
            }

            return first;
        }

        private Expr Or()
        {
            var left = And();
            while (Takes(IsPython ? "or" : "||")) left = Either(left, And());
            return left;
        }

        private Expr And()
        {
            var left = NotWord();
            while (Takes(IsPython ? "and" : "&&")) left = Both(left, NotWord());
            return left;
        }

        /// <summary>Python's not, which binds looser than a comparison - not a &lt; b is not (a &lt; b).</summary>
        private Expr NotWord() => IsPython && Takes("not") ? Not(NotWord()) : Comparison();

        private BinaryOperator? ComparisonAhead()
        {
            var token = Peek();
            if (token.Kind == TokenKind.Symbol)
            {
                return token.Text switch
                {
                    "==" => BinaryOperator.Equal,
                    "!=" => BinaryOperator.NotEqual,
                    "<" => BinaryOperator.Less,
                    "<=" => BinaryOperator.LessOrEqual,
                    ">" => BinaryOperator.Greater,
                    ">=" => BinaryOperator.GreaterOrEqual,
                    _ => null,
                };
            }

            if (!IsPython || token.Kind != TokenKind.Word) return null;
            return token.Text switch
            {
                "is" when Peek(1).Text == "not" => BinaryOperator.IsNot,
                "is" => BinaryOperator.Is,
                "in" => BinaryOperator.In,
                "not" when Peek(1).Text == "in" => BinaryOperator.NotIn,
                _ => null,
            };
        }

        /// <summary>A comparison - in Python a chain of them, a &lt; b &lt; c meaning a &lt; b and b &lt; c.</summary>
        private Expr Comparison()
        {
            var left = Sum();
            Expr? chain = null;

            while (ComparisonAhead() is { } compared)
            {
                _next += compared is BinaryOperator.IsNot or BinaryOperator.NotIn ? 2 : 1;
                var right = Sum();
                var link = new Binary(at, compared, left, right);
                chain = chain is null ? link : Both(chain, link);
                left = right;
                if (!IsPython) break;
            }

            return chain ?? left;
        }

        private Expr Sum()
        {
            var left = Product();
            while (true)
            {
                if (Takes("+")) left = new Binary(at, BinaryOperator.Add, left, Product());
                else if (Takes("-")) left = new Binary(at, BinaryOperator.Subtract, left, Product());
                else return left;
            }
        }

        private Expr Product()
        {
            var left = Signed();
            while (true)
            {
                if (Takes("*")) left = new Binary(at, BinaryOperator.Multiply, left, Signed());
                else if (IsPython && Takes("//")) left = new Binary(at, BinaryOperator.FloorDivide, left, Signed());
                else if (Takes("/")) left = new Binary(at, BinaryOperator.Divide, left, Signed());
                else if (Takes("%")) left = new Binary(at, BinaryOperator.Modulo, left, Signed());
                else return left;
            }
        }

        private Expr Signed()
        {
            if (Takes("-")) return new Unary(at, UnaryOperator.Negate, Signed());
            if (Takes("+")) return Signed();
            if (Takes("!")) return Not(Signed());
            return Power();
        }

        private Expr Power()
        {
            var first = Postfix();
            return IsPython && Takes("**") ? new Binary(at, BinaryOperator.Power, first, Signed()) : first;
        }

        private Expr Postfix()
        {
            var read = Primary();

            while (true)
            {
                if (Takes("."))
                {
                    if (Peek().Kind != TokenKind.Word) throw new ContractNotRead("a name was expected after `.`");
                    var member = tokens[_next++].Text;

                    // Contract.Result<int>(), the value a C# method gives back.
                    if (syntax == ContractSyntax.CSharp && read is Name { Identifier: "Contract" } && member == "Result")
                    {
                        SkipTypeArguments();
                        Expect("(");
                        Expect(")");
                        read = new Name(at, ResultName);
                        continue;
                    }

                    if (syntax == ContractSyntax.CSharp && read is Name { Identifier: "Contract" } && member is "OldValue" or "ValueAtReturn" or "ForAll" or "Exists")
                        throw new ContractNotRead($"Contract.{member} is not supported - Axiom checks what holds at one moment, not across two");

                    read = new Member(at, read, member);
                    continue;
                }

                if (Takes("("))
                {
                    var arguments = new List<Argument>();
                    if (!Takes(")"))
                    {
                        do arguments.Add(new Argument(null, Implication()));
                        while (Takes(","));
                        Expect(")");
                    }

                    read = new Call(at, read, arguments);
                    continue;
                }

                if (Takes("["))
                {
                    var key = Implication();
                    if (Peek().Text == ":") throw new ContractNotRead("a slice is not supported");
                    Expect("]");
                    read = new ElementAccess(at, read, key);
                    continue;
                }

                return read;
            }
        }

        /// <summary>A generic method's type arguments - Result&lt;int&gt; - which say nothing a check needs.</summary>
        private void SkipTypeArguments()
        {
            if (!Takes("<")) return;
            var depth = 1;
            while (depth > 0)
            {
                if (Peek().Kind == TokenKind.End) throw new ContractNotRead("a type's `<` is never closed");
                if (Takes("<")) depth++;
                else if (Takes(">")) depth--;
                else _next++;
            }
        }

        private Expr Primary()
        {
            var token = tokens[_next];

            switch (token.Kind)
            {
                case TokenKind.Number:
                    _next++;
                    return Number(token.Text);

                case TokenKind.Text:
                    _next++;
                    return new Literal(at, LiteralKind.Text, token.Text);

                case TokenKind.Symbol when token.Text == "(":
                    _next++;
                    var inside = Implication();
                    if (Peek().Text == ",") throw new ContractNotRead("a tuple is not supported");
                    Expect(")");
                    return inside;

                case TokenKind.Word:
                    _next++;
                    return Word(token.Text);

                default:
                    throw new ContractNotRead(token.Kind == TokenKind.End ? "it ends too soon" : $"`{token.Text}` is not something Axiom reads at that place");
            }
        }

        private Expr Word(string word)
        {
            switch (word)
            {
                case "True" when IsPython:
                case "true" when !IsPython:
                    return new Literal(at, LiteralKind.Boolean, true);
                case "False" when IsPython:
                case "false" when !IsPython:
                    return new Literal(at, LiteralKind.Boolean, false);
                case "None" when IsPython:
                case "null" when !IsPython:
                    return new Literal(at, LiteralKind.Null, null);
                case @"\result" when syntax == ContractSyntax.Jml:
                    return new Name(at, ResultName);
                case "lambda" when IsPython:
                    throw new ContractNotRead("a lambda inside the contract is not supported");
                case "OLD" when IsPython:
                    throw new ContractNotRead("OLD - a value from before the call - is not supported; Axiom checks what holds at one moment");
                case "if" or "else" or "for" or "and" or "or" or "not" or "in" or "is" when IsPython:
                    throw new ContractNotRead($"`{word}` is not something Axiom reads at that place");
            }

            if (word.StartsWith('\\'))
            {
                throw new ContractNotRead(word switch
                {
                    @"\old" or @"\pre" => $"{word} - a value from before the call - is not supported; Axiom checks what holds at one moment",
                    @"\forall" or @"\exists" or @"\sum" or @"\product" or @"\num_of" or @"\max" or @"\min" => $"{word}, which speaks of many values at once, is not supported",
                    _ => $"{word} is not supported",
                });
            }

            return new Name(at, renamed.TryGetValue(word, out var other) ? other : word);
        }

        private Literal Number(string written)
        {
            var digits = written.Replace("_", "", StringComparison.Ordinal);

            if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                var hex = digits[2..].TrimEnd('L', 'l', 'u', 'U');
                return BigInteger.TryParse("0" + hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var fromHex)
                    ? Whole(fromHex)
                    : throw new ContractNotRead($"`{written}` is not a number Axiom reads");
            }

            var real = digits.IndexOfAny(['.', 'e', 'E']) >= 0 || digits.EndsWith('f') || digits.EndsWith('F') || digits.EndsWith('d') || digits.EndsWith('D') && !IsPython;
            var plain = digits.TrimEnd('L', 'l', 'f', 'F', 'd', 'D', 'm', 'M', 'u', 'U');

            if (!real && BigInteger.TryParse(plain, NumberStyles.None, CultureInfo.InvariantCulture, out var whole)) return Whole(whole);
            if (real && double.TryParse(plain, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return new Literal(at, LiteralKind.Real, number);
            throw new ContractNotRead($"`{written}` is not a number Axiom reads");
        }

        private Literal Whole(BigInteger value) =>
            value >= long.MinValue && value <= long.MaxValue ? new Literal(at, LiteralKind.Integer, (long)value) : new Literal(at, LiteralKind.Integer, value);
    }
}
