using System;
using System.Collections.Generic;

class Means
{
    static int OfPrices(List<int> prices)
    {
        var total = 0;
        foreach (var price in prices)
        {
            total += price;
        }
        return total / prices.Count; // fails: division-by-zero
    }

    static int OfAges(Dictionary<string, int> ages)
    {
        var total = 0;
        foreach (var age in ages.Values)
        {
            total += age;
        }
        return total / ages.Count; // fails: division-by-zero
    }

    static int Guarded(List<int> prices)
    {
        if (prices.Count == 0)
        {
            return 0;
        }
        var total = 0;
        foreach (var price in prices)
        {
            total += price;
        }
        return total / prices.Count;
    }

    static double InFull(List<int> prices)
    {
        var total = 0d;
        foreach (var price in prices)
        {
            total += price;
        }
        return total / prices.Count;
    }

    static double CastFirst(int[] prices)
    {
        var total = 0;
        foreach (var price in prices)
        {
            total += price;
        }
        return (double)total / prices.Length;
    }

    static void Main()
    {
        Console.WriteLine(Guarded(new List<int>()) + " " + InFull(new List<int>()) + " " + CastFirst(new int[0]));
        try
        {
            Console.WriteLine(OfAges(new Dictionary<string, int>()));
        }
        catch (DivideByZeroException)
        {
            Console.WriteLine(OfPrices(new List<int>()));
        }
    }
}
