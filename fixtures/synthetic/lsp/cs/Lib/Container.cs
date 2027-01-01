namespace Lsp.Lib;

/// <summary>A tiny stand-in for a DI container: no packages, so the fixture restores offline.</summary>
public sealed class Container
{
    private readonly Dictionary<Type, Func<Container, object>> _factories = [];

    public Container Register<TService>(Func<Container, TService> factory)
        where TService : notnull
    {
        _factories[typeof(TService)] = c => factory(c);
        return this;
    }

    public TService Resolve<TService>()
        where TService : notnull => (TService)_factories[typeof(TService)](this);
}
