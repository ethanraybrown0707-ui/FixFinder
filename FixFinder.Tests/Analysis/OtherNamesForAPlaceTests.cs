using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>
/// References - C++'s <c>int &amp;first = marks[0]</c> and <c>for (auto &amp;mark : marks)</c>, C#'s <c>ref int same = ref number</c> - are other
/// names for a variable, a list's item, a field, or what a pointer points at: what is given to one is given to the other, and nothing
/// is said as if they were two. The mistakes beside them are still found.
/// </summary>
public class OtherNamesForAPlaceTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("a.cpp", """
        #include <cmath>
        #include <cstdio>
        #include <vector>
        #include <map>
        #include <string>

        void halve(std::vector<double> &all) {
            for (auto &one : all) {
                one = one + 1;
                one /= 2;
            }
        }

        double copies(std::vector<double> all) {
            for (auto one : all) {
                one /= 2;
            }
            return all[0];
        }

        void named(std::map<std::string, int> &all) {
            for (auto &[key, count] : all) {
                count = 0;
            }
        }

        double started(double given) {
            double most = NAN;
            double least(0);
            float grid[2][2], other[3], total;
            most = given * 2;
            least = given / 2;
            total = 1;
            return most + least + total;
        }

        double wasted(double given) {
            double most = given * 3;
            most = given * 2;
            return most;
        }

        int main() {
            std::vector<double> all = {3, 5};
            halve(all);
            printf("%g %g %g\n", all[0], copies(all), started(2) + wasted(1));
            std::map<std::string, int> counted = {{"a", 4}};
            named(counted);
            printf("%d\n", counted["a"]);
        }
        """, "value-never-read@16 overwritten-before-read@38")]
    [InlineData("b.c", """
        #include <math.h>
        #include <stdio.h>
        #define SIZE 3

        int sized(int many) {
            float first[SIZE][SIZE], second, third[SIZE][SIZE], fourth;
            int plain[SIZE], loose[many];
            double least = NAN, most = INFINITY;
            first[0][0] = 1;
            second = first[0][0];
            least = second;
            most = second + 1;
            return (int)(least + most);
        }

        int main(void) { printf("%d\n", sized(2)); return 0; }
        """, "")]
    [InlineData("c.cpp", """
        #include <cstdio>
        #include <vector>

        int items() {
            std::vector<int> all = {1, 2};
            for (auto &one : all) one = 0;
            if (all[0] == 1) return 1;
            int total = 10;
            return total / (all[1] - 2);
        }

        int place() {
            int all[2] = {1, 2};
            int &first = all[0];
            first = 5;
            if (all[0] == 1) return 1;
            int *second = &all[1];
            *second = 7;
            if (all[1] == 2) return 2;
            return 3;
        }

        int inside() {
            std::vector<int> all = {1, 2};
            int seen = 0;
            for (int &one : all) {
                one = 3;
                if (all[0] == 1 && all[1] == 2) return 1;
                seen += one;
            }
            return seen;
        }

        int lists() {
            std::vector<std::vector<int>> all = {{1}, {2}};
            for (auto &one : all) one.push_back(4);
            if (all[0].size() == 1) return 1;
            for (auto one : all) one.clear();
            if (all[0].size() == 0) return 2;
            return 3;
        }

        int main() { printf("%d %d %d %d\n", items(), place(), inside(), lists()); }
        """, "")]
    [InlineData("d.cpp", """
        #include <cstdio>
        #include <vector>
        #include <string>

        struct Pair { int left; int right; };

        int element() {
            int all[2] = {1, 2};
            int &first = all[0];
            all[0] = 5;
            if (first == 1) return 1;
            return first;
        }

        int pointed() {
            int number = 1;
            int *where = &number;
            int &same = *where;
            *where = 6;
            if (same == 1) return 1;
            number = 7;
            if (same == 6) return 2;
            return same;
        }

        int field() {
            Pair both = {1, 2};
            int &left = both.left;
            both.left = 8;
            if (left == 1) return 1;
            left = 9;
            if (both.left == 8) return 2;
            return both.left;
        }

        int item() {
            std::vector<int> all = {1, 2};
            for (int &one : all) {
                one = 3;
                all[0] = 4;
                all[1] = 4;
                if (one == 3) return 1;
            }
            return all[0];
        }

        int constant() {
            std::vector<int> all = {1, 2};
            const int &first = all.front();
            all[0] = 11;
            if (first == 1) return 1;
            return first;
        }

        int bound() {
            Pair both = {1, 2};
            auto &[left, right] = both;
            left = 12;
            right = 1;
            return both.left;
        }

        int letters() {
            std::string word = "ab";
            char &first = word[0];
            first = 'z';
            for (char &letter : word) letter = 'q';
            if (word == "ab") return 1;
            return word[0];
        }

        int main() { printf("%d %d %d %d %d %d %d\n", element(), pointed(), field(), item(), constant(), bound(), letters()); }
        """, "")]
    [InlineData("h.cpp", """
        #include <vector>
        #include <string>

        int one(int total) {
            int number = 0;
            int &same = number;
            same = 4;
            return total / number;
        }

        int two(int total) {
            int number = 4;
            int &same = number;
            same = 0;
            return total / number;
        }

        int three(int total) {
            std::vector<int> all = {1, 0};
            return total / all[1];
        }

        int four(int total) {
            std::vector<int> all = {1, 0};
            for (int &each : all) each = 3;
            return total / all[1];
        }

        int five(int total) {
            int all[2] = {1, 0};
            int &second = all[1];
            second = 3;
            return total / all[1];
        }

        int six(int total) {
            int all[2] = {1, 0};
            int &second = all[1];
            all[1] = 3;
            return total / second;
        }

        int seven(int total) {
            int number = 0;
            int *where = &number;
            int &same = *where;
            number = 3;
            return total / same;
        }

        int eight(int total, bool wide) {
            int first = 0, second = 0;
            int &either = wide ? first : second;
            either = 3;
            if (wide) return total / first;
            return total / second;
        }

        int nine(std::vector<std::vector<int>> all) {
            auto &row = all[0];
            if (row.empty()) row.push_back(3);
            return 10 / (int)row.size();
        }

        int ten(std::vector<std::vector<int>> all) {
            int most = 0;
            for (auto &row : all) {
                if (row.empty()) row.push_back(3);
                most += 10 / (int)row.size();
            }
            for (const auto &row : all) most += 10 / (int)row.size();
            return most;
        }
        """, "division-by-zero@15")]
    [InlineData("j.cpp", """
        #include <cstdio>
        #include <map>
        #include <string>
        #include <vector>

        struct Tank { int left; int size; };

        int eleven() {
            int count = 0;
            int &same = count;
            while (count < 10) same++;
            return count;
        }

        int twelve(Tank &tank) {
            int &left = tank.left;
            while (left > 0) tank.left--;
            return left;
        }

        int thirteen() {
            int count = 0;
            int &same = count;
            while (same < 10) count += 2;
            return count;
        }

        int fourteen() {
            std::map<std::string, int> counted;
            int &many = counted["a"];
            many = 3;
            if (counted.size() == 0) return 1;
            return 10 / counted.size();
        }

        int fifteen() {
            std::map<std::string, int> counted;
            int many = counted["a"];
            if (counted.size() == 0) return 1;
            return many;
        }

        int sixteen(std::vector<int> all) {
            int &first = all[0];
            if (first == 0) return 1;
            return 10 / first;
        }

        int seventeen(std::vector<int> all) {
            for (int &one : all) {
                if (one != 0) continue;
                one = 1;
                return 10 / one;
            }
            return 0;
        }

        int eighteen(std::vector<int> all) {
            int most = 0;
            for (const int &one : all) {
                if (one == 0) most = 10 / one;
            }
            return most;
        }

        int nineteen(int first, int second, int which) {
            int &chosen = which > 0 ? first : second;
            chosen = 4;
            if (first == 4 && second == 4) return 1;
            return 2;
        }

        int main() {
            Tank tank = {3, 4};
            printf("%d %d %d %d %d\n", eleven(), twelve(tank), thirteen(), fourteen(), fifteen());
            printf("%d %d %d\n", sixteen({2, 3}), seventeen({0, 3}), nineteen(1, 2, 1));
        }
        """, "")]
    [InlineData("e.cs", """
        using System;

        static class Refs
        {
            static int Element()
            {
                int[] all = { 1, 2 };
                ref int first = ref all[0];
                first = 5;
                return all[0];
            }

            static int Seen()
            {
                int[] all = { 1, 2 };
                ref int first = ref all[0];
                all[0] = 6;
                if (first == 1) return 1;
                return first;
            }

            static int Items()
            {
                int[] all = { 1, 2 };
                foreach (ref int one in all.AsSpan())
                {
                    one = 7;
                }
                if (all[0] == 1) return 1;
                return all[0];
            }

            static int Same()
            {
                int number = 1;
                ref int same = ref number;
                same = 8;
                if (number == 1) return 1;
                return number;
            }

            static void Main() => Console.WriteLine($"{Element()} {Seen()} {Items()} {Same()}");
        }
        """, "never-true@38")]
    [InlineData("i.cs", """
        using System;

        static class Shared
        {
            static int One(int total)
            {
                int number = 0;
                ref int same = ref number;
                same = 4;
                return total / number;
            }

            static int Two(int total)
            {
                int number = 4;
                ref int same = ref number;
                same = 0;
                return total / number;
            }

            static int Three(int total)
            {
                int[] all = { 1, 0 };
                return total / all[1];
            }

            static int Four(int total)
            {
                int[] all = { 1, 0 };
                foreach (ref int each in all.AsSpan()) each = 3;
                return total / all[1];
            }

            static int Five(int total)
            {
                int[] all = { 1, 0 };
                ref int second = ref all[1];
                second = 3;
                return total / all[1];
            }

            static int Six(int total)
            {
                int[] all = { 1, 0 };
                ref int second = ref all[1];
                all[1] = 3;
                return total / second;
            }

            static int Seven(int total)
            {
                int first = 0, second = 5;
                ref int same = ref first;
                same = ref second;
                same = 0;
                return total / first + total / second;
            }

            static void Main() => Console.WriteLine($"{One(8)} {Four(9)} {Five(9)} {Six(9)}");
        }
        """, "division-by-zero@18 division-by-zero@24")]
    [InlineData("k.cs", """
        using System;

        static class Loops
        {
            static int One()
            {
                int count = 0;
                ref int same = ref count;
                while (count < 10) same++;
                return count;
            }

            static int Two(int[] all)
            {
                ref int first = ref all[0];
                while (first > 0) all[0]--;
                return first;
            }

            static int Three(int total)
            {
                int first = 0, second = 5;
                ref int same = ref first;
                same = ref second;
                same = 3;
                return total / second + first;
            }

            static int Four(int total)
            {
                int count = 0;
                while (count < 10) total++;
                return total;
            }

            static int Five(int[] all)
            {
                foreach (ref readonly int one in all.AsSpan())
                {
                    if (one == 0) return 10 / one;
                }
                return 0;
            }

            static void Main() => Console.WriteLine($"{One()} {Two(new[] { 3, 2 })} {Three(6)}");
        }
        """, "loop-never-ends@32 division-by-zero@40")]
    public async Task OnlyWhatIsWrongIsFound(string file, string code, string expected)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        IrProgram program = file.EndsWith(".cs", StringComparison.Ordinal) ? await CSharpFrontend.ReadAsync([path]) : await CFrontend.ReadAsync([path]);

        Assert.Empty(program.Problems);
        var found = AbstractChecks.Run(program, new SourceText()).OrderBy(finding => finding.Span.Line).Select(finding => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line}");
        Assert.Equal(expected, string.Join(" ", found));
    }
}
