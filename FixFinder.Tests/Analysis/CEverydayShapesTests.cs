using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>
/// The shapes that the 801 files of TheAlgorithms' C and C++ have and Axiom's reader could not take in: a cast to a type of the library's,
/// "%" PRIu64, ::tolower, new int[count](), a and b. Both programs were built with gcc 13.2 and run to their end, so nothing is said of them.
/// </summary>
public class CEverydayShapesTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram> Read(string code, string file)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await CFrontend.ReadAsync([path]);
    }

    [Theory]
    [InlineData("a.cpp", """
        #include <algorithm>
        #include <array>
        #include <cassert>
        #include <cctype>
        #include <complex>
        #include <cstdarg>
        #include <cstdint>
        #include <cstdio>
        #include <cstdlib>
        #include <functional>
        #include <iostream>
        #include <limits>
        #include <map>
        #include <memory>
        #include <optional>
        #include <string>
        #include <utility>
        #include <vector>
        using namespace std::string_literals;
        constexpr int64_t FAR = std::numeric_limits<int64_t>::max();
        std::vector<std::vector<int64_t>> table(10, std::vector<int64_t>(10, -1));
        std::map<std::string, int> prices = {{"tea", 2}, {"milk", 3}};
        int counted = 0;
        namespace shapes {
        struct Point { int x; int y; };
        enum class Color { Red, Green };
        }  // namespace shapes
        struct Box { int width{0}; int height = 0; };
        template <typename T, int N> int length_of(T (&items)[N]) { return N; }
        template <typename S, typename T> bool in_order(const S &one, const T &other) { return one < other; }
        template <typename T> class Stack {
         public:
            explicit Stack(std::size_t room) : items(room), used(0) {}
            Stack(const Stack &) = delete;
            Stack &operator=(const Stack &) = delete;
            ~Stack() = default;
            void push(T &&item) { items[used++] = std::move(item); }
            [[nodiscard]] bool empty() const noexcept { return used == 0; }
            T pop();
         private:
            std::vector<T> items;
            std::size_t used;
        };
        template <typename T> T Stack<T>::pop() { assert(!empty() and used > 0); return items[--used]; }
        struct Graph {
            using Edges = std::vector<std::pair<int, int>>;
            Graph(unsigned int many, Edges&& given) : vertices(many), edges(std::move(given)) {}
            unsigned int vertices;
            Edges edges;
        };
        int by_size(const void *one, const void *other) { return *(const int *)one - *(const int *)other; }
        int sum_of(int many, ...) {
            va_list rest;
            va_start(rest, many);
            int total = 0;
            for (int i = 0; i < many; i++) total += va_arg(rest, int);
            va_end(rest);
            return total;
        }
        auto twice(int n) -> int { return n * 2; }
        int first() {
            std::string text = "ABC";
            std::transform(text.begin(), text.end(), text.begin(), ::tolower);
            return static_cast<int>(text[0]);
        }
        int second() {
            int least = std::numeric_limits<int>::max();
            for (int each : {4, 2, 9}) if (each < least) least = each;
            if (least == std::numeric_limits<int>::max()) return -1;
            return least;
        }
        int third() {
            int *hole = new int[4]();
            int **rows = new int *[2]();
            rows[0] = hole;
            int kept = hole[1] + (rows[1] == nullptr ? 1 : 0);
            delete[] rows;
            delete[] hole;
            return kept;
        }
        int fourth(int a, int b) {
            if (a >= 0 and b >= 0 and not (a == b)) return 1;
            if (a < 0 or b < 0) return 2;
            return 3;
        }
        double fifth() {
            std::complex<double> made = std::complex<double>{1.0, 2.0};
            auto point = shapes::Point{3, 4};
            Box box{5, 6};
            return made.real() + point.x + box.width;
        }
        int sixth() {
            int marks[] = {5, 3, 8};
            qsort(marks, 3, sizeof(int), (int (*)(const void *, const void *))by_size);
            std::sort(marks, marks + 3, in_order<int, int>);
            return marks[0] * 10 + length_of(marks);
        }
        int seventh(int n) {
            using Row = std::array<std::array<int, 3>, 3>;
            typedef unsigned long long whole;
            Row row{};
            whole big = 1'000'000ULL;
            row[1][1] = 0b101;
            auto [low, high] = std::minmax({n, 4});
            return row[1][1] + low + high + (int)(big / 1000000);
        }
        std::string eighth() {
            auto greeting = "hi "s + "there";
            const char *raw = R"(a "quoted" \n thing)";
            const wchar_t *wide = L"wide";
            return greeting + raw + (wide[0] == L'w' ? "!" : "?");
        }
        int ninth(std::optional<int> given) {
            if (auto found = prices.find("tea"); found != prices.end()) return found->second;
            if (given) return *given;
            return given.value_or(7);
        }
        int tenth() {
            std::function<int(int)> add = [offset = 3](int n) mutable { offset += 1; return n + offset; };
            auto kept = std::make_unique<int[]>(5);
            std::unique_ptr<shapes::Point> point(new shapes::Point{1, 2});
            kept[0] = add(1);
            int counted = 4;
            ::counted = 9;
            try {
                if (kept[0] > 100) throw std::runtime_error("too large");
            } catch (const std::exception &error) {
                return -1;
            } catch (...) {
                return -2;
            }
            switch (auto color = shapes::Color::Green; color) {
                case shapes::Color::Red: { return 0; }
                case shapes::Color::Green: return kept[0] + point->y + counted + ::counted;
            }
            return 0;
        }
        int eleventh(const std::vector<int> &marks) {
            int most = 0;
            for (typename std::vector<int>::const_iterator at = marks.begin(); at != marks.end(); ++at) most = std::max<int>(most, *at);
            for (std::size_t i = 0, n = marks.size(); i < n && most < 100; ++i) most += (int)marks[i];
            do { --most; } while (most > 50);
            return most;
        }
        int fifteenth();
        int main() {
            Stack<int> stack(4);
            stack.push(5);
            Graph graph(2, {{0, 1}});
            std::cout << first() << ' ' << second() << ' ' << third() << ' ' << fourth(1, 2) << ' ' << fifth() << ' ' << sixth() << ' ' << seventh(9) << '\n';
            std::cout << eighth() << ' ' << ninth({}) << ' ' << tenth() << ' ' << eleventh({3, 60}) << ' ' << stack.pop() << ' ' << graph.edges.size() << ' ' << sum_of(2, 3, 4) << ' ' << twice(4) << ' ' << fifteenth() << '\n';
            return 0;
        }
        template <typename X> struct Tree { void init() { made++; } int made = 0; };
        template <typename X> struct Heavy : Tree<X> { void init() { Tree<X>::init(); std::vector<X>(3); } };
        int twelfth() { Heavy<int> heavy; heavy.init(); return heavy.made; }
        template <typename X> struct Kept { static std::vector<X> all; static int many; };
        template <typename X> std::vector<X> Kept<X>::all(4);
        template <typename X> int Kept<X>::many = 0;
        template <typename X> int kept_of() { Kept<X>::all[1] = 5; Kept<X>::many += 2; Kept<X>::many++; typename std::vector<X>::iterator at = Kept<X>::all.begin(); return Kept<X>::many + *(at + 1); }
        int thirteenth() { return kept_of<int>(); }
        inline namespace later { int fourteenth() { return 14; } }
        namespace shape = shapes;
        struct List {
            struct Node;
            List() : head(nullptr), size(0) {}
            ~List() { while (Node *at = head) { head = at->next; delete at; } }
            void add(int data) { head = new Node(data, head); size++; }
            int total() const {
                int sum = 0;
                for (const Node *at = head; at != nullptr; at = at->next) sum += at->data;
                return sum;
            }
            template <typename Work> void each(Work work) { for (Node *at = head; at; at = at->next) work(at->data); }
            operator bool() const { return size > 0; }
            explicit operator int() const { return size; }
            friend bool operator==(const List &one, const List &other) { return one.total() == other.total(); }
            int count() const &;
            class Reader final {
             public:
                explicit Reader(const List &list) : at(list.head) {}
                int next() { int kept = at->data; at = at->next; return kept; }
                bool more() const noexcept { return at != nullptr; }
             private:
                const Node *at;
            };
            struct Node {
                int data;
                Node *next;
                Node(int data, Node *next) : data(data), next(next) {}
            };
         private:
            Node *head;
            int size;
        };
        int List::count() const & { return size; }
        std::vector<int> &filled(std::vector<int> &marks) { marks.push_back(4); return marks; }
        template <> int kept_of<short>() { return 2; }
        std::vector<std::string> shapes_of(int n);
        std::vector<std::string> shapes_of(int n) { return std::vector<std::string>(n, "x"); }
        int (*chosen)(int) = nullptr;
        auto doubled = [](int n) { return n * 2; };
        template <int N, bool Large = (N > 9)> int large() { return Large ? 1 : 0; }
        int fifteenth() {
            List list;
            list.add(3);
            list.add(4);
            int seen = 0;
            list.each([&seen](int data) { seen += data; });
            List::Reader reader(list);
            while (reader.more()) seen += reader.next();
            chosen = [](int n) { return n + 1; };
            std::vector<int> marks;
            return seen + list.count() + chosen(1) + static_cast<int>(filled(marks).size()) + large<12>() + doubled(2) + (list ? 1 : 0);
        }
        """, "length_of in_order push empty pop by_size sum_of twice first second third fourth fifth sixth seventh eighth ninth tenth eleventh main init twelfth kept_of thirteenth fourteenth fifteenth Stack Graph List Reader Node add total each count next more filled shapes_of large")]
    [InlineData("b.c", """
        #include <inttypes.h>
        #include <iso646.h>
        #include <stdarg.h>
        #include <stdbool.h>
        #include <stdint.h>
        #include <stdio.h>
        #include <stdlib.h>
        #include <string.h>
        typedef struct { int width, height; } Box;
        struct node { int data; struct node *next; };
        typedef int (*comparing)(const void *, const void *);
        static int by_size(const void *one, const void *other) { return *(const int *)one - *(const int *)other; }
        static int rows_of(int (*rows)[3], int many) { int total = 0; for (int i = 0; i < many; i++) total += rows[i][0]; return total; }
        static int sum_of(int many, ...) {
            va_list rest;
            va_start(rest, many);
            int total = 0;
            while (many--) total += *va_arg(rest, int *);
            va_end(rest);
            return total;
        }
        static int first(void) {
            int marks[] = {5, 3, 8};
            qsort(marks, 3, sizeof (int), (int(*) (const void *, const void *)) by_size);
            qsort(marks, 3, sizeof *marks, (comparing) by_size);
            return marks[0];
        }
        static int second(size_t size) {
            int8_t *all = (int8_t *)calloc(size, sizeof(int8_t));
            if (!all) return -1;
            all[0] = (int8_t) size;
            int kept = all[0];
            free(all);
            return kept;
        }
        static void third(uint64_t large, uint8_t small) {
            printf("%" PRIu64 " <-> %" PRIu8 "\n", large, small);
            uint8_t typed = 0;
            sscanf("12", "%" SCNu8, &typed);
            printf("%d\n", typed);
        }
        static int fourth(int a, int b) {
            if (a > 0 and b > 0) return 1;
            if (not a or b == 2) return 2;
            return 3;
        }
        static int fifth(void) {
            typedef struct { int x; } Small;
            enum { NONE, SOME = 4 };
            Small small = { .x = SOME };
            Box box = (Box){ .width = 2, .height = 3 };
            int table[2][3] = {{1, 2, 3}, {4, 5, 6}};
            struct node *one = &(struct node){ .data = 6 };
            return small.x + box.width + rows_of(table, 2) + one->data;
        }
        static double sixth(int64_t large) {
            double half = (double)large / 2;
            return half + (int64_t)abs(-3) + (large > 2 ? 1.0 : 0.0);
        }
        int main(void) {
            int one = 1, two = 2;
            printf("%d %d %d %d %.1f %d\n", first(), second(4), fourth(1, 1), fifth(), sixth(7), sum_of(2, &one, &two));
            third(5, 6);
            return 0;
        }
        """, "by_size rows_of sum_of first second third fourth fifth sixth main")]
    public async Task AProgramOfThemIsReadWholeAndNothingIsSaidOfIt(string file, string code, string functions)
    {
        var program = await Read(code, file);

        Assert.Empty(program.Problems);
        var read = program.AllFunctions.Select(function => function.Name).ToHashSet();
        Assert.Empty(functions.Split(' ').Where(function => !read.Contains(function)));
        Assert.Empty(AbstractChecks.Run(program, new SourceText()).Select(finding => $"{finding.CheckId}@{finding.Span.Line}"));
    }

    /// <summary>What one expression is read as, said in the shape of the tree it makes.</summary>
    [Theory]
    [InlineData("a.cpp", "a >= 0 and not b", "(a >= 0) && !b")]
    [InlineData("a.cpp", "a or b xor 1", "a || (b ^ 1)")]
    [InlineData("a.cpp", "0b101", "5")]
    [InlineData("a.c", "0b101 + 0x1f", "5 + 31")]
    [InlineData("a.cpp", "(uint8_t)a", "cast to byte: a")]
    [InlineData("a.c", "(Ratio)a", "cast to Ratio: a")]
    [InlineData("a.c", "(Ratio *)a", "a pointer: a")]
    [InlineData("a.c", "(int (*)(const void *, const void *))a", "a pointer: a")]
    [InlineData("a.c", "(a) - b", "a - b")]
    [InlineData("a.c", "(a) * b", "a * b")]
    [InlineData("a.cpp", "::counted", "counted")]
    [InlineData("a.cpp", "std::max<int>(a, b)", "std.max(a, b)")]
    [InlineData("a.cpp", "a < b", "a < b")]
    [InlineData("a.cpp", "std::numeric_limits<int>::max()", "std.numeric_limits<int>.max()")]
    [InlineData("a.c", "va_arg(a, char *)", "va_arg(a, a type)")]
    [InlineData("a.c", "\"%\" PRIu64 \"\\n\"", "a text")]
    [InlineData("a.cpp", "\"abc\"s", "\"abc\"")]
    [InlineData("a.cpp", "L\"wide\"", "\"wide\"")]
    [InlineData("a.cpp", "R\"(a \"b\" \\n)\"", "\"a \"b\" \\n\"")]
    [InlineData("a.cpp", "R\"end(a)\" b)end\"", "\"a)\" b\"")]
    [InlineData("a.cpp", "L'w'", "119")]
    public async Task AnExpressionIsReadAsWhatItIs(string file, string written, string read)
    {
        var program = await Read($"long long shape(int a, int b) {{\n    return {written};\n}}\n", file);

        Assert.Empty(program.Problems);
        Assert.Equal(read, Said(Assert.IsType<Return>(Assert.Single(Assert.Single(program.Functions).Body)).Value!));
    }

    private static string Said(Expr expression) => expression switch
    {
        Name name => name.Identifier,
        Literal { Kind: LiteralKind.Text } text => $"\"{text.Value}\"",
        Literal literal => $"{literal.Value}",
        Unary { Operator: UnaryOperator.Not } not => $"!{Said(not.Operand)}",
        Binary binary => $"{InBrackets(binary.Left)} {Symbols[binary.Operator]} {InBrackets(binary.Right)}",
        Cast cast => $"cast to {cast.Type.Name}: {Said(cast.Value)}",
        Member member => $"{Said(member.Target)}.{member.MemberName}",
        Call call => $"{Said(call.Callee)}({string.Join(", ", call.Arguments.Select(argument => Said(argument.Value)))})",
        Opaque { Parts: [var part] } opaque => $"{opaque.What}: {Said(part)}",
        Opaque opaque => opaque.What,
        _ => expression.GetType().Name,
    };

    private static string InBrackets(Expr expression) => expression is Binary ? $"({Said(expression)})" : Said(expression);

    private static readonly Dictionary<BinaryOperator, string> Symbols = new()
    {
        [BinaryOperator.And] = "&&", [BinaryOperator.Or] = "||", [BinaryOperator.BitXor] = "^", [BinaryOperator.GreaterOrEqual] = ">=", [BinaryOperator.Less] = "<",
        [BinaryOperator.Add] = "+", [BinaryOperator.Subtract] = "-", [BinaryOperator.Multiply] = "*",
    };

    /// <summary>The number a limit of a type is, is known in C++ as INT_MAX is in C.</summary>
    [Theory]
    [InlineData("int", "max", "2147483647")]
    [InlineData("int", "min", "-2147483648")]
    [InlineData("std::int32_t", "lowest", "-2147483648")]
    [InlineData("short", "max", "32767")]
    [InlineData("int64_t", "max", "9223372036854775807")]
    [InlineData("unsigned char", "max", "255")]
    [InlineData("unsigned", "max", null)]
    [InlineData("long", "max", null)]
    [InlineData("double", "max", null)]
    public async Task ALimitOfATypeIsTheNumberItIs(string type, string which, string? number)
    {
        var program = await Read($"long long limit() {{ return std::numeric_limits<{type}>::{which}(); }}\n", "limit.cpp");
        var limit = Assert.IsType<Return>(Assert.Single(Assert.Single(program.Functions).Body)).Value!;

        Assert.Equal(number, NamedLimits.ValueOf(limit, SourceLanguage.Cpp)?.Value?.ToString());
        Assert.Equal(number is null, NamedLimits.IsNotSaid(limit, SourceLanguage.Cpp) && NamedLimits.ValueOf(limit, SourceLanguage.Cpp) is null);
    }
}
