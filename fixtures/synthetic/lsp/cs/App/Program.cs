using Lsp.App;
using Lsp.Lib;

Container container = Composition.Configure(formal: args.Length == 0);
var runner = new Runner(container.Resolve<IGreeter>());
foreach (string line in runner.RunAll(["Ada", "Grace"]))
{
    Console.WriteLine(line);
}
