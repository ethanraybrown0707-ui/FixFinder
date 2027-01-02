using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using FixFinder.Presentation;

namespace FixFinder.App.Views;

/// <summary>Which line icon goes with what.</summary>
public static class IconOf
{
    /// <summary>A destination's icon, named after it.</summary>
    public static FuncValueConverter<AppDestination, Geometry?> Destination { get; } = new(destination => Named(destination.ToString()));

    public static FuncValueConverter<bool, Geometry?> Folder { get; } = new(isFolder => Named(isFolder ? "Folder" : "File"));

    private static Geometry? Named(string name) => Application.Current!.FindResource($"{name}Icon") as Geometry;
}
