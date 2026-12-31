namespace PrTooling.Cli.Tests.Configuration;

/// <summary>Changing the process current directory affects every test, so tests that do it run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessCurrentDirectoryGroup
{
    public const string Name = "Process current directory";
}
