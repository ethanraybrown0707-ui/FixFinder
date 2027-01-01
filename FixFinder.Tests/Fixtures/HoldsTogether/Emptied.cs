using System;
using System.Collections.Generic;
using System.Text;

class Shop
{
    public List<int> Items = new List<int> { 1, 2 };

    public void Take()
    {
        Items.RemoveAt(0);
    }
}

class Emptied
{
    static string CutAway(StringBuilder text)
    {
        while (text.Length > 0)
        {
            text.Length--;
        }
        return "[" + text + "]";
    }

    static int Served(List<int> waiting)
    {
        var served = 0;
        while (waiting.Count > 0)
        {
            served += waiting[0];
            waiting.RemoveRange(0, 1);
        }
        return served;
    }

    static int TakenByTheShop(Shop shop)
    {
        var items = shop.Items;
        while (items.Count > 0)
        {
            shop.Take();
        }
        return items.Count;
    }

    static void DropTheFirst(List<int> prices)
    {
        prices.RemoveAt(0);
    }

    static int Average(List<int> prices)
    {
        if (prices.Count == 0)
        {
            return 0;
        }
        DropTheFirst(prices);
        var total = 0;
        foreach (var price in prices)
        {
            total += price;
        }
        return total / prices.Count; // fails: division-by-zero
    }

    static int NeverServed(List<int> waiting)
    {
        var called = 0;
        while (waiting.Count > 0) // fails: loop-never-ends
        {
            called += waiting[0];
            Console.WriteLine(called);
        }
        return called;
    }

    static void Main()
    {
        Console.WriteLine(CutAway(new StringBuilder("ab")) + Served(new List<int> { 1, 2 }) + TakenByTheShop(new Shop()) + NeverServed(new List<int>()));
        Console.WriteLine(Average(new List<int> { 1, 2 }));
        Console.WriteLine(Average(new List<int> { 1 }));
    }
}
