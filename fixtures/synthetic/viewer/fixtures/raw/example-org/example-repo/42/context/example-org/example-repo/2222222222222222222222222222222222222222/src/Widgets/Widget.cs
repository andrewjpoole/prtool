namespace Example.Widgets;

public sealed class Widget
{
    public Widget(string name, string colour)
    {
        Name = name;
        Colour = colour;
    }

    public string Name { get; }

    public string Colour { get; }
}
