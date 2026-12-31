using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>
/// What a number becomes in a type that has no room for it, or none below 0. Each program was built and run, and says so where a test
/// in it came out true: what the analyses say is always true is one of those lines, and what they say never is, is not.
/// </summary>
public class NumbersOfATypeTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("i.c", """
        #include <stdio.h>
        #include <string.h>
        #include <stdint.h>

        int below(char c) {
            if (c < 0) return 1;
            return 0;
        }

        int narrow(int n) {
            uint8_t kept = n;
            if (kept == 44) return 1;
            unsigned whole = (unsigned) n;
            if (whole > 4000000000u) return 2;
            short few = n;
            if (few < 0) return 100 / (few + 5);
            return 0;
        }

        int main(void) {
            char c = -5;
            if (c < 0) puts("line 22");
            char letters[] = "\xe9t\xe9";
            if (letters[0] < 0) puts("line 24");
            if (c > 127) puts("line 25");
            uint8_t kept = 300;
            if (kept == 44) puts("line 27");
            short few = 70000;
            if (few == 4464) puts("line 29");
            int whole = 3000000000;
            if (whole < 0) puts("line 31");
            printf("%d %d %d %d\n", below(-5), narrow(300), narrow(-1), narrow(-65541 + 65536));
            unsigned char byte = c;
            if (byte == 251) puts("line 34");
            if ((unsigned char)c > 200) puts("line 35");
            if ((unsigned short)-1 == 65535) puts("line 36");
            return 0;
        }
        """, "22 27 29 31 34 35", "25")]
    [InlineData("h.c", """
        #include <stdio.h>
        #include <stdint.h>

        int main(void) {
            int mask = 0x1F, small = 0xAf, octal = 017;
            if (mask == 31) puts("line 6");
            if (small == 175) puts("line 7");
            if (octal == 15) puts("line 8");
            unsigned long long all = 0xFFFFFFFFFFFFFFFF;
            if (all == 0) puts("line 10");
            if (all < 5) puts("line 11");
            float half = 1.5f;
            if (half > 1.0F) puts("line 13");
            unsigned int most = 0xFFFFFFFFu;
            if (most > 5) puts("line 15");
            if (most + 1u == 0) puts("line 16");
            if (3u - 5u > 100) puts("line 17");
            if (1ull - 2 > 100) puts("line 18");
            int minus = -1;
            if (minus / 2u > 100) puts("line 20");
            if (minus / 2 > 100) puts("line 21");
            if (0xFul - 16 > 100) puts("line 22");
            return 0;
        }
        """, "6 7 8 13 15 17 18 20 22", "21")]
    [InlineData("e.cpp", """
        #include <cstdint>
        #include <cstdio>
        #include <cstring>
        #include <vector>

        int main() {
            unsigned a = 3, b = 5;
            if (a - b > 100) puts("line 8");
            int minus = -1;
            size_t size = 4;
            if (minus < size) puts("line 11");
            if (minus < strlen("abcd")) puts("line 12");
            if (minus < (int)size) puts("line 13");
            std::vector<int> none;
            if (none.size() - 1 > 100) puts("line 15");
            unsigned n = 3;
            if (-n > 100) puts("line 17");
            if (-n % 5 == 3) puts("line 18");
            if (minus / 2u > 100) puts("line 19");
            return 0;
        }

        int gap(unsigned first, unsigned second) {
            if (first - second < 0) return 1;
            if (first < second && first - second > 10) return 100 / (first - second);
            return 0;
        }

        int below(int i, unsigned count) {
            if (i < count) return i < 0 ? 1 : 2;
            if (i < 0) return 100 / (i + 1);
            return 3;
        }
        """, "8 13 17 19", "24")]
    [InlineData("k.cpp", """
        #include <cstdio>
        int first(double real) {
            int whole = real;
            if (whole != 0) return 0;
            if (real > 0.25) return 1;
            return 2;
        }
        int second(int n) {
            int same = n;
            if (same < 0) return 0;
            if (n < 0) return 1;
            return 2;
        }
        int main() {
            printf("%d %d %d\n", first(0.5), second(-1), second(1));
            unsigned char byte = 200;
            for (unsigned char i = 250; i >= 250; i++) byte = i;
            if (byte == 255) puts("line 18");
            unsigned long long total = 0;
            for (int i = 0; i < 3; i++) total += i;
            if (total > 2) puts("line 21");
            int down = 3;
            unsigned int left = 10;
            while (left - down > 0) left--;
            if (left == 3) puts("line 25");
            for (unsigned i = 3; i < 4; i--) byte = i;
            if (byte == 0) puts("line 27");
            return 0;
        }
        """, "", "11")]
    [InlineData("c.cpp", """
        #include <cstdio>
        #include <cstring>
        #include <string>
        #include <vector>

        int made() {
            std::string word = "";
            word.push_back('a');
            if (word.size() == 0) return 1;
            if (word == "") return 2;
            word.clear();
            if (word.empty()) return 3;
            return 0;
        }

        int copied() {
            std::vector<int> first = {1, 2};
            std::vector<int> second = first;
            first.clear();
            if (second.size() == 0) return 1;
            if (first.size() == 0) return 2;
            return 3;
        }

        int text() {
            std::string first = "ab";
            std::string second = first;
            first.clear();
            if (second.size() == 0) return 1;
            int at = second.find("z");
            if (at == -1) return 2;
            if (at < 0) return 3;
            return 4;
        }

        int part(const std::string &word) {
            if (word.size() - 1 < 0) return 1;
            char last = word.back();
            if (last == 'a') return 2;
            if (word.find("x") != std::string::npos) return 3;
            std::string held = word;
            held += 'b';
            if (held.length() == word.length()) return 4;
            held = "abc";
            held.erase(0, 1);
            if (held.length() == 3) return 5;
            if (held == "abc") return 6;
            return 7;
        }

        int main() {
            printf("%d %d %d %d %d\n", made(), copied(), text(), part("xya"), part("y"));
        }
        """, "", "29 37")]
    [InlineData("Fits.java", """
        public class Fits {
            static int narrow(int n) {
                byte kept = (byte) n;
                if (kept == 44) return 1;
                if (kept > 127) return 2;
                return 100 / (kept + 5);
            }

            public static void main(String[] args) {
                byte kept = (byte) 300;
                if (kept == 44) System.out.println("line 11");
                short few = (short) 70000;
                if (few == 4464) System.out.println("line 13");
                int whole = (int) 3000000000L;
                if (whole < 0) System.out.println("line 15");
                byte up = 127;
                up += 1;
                if (up == -128) System.out.println("line 18");
                char letter = (char) -1;
                if (letter == 65535) System.out.println("line 20");
                int cut = (int) 3.9;
                if (cut == 3) System.out.println("line 22");
                int large = (int) 5e9;
                if (large == 2147483647) System.out.println("line 24");
                byte small = (byte) 300.7;
                if (small == 44) System.out.println("line 26");
                for (byte i = 100; ; i++) {
                    if (i < 0) {
                        System.out.println("line 29");
                        break;
                    }
                }
                System.out.println(narrow(300) + " " + narrow(0) + " " + narrow(256));
            }
        }
        """, "11 13 18 20 22 26", "5")]
    [InlineData("Fits.cs", """
        using System;

        class Fits
        {
            static int Gap(uint first, uint second)
            {
                if (first < second && first - second > 10) return 1;
                return 100 / (int)(first - second + 1);
            }

            static void Main()
            {
                uint a = 3, b = 5;
                if (a - b > 100) Console.WriteLine("line 14");
                int n = 300;
                byte kept = (byte)n;
                if (kept == 44) Console.WriteLine("line 17");
                byte up = 250;
                up += 10;
                if (up == 4) Console.WriteLine("line 20");
                int minus = -1;
                if (minus < a) Console.WriteLine("line 22");
                if ((uint)minus == 4294967295) Console.WriteLine("line 23");
                if (minus / 2u > 100) Console.WriteLine("line 24");
                Console.WriteLine(Gap(3, 5));
            }
        }
        """, "14 17 20 22", "24")]
    [InlineData("fits.go", """
        package main

        import "fmt"

        func gap(a, b uint) int {
        	if a-b > 10 && a < b {
        		return 1
        	}
        	return 0
        }

        func main() {
        	var i uint8 = 250
        	i += 10
        	if i == 4 {
        		fmt.Println("line 16")
        	}
        	var a, b uint = 3, 5
        	if a-b > 100 {
        		fmt.Println("line 20")
        	}
        	n := 300
        	if uint8(n) == 44 {
        		fmt.Println("line 24")
        	}
        	var small int8 = 127
        	small++
        	if small == -128 {
        		fmt.Println("line 29")
        	}
        	large := 3000000000
        	if large > 0 {
        		fmt.Println("line 33")
        	}
        	var wide int = 5000000000
        	if wide == 5000000000 {
        		fmt.Println("line 37")
        	}
        	minus := -1
        	if uint32(minus) == 4294967295 {
        		fmt.Println("line 41")
        	}
        	fmt.Println(gap(3, 5))
        }
        """, "15 19 28 32 36", "")]
    public async Task ATestSaidToGoOneWayDoesWhenTheProgramRuns(string file, string code, string alwaysTrue, string neverTrue)
    {
        if (await SaidOf(file, code) is not { } said) return;

        Assert.Equal(alwaysTrue, string.Join(" ", said.Where(claim => claim.CheckId == "analysis-always-true").Select(claim => claim.Line)));
        Assert.Equal(neverTrue, string.Join(" ", said.Where(claim => claim.CheckId == "analysis-never-true").Select(claim => claim.Line)));
    }

    [Theory]
    [InlineData("a call given the address of what is tested", """
        #include <stdio.h>
        static void step(int *left) { (*left)--; }
        int main(void) {
            int left = 5, asked = 1;
            while (left > 0) step(&left);
            while (asked != 0) scanf("%d", &asked);
            return 0;
        }
        """, "")]
    [InlineData("a write through a pointer to what is tested", """
        void down(int start) {
            int left = start;
            int *held = &left;
            while (left > 0) *held = *held - 1;
        }
        """, "")]
    [InlineData("a call given the address of another variable", """
        static void step(int *left) { (*left)--; }
        void down(int start) {
            int left = start;
            int other = 2;
            while (left > 0) step(&other);
        }
        """, "5")]
    [InlineData("a stream read or written in its own loop", """
        #include <fstream>
        int total(const char *path) {
            std::ifstream in(path);
            int number = 0, sum = 0;
            in >> number;
            while (in) {
                sum += number;
                in >> number;
            }
            std::ofstream out(path);
            while (out) out << 1;
            return sum;
        }
        """, "")]
    public async Task ALoopIsSaidNeverToEndOnlyWhereNothingInItChangesWhatItTests(string about, string code, string lines)
    {
        var said = Assert.IsType<List<(string CheckId, int Line)>>(await SaidOf("loop.cpp", code));

        Assert.True(lines == string.Join(" ", said.Where(claim => claim.CheckId == "analysis-loop-never-ends").Select(claim => claim.Line)), about);
    }

    [Theory]
    [InlineData("0x1F", 31L)]
    [InlineData("0xAf", 175L)]
    [InlineData("0xFFu", 255L)]
    [InlineData("0x1FL", 31L)]
    [InlineData("017", 15L)]
    [InlineData("12ull", 12L)]
    [InlineData("0xFFFFFFFF", 4294967295L)]
    [InlineData("0xFFFFFFFFFFFFFFFF", null)]
    public async Task ANumberInCIsReadWithAllItsDigits(string written, long? read)
    {
        var program = await CFrontend.ReadAsync([Written("number.c", $"unsigned long long number(void) {{ return {written}; }}\n")]);
        var returned = Assert.IsType<Return>(Assert.Single(Assert.Single(program.Functions).Body)).Value;

        if (read is null) Assert.IsType<Opaque>(returned);
        else Assert.Equal(read, Assert.IsType<Literal>(returned).Value);
    }

    /// <summary>A count that starts at 0 is known to be 0 when nothing was counted, whatever type it is kept in; what a function is handed is not.</summary>
    [Theory]
    [InlineData("int")]
    [InlineData("unsigned")]
    [InlineData("unsigned int")]
    [InlineData("size_t")]
    [InlineData("unsigned long long")]
    [InlineData("uint32_t")]
    [InlineData("unsigned char")]
    [InlineData("long")]
    public async Task ACountOfNothingIs0InATypeWithoutASignToo(string type)
    {
        var said = await SaidOf("average.c", $$"""
            #include <stddef.h>
            #include <stdint.h>

            int average(const int *marks, int many) {
                {{type}} count = 0;
                int total = 0;
                for (int i = 0; i < many; i++) { total += marks[i]; count++; }
                return total / count;
            }

            int checked(const int *marks, int many) {
                {{type}} count = 0;
                int total = 0;
                for (int i = 0; i < many; i++) { total += marks[i]; count++; }
                if (count == 0) return 0;
                return total / count;
            }

            int each(int total, {{type}} count) {
                return total / count;
            }
            """);

        Assert.Equal([("analysis-division-by-zero", 8)], said!);
    }

    private string Written(string file, string code)
    {
        var path = Path.Combine(_temp.Path, file);
        File.WriteAllText(path, code.ReplaceLineEndings("\n"));
        return path;
    }

    private async Task<List<(string CheckId, int Line)>?> SaidOf(string file, string code)
    {
        var written = Written(file, code);
        var program = Path.GetExtension(file) switch
        {
            ".java" => JavaFrontend.FindTools() is { } tools ? await JavaFrontend.ReadAsync([written], tools.Javac, tools.Java) : null,
            ".cs" => await CSharpFrontend.ReadAsync([written]),
            ".go" => GoFrontend.FindGo(written) is { } go ? await GoFrontend.ReadAsync([written], go) : null,
            _ => await CFrontend.ReadAsync([written]),
        };

        // Without the language's own tools on the computer its programs cannot be read.
        if (program is null) return null;
        Assert.Empty(program.Problems);
        return [.. AbstractChecks.Run(program, new SourceText()).Select(found => (found.CheckId, found.Span.Line)).Distinct().OrderBy(found => found.Line)];
    }
}
