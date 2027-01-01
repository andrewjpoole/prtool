using Lsp.Lib;

namespace Lsp.App;

public static class Composition
{
    public static Container Configure(bool formal) =>
        new Container()
            .Register<IClock>(_ => new SystemClock())
            .Register<IGreeter>(c => formal ? new FormalGreeter() : new CasualGreeter(c.Resolve<IClock>()));
}
