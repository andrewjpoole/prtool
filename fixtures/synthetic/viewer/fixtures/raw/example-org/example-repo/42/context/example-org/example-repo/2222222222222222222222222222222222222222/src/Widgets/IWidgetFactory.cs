namespace Example.Widgets;

public interface IWidgetFactory
{
    Widget Create(string name);

    Widget CreateWithColour(string name, string colour);
}
