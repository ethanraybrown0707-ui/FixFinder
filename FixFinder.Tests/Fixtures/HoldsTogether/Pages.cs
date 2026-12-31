using System;
enum Kind { Small, Large, Wide }
class Page { public string Title = ""; }
class Pages
{
    static int Draw(Kind kind, int rows)
    {
        Page small = null, large = null;
        int width = 0;
        switch (kind)
        {
            case Kind.Small: small = new Page(); break;
            case Kind.Large: large = new Page(); break;
            case Kind.Wide: width = 4; break;
        }
        int total = 0;
        for (int row = 0; row < rows; row++)
        {
            if (kind == Kind.Small) total += small.Title.Length;
            else if (kind == Kind.Large) total += large.Title.Length;
            else if (kind == Kind.Wide) total += 8 / width;
        }
        return total;
    }
    static void Main() { Console.WriteLine(Draw(Kind.Wide, 2)); }
}
