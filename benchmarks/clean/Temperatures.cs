using System;
using System.Collections.Generic;

class Temperatures
{
    static double Average(IReadOnlyList<double> readings)
    {
        if (readings.Count == 0) return 0.0;
        double total = 0;
        foreach (double reading in readings)
        {
            total += reading;
        }
        return total / readings.Count;
    }

    static double Coldest(IReadOnlyList<double> readings)
    {
        double coldest = readings[0];
        for (int i = 1; i < readings.Count; i++)
        {
            if (readings[i] < coldest) coldest = readings[i];
        }
        return coldest;
    }

    static void Main()
    {
        var readings = new List<double> { 4.5, -2.0, 7.25, 0.0 };
        Console.WriteLine(Average(readings));
        Console.WriteLine(Coldest(readings));
        Console.WriteLine(Average(new List<double>()));
    }
}
