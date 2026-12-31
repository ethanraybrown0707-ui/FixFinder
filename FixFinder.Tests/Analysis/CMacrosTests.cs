using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;

namespace FixFinder.Tests;

/// <summary>
/// SWAP(a, b) reads like a call and can change both: what a macro does is read from its text. What each program here prints was read from
/// gcc 13.2, and nothing Axiom says of one goes against it.
/// </summary>
public class CMacrosTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("m.c", """
        #include <stdio.h>
        #include <stdlib.h>
        #define SWAP(a, b) do { int t = a; a = b; b = t; } while (0)
        #define CLEAR(x) x = 0
        #define NEXT(p) ((p) = (p)->next)
        #define CEIL(a, b) (((a) / (b)) + ((a) % (b) != 0))
        #define FREE(p) do { free(p); (p) = NULL; } while (0)
        #define ALLOC(p, n) if (((p) = malloc(n)) == NULL) exit(1)
        #define EACH(i, n) for (i = 0; i < n; i++)
        struct node { int data; struct node *next; };
        int one(void) {
            int left = 1, right = 0;
            SWAP(left, right);
            if (left == 1) return 1;
            return 10 / right;
        }
        int two(int given) {
            int many = 5;
            if (given) CLEAR(many);
            if (many == 0) return 7;
            return 3;
        }
        int three(void) {
            char *text = NULL;
            ALLOC(text, 10);
            text[0] = 'a';
            int first = text[0];
            FREE(text);
            if (text == NULL) return first;
            return 0;
        }
        int four(struct node *at) {
            int seen = 0;
            while (at != NULL) { seen++; NEXT(at); }
            return seen;
        }
        int five(int kk) {
            int many = 4;
            int parts = CEIL(many, 2);
            if (many == 4) return parts;
            return kk;
        }
        int six(void) {
            int i = 9, total = 0;
            EACH(i, 3) total += i;
            if (i == 9) return 1;
            return total;
        }
        int main(void) {
            struct node last = { 1, NULL }, first = { 2, &last };
            printf("%d %d %d %d %d %d\n", one(), two(1), three(), four(&first), five(2), six());
            return 0;
        }
        """, "always-true@40")]
    [InlineData("n.c", """
        #include <stdio.h>
        #include <stdlib.h>
        #include <string.h>
        struct node { int data; struct node *next; };
        #define CHECK(test) if (!(test)) return -1
        #define STOP_IF(test) do { if (test) { puts("stopped"); exit(3); } } while (0)
        #define list_for_each(at, head) for (at = (head); at != NULL; at = at->next)
        #define FOREVER for (;;)
        #define LEAVE_AT(n, last) if ((n) == (last)) break
        #define COUNT() (counted++)
        #define RESET counted = 0
        #define SMALLER(a, b) ((a) < (b) ? (a) : (b))
        #define WRONG_MIN(a, b) ((a) > (b) ? (a) : (b))
        #define PUSH(head, given) do { struct node *fresh = malloc(sizeof *fresh); fresh->data = given; fresh->next = head; head = fresh; } while (0)
        #define SET_FIELD(which, given) (which).data = (given)
        #define TWICE(n) /* doubles
                            it */ ((n) * 2)
        #define WHERE "http://a.b" /* not a comment inside */
        #define WHEN(test) if (test)
        #define ORELSE else

        int first(struct node *head) {
            struct node *at = NULL;
            if (head != NULL) at = head;
            CHECK(at != NULL);
            return at->data;
        }
        int second(struct node *head) {
            struct node *at = NULL;
            if (head != NULL) at = head;
            STOP_IF(at == NULL);
            return at->data;
        }
        int third(struct node *head) {
            struct node *at = NULL;
            int total = 0;
            list_for_each(at, head) {
                total += at->data;
            }
            if (total == 0) return -1;
            return 100 / total;
        }
        int fourth(int last) {
            int n = 0;
            FOREVER {
                n++;
                LEAVE_AT(n, last);
            }
            return n;
        }
        int fifth(void) {
            int counted = 0;
            COUNT();
            COUNT();
            if (counted == 0) return -1;
            int before = counted;
            RESET;
            if (counted == 2) return -2;
            return before * 10 + counted;
        }
        int sixth(const int *all, int many) {
            if (all == NULL) many = 0;
            int total = 0;
            for (int i = 0; i < SMALLER(many, 4); i++) total += all[i];
            return total;
        }
        int seventh(const int *all, int many) {
            if (all == NULL) many = 0;
            int total = 0;
            for (int i = 0; i < WRONG_MIN(many, 4); i++) total += all[i];
            return total;
        }
        int eighth(void) {
            struct node *head = NULL;
            PUSH(head, 4);
            PUSH(head, 5);
            if (head == NULL) return -1;
            int found = head->data * 10 + head->next->data;
            struct node own = { 1, NULL };
            SET_FIELD(own, 0);
            if (own.data == 1) return -2;
            return found;
        }
        int ninth(int given) {
            int kind = 0;
            WHEN(given > 3) { kind = 1; } ORELSE { kind = 2; }
            if (kind == 0) return -1;
            WHEN(given > 9) kind = 5;
            if (kind == 5) return 50;
            return TWICE(kind) + (int)strlen(WHERE);
        }
        int main(void) {
            struct node last = { 1, NULL }, start = { 4, &last };
            int all[] = { 1, 2, 3, 4, 5 };
            printf("%d %d %d %d %d\n", first(&start), first(NULL), second(&start), third(&start), third(NULL));
            printf("%d %d %d %d\n", fourth(3), fifth(), sixth(all, 5), sixth(NULL, 5));
            printf("%d %d %d %d\n", eighth(), ninth(2), ninth(5), ninth(10));
            return 0;
        }
        """, "null-used@70")]
    [InlineData("a.c", """
        #include <stdint.h>
        #include <stdlib.h>
        #define KK_MAX 64
        #define MIN(a, b) ((a) < (b) ? (a) : (b))
        int one(const uint8_t *key, uint8_t kk) {
            size_t i;
            int total = 0;
            if (key == NULL) { kk = 0; }
            kk = MIN(kk, KK_MAX);
            for (i = 0; i < kk; i++) total += key[i];
            return total;
        }
        int two(const uint8_t *key, uint8_t kk) {
            size_t i;
            int total = 0;
            if (key == NULL) { kk = 0; }
            for (i = 0; i < kk; i++) total += key[i];
            return total;
        }
        int three(const uint8_t *message, size_t len, const uint8_t *key, uint8_t kk) {
            size_t i;
            int total = 0;
            if (message == NULL) { len = 0; }
            if (key == NULL) { kk = 0; }
            kk = MIN(kk, KK_MAX);
            for (i = 0; i < kk; i++) total += key[i];
            for (i = 0; i < len; i++) total += message[i];
            return total;
        }
        int four(const uint8_t *message, size_t len, const uint8_t *key, uint8_t kk) {
            uint64_t long_hold;
            size_t i;
            int total = 0;
            if (message == NULL) { len = 0; }
            if (key == NULL) { kk = 0; }
            kk = MIN(kk, KK_MAX);
            int *blocks = calloc(len, sizeof(int));
            if (blocks == NULL) { return 0; }
            for (i = 0; i < kk; i++)
            {
                long_hold = key[i];
                long_hold <<= 8 * (i % 8);
                blocks[0] |= long_hold;
            }
            int has_key = kk > 0 ? 1 : 0;
            for (i = 0; i < len; i++)
            {
                long_hold = message[i];
                blocks[i] |= long_hold;
            }
            total = blocks[0];
            free(blocks);
            return total + has_key;
        }
        """, "")]
    public async Task NothingIsSaidThatAMacroMakesUntrue(string file, string code, string expected)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        var program = await CFrontend.ReadAsync([path]);

        Assert.Empty(program.Problems);
        var found = AbstractChecks.Run(program, new SourceText()).OrderBy(finding => finding.Span.Line).Select(finding => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line}");
        Assert.Equal(expected, string.Join(" ", found));
    }

    [Theory]
    [InlineData("#define TWICE(n) ((n) * 2)", "TWICE", "")]
    [InlineData("#define SWAP(a, b) do { int t = a; a = b; b = t; } while (0)", "SWAP", "sets 0, 1; sets t unseen")]
    [InlineData("#define NEXT(p) ((p) = (p)->next)", "NEXT", "sets 0")]
    [InlineData("#define READ(x) scanf(\"%d\", &(x))", "READ", "sets 0")]
    [InlineData("#define BOTH(a, b) ((a) & (b))", "BOTH", "")]
    [InlineData("#define FIRST(list) (list)->items[0] = 0", "FIRST", "sets 0")]
    [InlineData("#define COUNT() (counted++)", "COUNT", "sets counted unseen")]
    [InlineData("#define CHECK(test) if (!(test)) return -1", "CHECK", "leaves")]
    [InlineData("#define EACH(i, n) for (i = 0; i < (n); i++)", "EACH", "sets 0; begins ALoop")]
    [InlineData("#define WHEN(test) if (test)", "WHEN", "begins ACondition")]
    [InlineData("#define ONCE(work) do { work; } while (0)", "ONCE", "")]
    [InlineData("#define LAST(n) if ((n) == 9) break", "LAST", "breaks")]
    [InlineData("#define MIN(a, b) ((a) < (b) ? (a) : (b))", "MIN", "chooses min")]
    [InlineData("#define MIN(a, b) ((a) > (b) ? (a) : (b))", "MIN", "chooses max")]
    [InlineData("#define LARGER(a, b) (a <= b ? b : a)", "LARGER", "chooses max")]
    [InlineData("#define SWAP(a, b) do { int t = a; a = b; b = t; } while (0)\n#define FLIP(pair) SWAP(pair.x, pair.y)", "FLIP", "sets 0; sets t unseen")]
    [InlineData("#define FIELD(name) which.name ## _count", "FIELD", "sets all")]
    [InlineData("int x;", "UNKNOWN_MACRO", "sets all; leaves")]
    [InlineData("int x;", "g_return_if_fail", "sets all; leaves")]
    [InlineData("int x;", "WEXITSTATUS", "")]
    [InlineData("int x;", "MAX", "chooses max")]
    [InlineData("int x;", "printf", null)]
    public void WhatAMacroDoesIsReadFromItsText(string code, string name, string? expected)
    {
        var lexer = new CLexer(code + "\n", cpp: false, onlyC: true);
        lexer.Tokens();
        var effect = lexer.Macros.Of(name);

        string[]? said = effect is null ? null :
        [
            .. effect.Sets.Count > 8 ? ["sets all"] : effect.Sets.Count > 0 ? new[] { $"sets {string.Join(", ", effect.Sets.Order())}" } : [],
            .. effect.SetsUnseen.Count > 0 ? new[] { $"sets {string.Join(", ", effect.SetsUnseen)} unseen" } : [],
            .. effect.Leaves ? new[] { "leaves" } : [], .. effect.Breaks ? new[] { "breaks" } : [],
            .. effect.Begins != MacroBegins.Nothing ? new[] { $"begins {effect.Begins}" } : [], .. effect.Chooses is { } which ? new[] { $"chooses {which}" } : [],
        ];
        Assert.Equal(expected, said is null ? null : string.Join("; ", said));
    }

    /// <summary>A comment within a macro's text ends where it ends, and // within a text begins none.</summary>
    [Theory]
    [InlineData("#define TWO /* the\n number */ 2\nint x = TWO;", "int x = 2 ;")]
    [InlineData("#define PAGE \"http://a.b\" // where\nint x = f(PAGE);", "int x = f ( http://a.b ) ;")]
    [InlineData("#define ADD(a, b) \\\n  ((a) + \\\n   (b))\nint x;", "int x ;")]
    public void WhatFollowsAMacroIsReadFromTheRightPlace(string code, string expected)
    {
        var tokens = new CLexer(code, cpp: false, onlyC: true).Tokens();

        Assert.Equal(expected, string.Join(" ", tokens.SkipLast(1).Select(token => token.Kind == CTokenKind.Text ? token.Value : token.Text)));
        Assert.Equal(code.Count(letter => letter == '\n') + 1, tokens[0].Line);
    }
}
