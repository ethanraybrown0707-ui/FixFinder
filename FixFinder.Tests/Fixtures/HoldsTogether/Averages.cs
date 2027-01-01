using System;
using System.Collections.Generic;
using System.Linq;

var marks = new List<int> { 70, 80 };
Console.WriteLine(Averages.OfNothing(marks) + Averages.OfNoPlaces([1]) + Averages.KeptFirst(marks) + Averages.HowManyPassed(marks));
Console.WriteLine(Averages.AskedFirst(marks) + Averages.AskedInPassing(marks) + Averages.AskedForSome(marks) + Averages.AskedOfWhatMayBeNull(marks));
Console.WriteLine(Averages.BestFirst(marks) + Averages.BestAtOnce(marks) + Averages.OneHasPassed(marks) + Averages.ForEachOfThem(marks));

static class Averages
{
    public static int OfNothing(List<int> marks) => marks.Sum() / marks.Count; // fails: division-by-zero

    public static int OfNoPlaces(int[] marks) => marks.Sum() / marks.Length; // fails: division-by-zero

    public static int KeptFirst(List<int> marks)
    {
        int total = marks.Sum();
        return total / marks.Count; // fails: division-by-zero
    }

    public static int HowManyPassed(List<int> marks) => marks.Count(mark => mark > 50) / marks.Count; // fails: division-by-zero

    public static int AskedFirst(List<int> marks)
    {
        if (!marks.Any()) return 0;
        int total = marks.Sum();
        return total / marks.Count;
    }

    public static int AskedInPassing(List<int> marks) => marks.Any() ? marks.Sum() / marks.Count : 0;

    public static int AskedForSome(List<int> marks)
    {
        if (marks is { Count: > 0 }) return marks.Sum() / marks.Count;
        return 0;
    }

    public static int AskedOfWhatMayBeNull(List<int>? marks)
    {
        if (marks?.Any() == true) return marks.Sum() / marks.Count;
        return 0;
    }

    public static int BestFirst(List<int> marks)
    {
        int best = marks.Max();
        return best / marks.Count;
    }

    public static int BestAtOnce(List<int> marks) => marks.Max() / marks.Count;

    public static int OneHasPassed(List<int> marks)
    {
        if (marks.Any(mark => mark > 50)) return marks.Sum() / marks.Count;
        return 0;
    }

    public static int ForEachOfThem(List<int> marks)
    {
        int total = 0;
        foreach (var mark in marks) total += mark * marks.Sum() / marks.Count;
        return total;
    }
}
