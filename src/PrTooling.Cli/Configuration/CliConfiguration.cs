namespace PrTooling.Cli.Configuration;

/// <summary>Bridges the <c>--config</c> option to <see cref="LocalConfigLoader"/>.</summary>
internal static class CliConfiguration
{
    public const string OptionName = "--config";

    /// <summary>
    /// Makes a relative <c>--config</c> value absolute against the current directory (explicit
    /// user intent, ADR-0001 §2.1) before calling the loader, so the loader has no
    /// current-directory input (Elrond WI-00 advisory A1). Without <c>--config</c> the current
    /// directory is not used at all.
    /// </summary>
    public static LocalConfig Load(CliHost host, string? configValue, ConfigKeys requiredKeys)
    {
        ArgumentNullException.ThrowIfNull(host);
        string? absolute = null;
        if (configValue is not null)
        {
            if (string.IsNullOrWhiteSpace(configValue) || configValue.Contains('\0', StringComparison.Ordinal))
            {
                throw new LocalConfigException(LocalConfigException.Format(null, null, $"{OptionName} needs a file path"));
            }

            absolute = Path.GetFullPath(configValue, host.CurrentDirectory());
        }

        return LocalConfigLoader.Load(host.StartDirectory, absolute, requiredKeys);
    }
}
