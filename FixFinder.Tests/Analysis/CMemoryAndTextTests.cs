using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;

namespace FixFinder.Tests;

/// <summary>
/// Memory and text as C and C++ have them: a function of C's that is called delete, memory kept in a variable of the file's own, a pointer
/// made another type on its way, a string that is copied and changed where it is, and the 0 after its last letter. Right shapes draw
/// nothing, beside wrong ones that still draw what they should.
/// </summary>
public class CMemoryAndTextTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("a.c", """
        #include <stdio.h>
        #include <stdlib.h>

        struct Items { int *held; int size; };

        int *kept;
        static int *also;

        void delete(struct Items *items, int at) { items->held[at] = 0; }

        int shown(struct Items *items) {
            delete(items, 2);
            return items->size;
        }

        void grow(int size) {
            int *grown = malloc(size * sizeof(int));
            if (grown == NULL) return;
            grown[0] = 1;
            kept = grown;
            int *other = malloc(4);
            also = (int *) other;
            int *lost = malloc(8);
            if (lost != NULL) lost[0] = 2;
        }

        int freed(int *numbers) {
            free(numbers);
            return numbers[0];
        }

        int gap(size_t used, size_t size, unsigned many) {
            if (size - used < 0) return 1;
            return 100 / (int)many;
        }

        unsigned share(unsigned total, int people) {
            unsigned each = total * 3;
            return total / each;
        }
        """, "use-after-free@29 never-true@33")]
    [InlineData("b.cpp", """
        #include <stdio.h>
        #include <stdlib.h>

        struct Items { int *held; int size; };

        int *kept;
        static int *also;


        int shown(struct Items *items) {
            delete items;
            return items->size;
        }

        void grow(int size) {
            int *grown = malloc(size * sizeof(int));
            if (grown == NULL) return;
            grown[0] = 1;
            kept = grown;
            int *other = malloc(4);
            also = (int *) other;
            int *lost = malloc(8);
            if (lost != NULL) lost[0] = 2;
        }

        int freed(int *numbers) {
            free(numbers);
            return numbers[0];
        }

        int gap(size_t used, size_t size, unsigned many) {
            if (size - used < 0) return 1;
            return 100 / (int)many;
        }

        unsigned share(unsigned total, int people) {
            unsigned each = total * 3;
            return total / each;
        }
        """, "use-after-free@12 use-after-free@28 never-true@32")]
    [InlineData("d.c", """
        #include <stdlib.h>
        #include <string.h>
        struct Node { int *held; };
        int *made(void) {
            int *numbers = malloc(4);
            return (int *) numbers;
        }
        void put(struct Node *node) {
            char *room = malloc(4);
            node->held = (int *) room;
        }
        int lost(int many) {
            int *numbers = (int *) malloc(many * sizeof(int));
            if (numbers == NULL) return 0;
            numbers[0] = 1;
            return numbers[0];
        }
        int again(int many) {
            int *numbers = (int *) malloc(many * sizeof(int));
            if (!numbers) return 0;
            free((void *) numbers);
            return numbers[0];
        }
        int twice(int many) {
            int *numbers = (int *) malloc(many * sizeof(int));
            free(numbers);
            free(numbers);
            return 0;
        }
        int right(int many) {
            int *numbers = (int *) malloc(many * sizeof(int));
            if (numbers == NULL) return 0;
            int first = numbers[0] = 1;
            free(numbers);
            return first;
        }
        """, "use-after-free@22 double-free@27")]
    [InlineData("a.cpp", """
        #include <cmath>
        #include <cstring>
        #include <string>
        int one(const std::string &key, int total) {
            int size = key.size();
            return total % size;
        }
        int two(const std::string &key, int total) {
            size_t size = key.size();
            return total % size;
        }
        int three(const char *key, int total) {
            unsigned size = std::strlen(key);
            return total % size;
        }
        int four(const std::string &key, int total) {
            return total % key.size();
        }
        int five(unsigned total, unsigned size) {
            return total / size;
        }
        int six(unsigned total, unsigned size) {
            if (size == 0) total++;
            return total / size;
        }
        """, "division-by-zero@6 division-by-zero@10 division-by-zero@14 division-by-zero@17 division-by-zero@24")]
    [InlineData("d.cpp", """
        #include <cstdio>
        #include <cstring>
        #include <string>
        static const char *KEY = "abc";
        int one(std::string word, int at) {
            if ((int)word.size() == at) return word[at] == 0;
            return 5;
        }
        int two() {
            const char *word = "ab";
            if (word[2] == 0) return 1;
            std::string held = "ab";
            if (held[2] == 0) return 2;
            return 3;
        }
        int three() {
            std::string held = "ab";
            return held[3];
        }
        int four(int total) { return total % std::strlen(KEY); }
        int five(int total) { int size = std::strlen(KEY); return total / size; }
        int main() { printf("%d %d %d %d\n", one("ab", 2), two(), four(5), five(5)); }
        """, "index-out-of-range@18")]
    public async Task OnlyTheWrongShapeIsFound(string file, string code, string expected)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        var program = await CFrontend.ReadAsync([path]);

        Assert.Empty(program.Problems);
        var found = AbstractChecks.Run(program, new SourceText()).OrderBy(finding => finding.Span.Line).Select(finding => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line}");
        Assert.Equal(expected, string.Join(" ", found));
    }
}
