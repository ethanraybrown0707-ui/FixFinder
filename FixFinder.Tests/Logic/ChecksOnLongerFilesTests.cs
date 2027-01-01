using System.Text;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using Xunit;

namespace FixFinder.Tests.Logic;

/// <summary>
/// A check's work grows with the file, not with the file's square: on a program four times as long, made of four times as many
/// classes or functions, no check of its language makes more than eight times the objects it made on the shorter one. A check
/// that looked through the whole file for each name in it made sixteen times as many - in a Java file of 21,000 lines, 4.3 GB
/// for one check, in 25 seconds. Counted in bytes rather than seconds, so a busy computer gives the same answer.
/// </summary>
public sealed class ChecksOnLongerFilesTests : IDisposable
{
    private const int FewerUnits = 60;
    private const int TimesLonger = 4;
    private const int MostTimesTheWork = 8;

    /// <summary>What a check may use whatever the file: too little to say anything of how it grows.</summary>
    private const long AlwaysAllowed = 8 * 1024 * 1024;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "axiom-longer-file-tests", Guid.NewGuid().ToString("N"));

    public ChecksOnLongerFilesTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    /// <summary>One class or function of a program, with # for its number.</summary>
    public static TheoryData<string, string, string, string> Programs => new()
    {
        { ".java", "public class Shop {", """
                static class Shelf# {
                    int width#;
                    boolean same#(int other#) {
                        int spare# = 1;
                        for (int each = 0; each < 3; each++) {
                            spare# += each;
                        }
                        return width# == other#;
                    }
                }
            """, "}" },
        { ".cs", "public static class Shop\n{", """
                public sealed class Shelf#
                {
                    private int width#;
                    public bool Same#(int other#)
                    {
                        return width# == other#;
                    }
                }
            """, "}" },
        { ".py", "import unittest\n\n\nclass Shared(unittest.TestCase):\n    pass\n", """

            class Case#(Shared):
                def test_width#(self):
                    self.assertEqual(width#(2), 2)

                def check_width#(self):
                    self.assertEqual(width#(3), 3)


            def width#(count):
                found# = []
                for each in range(count):
                    found#.append(each)
                return len(found#)
            """, "" },
        { ".dart", "", """
            class Shelf# {
              List<int> items# = [];
              int size# = 0;
              void push#(int item) {
                items#.add(item);
                size# += 1;
              }
              void drop#() {
                items#.removeLast();
                size# -= 1;
              }
            }
            """, "" },
        { ".scala", "", """
            class Shelf# {
              val items# = ListBuffer[Int]()
              var size# = 0
              def push#(item: Int): Unit = {
                items# += item
                size# += 1
              }
              def drop#(): Unit = {
                items#.remove(0)
                size# -= 1
              }
            }
            """, "" },
        { ".kt", "", """
            class Shelf# {
                val items# = mutableListOf<Int>()
                var size# = 0
                fun push#(item: Int) {
                    items# += item
                    size# += 1
                }
                fun drop#(wanted: Int): Int {
                    var best# = 0
                    for (each in items#) {
                        if (each > best#) best# = each
                    }
                    size# -= 1
                    return best#
                }
            }
            """, "" },
        { ".pl", "package Shelf;", """
            sub push_# {
                my ($self, $item) = @_;
                push @{$self->{items#}}, $item;
                $self->{size#} += 1;
            }
            """, "1;" },
        { ".ps1", "", """
            function Get-Width#($count, $spare) {
                return $count + $spare
            }
            $width# = Get-Width# 2 3
            """, "" },
        { ".c", "#include <stdio.h>", """
            int width#(int count) {
                int total;
                total = count;
                return total;
            }
            """, "" },
        { ".rb", "", """
            def find#(items)
              return -1
            end

            def width#(items)
              found = items
              items.each { |item| found << item }
              found
            end
            """, "" },
        { ".go", "package main", """
            func find#(items []int) int {
                return -1
            }

            func width#(items []int) int {
                found := []int{}
                again := found
                return len(again)
            }
            """, "" },
        { ".f90", "program shop", """
              do i = 1, 10
                 total# = total# + i
              end do
            """, "end program shop" },
        { ".exs", "", """
            defmodule Shelf# do
              def width#(items) do
                total# = 0
                Enum.each(items, fn item -> total# = total# + item end)
                total#
              end
            end
            """, "" },
    };

    private SourceFile Program(string extension, string start, string unit, string end, int units)
    {
        var code = new StringBuilder(start).Append('\n');
        for (var number = 1; number <= units; number++) code.Append(unit.Replace("#", number.ToString(), StringComparison.Ordinal)).Append('\n');
        var path = Path.Combine(_folder, $"shop{units}{extension}");
        File.WriteAllText(path, code.Append(end).Append('\n').ToString());
        return SourceFile.ReadOnce(path)!;
    }

    private static long BytesMadeBy(ILogicPattern check, SourceFile source)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var _ in check.Find(source)) { }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Theory]
    [MemberData(nameof(Programs))]
    public void AFileFourTimesAsLongTakesNoMoreThanEightTimesTheWork(string extension, string start, string unit, string end)
    {
        var shorter = Program(extension, start, unit, end, FewerUnits);
        var longer = Program(extension, start, unit, end, FewerUnits * TimesLonger);

        var grown = new List<string>();
        foreach (var check in LogicPatterns.All.Where(check => check.Extensions.Contains(extension)))
        {
            // Once first, for what is made only the first time a check runs.
            BytesMadeBy(check, shorter);
            var onShorter = BytesMadeBy(check, shorter);
            var onLonger = BytesMadeBy(check, longer);
            if (onLonger > AlwaysAllowed && onLonger > onShorter * MostTimesTheWork) grown.Add($"{check.Id}: {onShorter:N0} bytes, then {onLonger:N0}");
        }

        Assert.True(grown.Count == 0, string.Join("\n", grown));
    }
}
