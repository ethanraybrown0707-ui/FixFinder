using System.Globalization;
using System.Text;

namespace FixFinder.App.Tests;

/// <summary>A folder of programs written for one test, deleted after it.</summary>
public abstract class Programs : IDisposable
{
    protected string Folder { get; } = Directory.CreateTempSubdirectory("axiom-analysed-").FullName;

    public void Dispose()
    {
        Directory.Delete(Folder, recursive: true);
        GC.SuppressFinalize(this);
    }

    protected string Written(string name, string code)
    {
        var file = Path.Combine(Folder, name);
        File.WriteAllText(file, code);
        return file;
    }

    /// <summary>A program that divides by zero after running for a while, so an analysis of it lasts long enough to move about in.</summary>
    protected string DividesAfter(string name, double seconds) =>
        Written(name, $"import time\n\ntime.sleep({seconds.ToString(CultureInfo.InvariantCulture)})\nprint(10 // 0)\n");

    /// <summary>A program of many small functions, which takes time to read and none to run.</summary>
    protected string ManyFunctions(string name, int functions)
    {
        var code = new StringBuilder();
        for (var function = 0; function < functions; function++)
            code.Append(CultureInfo.InvariantCulture, $"def share{function}(total, people):\n    if people > {function % 7}:\n        return total // people\n    return total\n\n\n");
        return Written(name, code.ToString());
    }
}
