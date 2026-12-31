using System;
using System.Collections.Generic;
using Helpers;

/// <summary>A guard whose call may never come back, beside one that prints and goes on.</summary>
static class Guards
{
    static int First(List<string> items)
    {
        string chosen = null;
        foreach (var item in items) if (item.Length > 3) chosen = item;
        if (chosen == null) Checks.GiveUp("none");
        return chosen.Length;
    }

    static int Said(List<string> items)
    {
        string chosen = null;
        foreach (var item in items) if (item.Length > 3) chosen = item;
        if (chosen == null) Console.WriteLine("none");
        return chosen.Length;  // fails: null-used
    }

    static int Noted(List<string> items, List<string> missing)
    {
        string chosen = null;
        foreach (var item in items) if (item.Length > 3) chosen = item;
        if (chosen == null) missing.Add("chosen");
        return chosen.Length;  // fails: null-used
    }
}
