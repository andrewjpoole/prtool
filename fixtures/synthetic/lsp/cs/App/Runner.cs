using Lsp.Lib;

namespace Lsp.App;

public sealed class Runner(IGreeter greeter)
{
    public string Run(string name) => greeter.Greet(name);

    public IReadOnlyList<string> RunAll(IEnumerable<string> names) => [.. names.Select(Run)];
}
