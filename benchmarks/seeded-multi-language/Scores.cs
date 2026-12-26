using System;

class Scores
{
    static int Best(int[] scores)
    {
        int best = 0;
        foreach (int score in scores)
        {
            if (score > best) best = score;
        }
        return best;
    }

    static int Last(int[] scores) => scores[scores.Length];

    static void Main()
    {
        int[] scores = { -5, -3, -9 };
        Console.WriteLine(Best(scores));
        Console.WriteLine(Last(scores));
        string winner = null;
        Console.WriteLine(winner.Length);
    }
}
