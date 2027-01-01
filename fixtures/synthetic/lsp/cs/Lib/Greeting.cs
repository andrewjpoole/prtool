namespace Lsp.Lib;

public interface IGreeter
{
    string Greet(string name);
}

public interface IClock
{
    DateTimeOffset Now();
}

public sealed class FormalGreeter : IGreeter
{
    public string Greet(string name) => $"Good day, {name}.";
}

public sealed class CasualGreeter(IClock clock) : IGreeter
{
    public string Greet(string name) => $"Hey {name}, it is {clock.Now():HH:mm}.";
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now() => DateTimeOffset.UtcNow;
}

public sealed class FixedClock(DateTimeOffset value) : IClock
{
    public DateTimeOffset Now() => value;
}
