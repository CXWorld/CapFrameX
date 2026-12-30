namespace System.Windows;

/// <summary>Stands in for WPF's, which 1.9's code puts the points of its charts into. Nothing here asks for them.</summary>
/// <param name="X">Seconds.</param>
/// <param name="Y">Watts.</param>
public readonly record struct Point(double X, double Y);
