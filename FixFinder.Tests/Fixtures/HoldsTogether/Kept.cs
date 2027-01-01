using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public class Diary : IDisposable
{
    private readonly StreamWriter _closed;
    private readonly StreamWriter _forgotten;
    private readonly StreamWriter _writesAtOnce;
    private StreamReader _lines;

    public Diary(string path)
    {
        _closed = new StreamWriter(path + ".1");
        _forgotten = new StreamWriter(path + ".2"); // fails: resource-not-closed
        _writesAtOnce = new StreamWriter(path + ".3");
        _writesAtOnce.AutoFlush = true;
    }

    public void Reread(string path)
    {
        _lines = new StreamReader(path);
    }

    public string Say(string line)
    {
        if (_forgotten is not null) _forgotten.WriteLine(line);
        _closed.WriteLine(line);
        _writesAtOnce.WriteLine(line);
        return _lines.ReadLine();
    }

    public void Dispose()
    {
        _closed.Dispose();
        _lines?.Dispose();
    }
}

public static class Kept
{
    private static (int First, int Last)? Ends(string text) => text.Length > 3 ? (1, text.Length) : null;

    private static int? Both(string text) => Ends(text) is var (first, last) ? first + last : null;

    private static void Fail(string what) => throw new InvalidOperationException(what);

    private static void Fail(string what, int line) => Fail(what + " on line " + line);

    private static int LengthOf(string name)
    {
        if (name == null) Fail("no name", 3);
        return name.Length;
    }

    private static int EitherLength(string first, string last)
    {
        if (first is null && last is null) return 0;
        return first is not null ? first.Length : last.Length;
    }

    private static int LettersIn(Dictionary<string, string> names)
    {
        var letters = 0;
        foreach (var key in names.Keys)
        {
            var name = names.GetValueOrDefault(key);
            letters += name.Length;
        }

        return letters;
    }

    private static int ShareOfThoseKept(List<string> names)
    {
        var kept = new List<string>();
        names.ForEach(kept.Add);
        if (kept.Count == 0) return 1;
        return 10 / kept.Count;
    }

    private static int ShareOfThoseCounted(List<string> names)
    {
        var counted = 0;
        names.ForEach(name => counted++);
        if (counted == 0) return 1;
        return 10 / counted;
    }

    public static void Main()
    {
        var path = Path.GetTempFileName();
        using (var diary = new Diary(path))
        {
            diary.Reread(path);
            Console.WriteLine(diary.Say("hello") ?? "nothing yet");
        }

        Console.WriteLine($"{Both("Grace")} {LengthOf("Ada")} {EitherLength(null, "Hopper")} {LettersIn(new Dictionary<string, string> { ["a"] = "Ada" })}");
        Console.WriteLine($"{ShareOfThoseKept(new List<string> { "Ada", "Grace" })} {ShareOfThoseCounted(new List<string> { "Ada" })}");
    }
}
