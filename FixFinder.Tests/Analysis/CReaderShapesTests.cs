using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Proofs;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// Shapes of C and C++ the reader lost, each found in TheAlgorithms' data_structures/tree_234.cpp, which the reader went
/// round in for hours and then read 3 of its 49 functions from; and C's assert, which the analyses read as a call that
/// always returns. Built with gcc 13.2, the switch program prints 10 and then stops with "Assertion failed: kind == 1",
/// the halving one stops with "Assertion failed: count > 0", the tree walk prints 9, and built with g++ the template one
/// passes its assert and prints 2.
/// </summary>
public class CReaderShapesTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram> Read(string code, string fileName)
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await CFrontend.ReadAsync([path]);
    }

    private static List<string> FunctionNames(IrProgram program) => program.AllFunctions.Select(function => function.Name).ToList();

    [Fact]
    public async Task ANamespaceHoldingABracketNoDeclarationStartsWithIsReadToItsEnd()
    {
        var reading = Read("""
            namespace shapes {
            ) ]
            int area(int width, int height) { return width * height; }
            }

            int main() { return shapes::area(2, 3); }
            """, "stray.cpp");

        var program = await reading.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Contains("area", FunctionNames(program));
        Assert.Contains("main", FunctionNames(program));
    }

    [Fact]
    public async Task AnExplicitConstructorWithBracesInItsInitialiserListLeavesTheRestOfTheClassRead()
    {
        var program = await Read("""
            #include <array>
            #include <cstdint>

            class Node {
             public:
                explicit Node(int64_t item)
                    : items({{item, 0, 0}}),
                      count{1} {}

                bool IsFull() { return count == 3; }

                int64_t GetItem(int index) { return items[index]; }

             private:
                std::array<int64_t, 3> items;
                int count;
            };

            int main() {
                Node node(4);
                return node.IsFull() ? 1 : 0;
            }
            """, "node.cpp");

        var node = Assert.Single(program.Classes, type => type.Name == "Node");
        Assert.Equal(["Node", "IsFull", "GetItem"], node.Methods.Select(method => method.Name).ToList());
        Assert.DoesNotContain(node.Fields, field => field.Name == "item");
    }

    [Fact]
    public async Task AFieldGivenItsValueInBracesKeepsTheClassOpenAndHoldsThatValue()
    {
        var program = await Read("""
            class Tree {
             public:
                int Size() { return size_; }

             private:
                int *root_{nullptr};
                int size_{4};
                int spare_{};
            };

            int Tree_size_after() { return 0; }

            int main() { return Tree_size_after(); }
            """, "tree.cpp");

        var tree = Assert.Single(program.Classes, type => type.Name == "Tree");
        Assert.Equal(LiteralKind.Null, Assert.IsType<Literal>(tree.Fields.Single(field => field.Name == "root_").Initial).Kind);
        Assert.Equal(4L, Assert.IsType<Literal>(tree.Fields.Single(field => field.Name == "size_").Initial).Value);
        Assert.Null(tree.Fields.Single(field => field.Name == "spare_").Initial);
        Assert.Contains("Tree_size_after", FunctionNames(program));
    }

    [Fact]
    public async Task ADestructorAndConstructorWrittenOutsideTheirClassLeaveTheMethodsAfterThemRead()
    {
        var program = await Read("""
            namespace store {
            class Shelf {
             public:
                Shelf(int size);
                ~Shelf();
                int Count();

             private:
                int size_;
            };

            Shelf::Shelf(int size) : size_(size) {}

            Shelf::~Shelf() { size_ = 0; }

            int Shelf::Count() { return size_; }
            }

            int main() {
                store::Shelf shelf(3);
                return shelf.Count();
            }
            """, "shelf.cpp");

        var shelfMethods = program.AllFunctions.Where(function => function.Owner == "Shelf").Select(function => function.Name).ToList();
        Assert.Contains("Count", shelfMethods);
        Assert.Equal(2, shelfMethods.Count(name => name == "Shelf"));
        Assert.Contains("main", FunctionNames(program));
    }

    [Fact]
    public async Task ASwitchKeepsItsDefaultAsTheCaseTakenWhenNoOtherMatches()
    {
        var program = await Read("""
            int pick(int kind) {
                int result = -1;
                switch (kind) {
                case 1:
                    result = 10;
                    break;
                case 2:
                default:
                    result = 0;
                    break;
                }
                return result;
            }
            """, "pick.c");

        var choice = Assert.Single(IrWalk.Statements(program.AllFunctions.Single().Body).OfType<Switch>());
        Assert.Equal(2, choice.Cases.Count);
        Assert.Single(choice.Cases[0].Labels);
        Assert.Empty(choice.Cases[1].Labels);
        Assert.Contains(choice.Cases[1].Body, statement => statement is Evaluate { Value: AssignValue { Value: Literal { Value: 0L } } });
    }

    [Fact]
    public async Task AnAssertUnderASwitchDefaultIsReachedByAValueNoCaseNames()
    {
        var program = await Read("""
            #include <assert.h>
            #include <stdio.h>

            int pick(int kind) {
                int result = -1;
                switch (kind) {
                case 1:
                    result = 10;
                    break;
                default:
                    assert(kind == 1);
                    break;
                }
                return result;
            }

            int main(void) {
                printf("%d\n", pick(1));
                printf("%d\n", pick(3));
                return 0;
            }
            """, "pick.c");

        var proof = Assert.Single(PropertyProver.Prove(program, new SourceText()).Proofs);
        Assert.Equal(ProofOutcome.Counterexample, proof.Outcome);
        Assert.Equal(
            "When `kind` is 0, `kind == 1` does not hold on line 11, so assert stops the program (unless NDEBUG is defined, which leaves asserts out).",
            proof.Explained.Split('\n')[0]);
    }

    [Theory]
    [InlineData("guard.c", """
        #include <assert.h>
        #include <stdio.h>

        struct node { int value; };

        int read(struct node *tree) {
            assert(tree != NULL);
            return tree->value;
        }

        int main(void) {
            struct node first = {4};
            printf("%d\n", read(&first));
            return 0;
        }
        """)]
    [InlineData("guard.cpp", """
        #include <cassert>
        #include <cstdio>

        struct Node {
            int value;
            int Get() { return value; }
        };

        int Read(Node *tree) {
            assert(tree != nullptr);
            return tree->Get();
        }

        int main() {
            Node first{4};
            std::printf("%d\n", Read(&first));
            return 0;
        }
        """)]
    public async Task APointerAnAssertHasRuledOutBeingNullIsNotSaidToBeGoneThrough(string fileName, string code)
    {
        var findings = AbstractChecks.Run(await Read(code, fileName), new SourceText());
        Assert.DoesNotContain(findings, finding => finding.CheckId == "analysis-null-used");
    }

    [Fact]
    public async Task ACallGivingAnAssertAtTheTopOfAFunctionWhatItRefusesIsToldTheAssertStopsTheProgram()
    {
        var program = await Read("""
            #include <assert.h>
            #include <stdio.h>

            int halve(int count) {
                assert(count > 0);
                return 100 / count;
            }

            int main(void) {
                printf("%d\n", halve(0));
                return 0;
            }
            """, "halve.c");

        var broken = Assert.Single(AbstractChecks.Run(program, new SourceText()), finding => finding.CheckId == "analysis-contract-broken");
        Assert.Equal(10, broken.Span.Line);
        Assert.Equal(
            "`halve(0)` gives `halve` what it refuses: when `count > 0` does not hold, its assert stops the program (line 5, unless NDEBUG is defined, which leaves asserts out)",
            broken.Message);
        Assert.Empty(PropertyProver.Prove(program, new SourceText()).Proofs);
    }

    [Fact]
    public async Task APointerAnAssertTestsAloneIsSaidToBeNullInTheInputsThatBreakIt()
    {
        var program = await Read("""
            #include <assert.h>

            struct node { int value; };

            int depth(struct node *parent) {
                int levels = 1;
                assert(parent);
                return levels;
            }
            """, "depth.c");

        var proof = Assert.Single(PropertyProver.Prove(program, new SourceText()).Proofs);
        Assert.Equal(ProofOutcome.Counterexample, proof.Outcome);
        Assert.StartsWith("When `parent` is NULL, `parent` does not hold on line 7", proof.Explained);
    }

    [Fact]
    public async Task AnAssertThatFailsForEveryInputSaysSoWithoutAWhen()
    {
        var program = await Read("""
            #include <assert.h>
            #include <stdio.h>

            int main(void) {
                int count = 3;
                assert(count > 5);
                printf("%d\n", count);
                return 0;
            }
            """, "always.c");

        var proof = Assert.Single(PropertyProver.Prove(program, new SourceText()).Proofs);
        Assert.StartsWith("Whatever the input, `count > 5` does not hold on line 6", proof.Explained);
        var broken = Assert.Single(PropertyProver.Prove(program, new SourceText()).Findings);
        Assert.Contains("does not hold on line 6 whatever the input, so assert stops the program", broken.Message);
    }

    [Fact]
    public async Task MemoryAFileScopePointerHoldsIsNotSaidToBeLostAfterAnAssertChecksIt()
    {
        // TheAlgorithms' C stack: assert(array) was a call the pointer was handed to; read as the assert it is, the global
        // array was said to lose its memory when initStack returns, though push and pop go on using it.
        var findings = AbstractChecks.Run(await Read("""
            #include <assert.h>
            #include <stdlib.h>

            void **array;
            int max = 10;

            void initStack(void) {
                array = malloc(sizeof(void *) * max);
                assert(array);
            }

            void *scratch(void) {
                void **spare = malloc(sizeof(void *) * max);
                assert(spare);
                return 0;
            }
            """, "stack.c"), new SourceText());

        var leak = Assert.Single(findings, finding => finding.CheckId == "analysis-memory-leak");
        Assert.Equal(13, leak.Span.Line);
        Assert.Contains("`spare`", leak.Message);
    }

    [Fact]
    public async Task ATemplateCallIsReadAsACallNotAsTwoComparisons()
    {
        var program = await Read("""
            #include <cassert>
            #include <cstdint>
            #include <cstdio>

            template <typename T>
            uint8_t extract_byte(const T value, const int byte_num) {
                return (value >> (byte_num * 8)) & 0xFF;
            }

            int main() {
                assert(extract_byte<uint32_t>(512, 1) == 2);
                std::printf("%d\n", extract_byte<uint32_t>(512, 1));
                return 0;
            }
            """, "bytes.cpp");

        var asserted = Assert.Single(IrWalk.Statements(program.AllFunctions.Single(function => function.Name == "main").Body).OfType<AssertThat>());
        var compared = Assert.IsType<Binary>(asserted.Condition);
        Assert.Equal(BinaryOperator.Equal, compared.Operator);
        Assert.Equal("extract_byte", Assert.IsType<Name>(Assert.IsType<Call>(compared.Left).Callee).Identifier);
        Assert.DoesNotContain(AbstractChecks.Run(program, new SourceText()), finding => finding.CheckId == "analysis-assert-always-fails");
    }

    [Fact]
    public async Task ALoopKeepingTheValueOfTheLastNodeOfAChainIsNotSaidToReplaceATotal()
    {
        var program = await Read("""
            #include <stdio.h>

            struct node { int value; struct node *right; };

            int largest(struct node *tree) {
                int max = 0;
                while (tree) {
                    max = tree->value;
                    tree = tree->right;
                }
                return max;
            }

            int main(void) {
                struct node third = {9, NULL}, second = {5, &third}, first = {2, &second};
                printf("%d\n", largest(&first));
                return 0;
            }
            """, "walk.c");

        Assert.DoesNotContain(AbstractChecks.Run(program, new SourceText()), finding => finding.CheckId == ReplacedEachTimeRound.CheckId);
    }
}
