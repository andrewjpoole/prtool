namespace Example.Kit.Defaults;

public static class Colours
{
    public const string Blue = "blue";

    public const string Red = "red";

    public static string Fallback(string? requested)
    {
        return string.IsNullOrWhiteSpace(requested) ? Blue : requested;
    }
}
