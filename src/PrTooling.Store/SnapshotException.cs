namespace PrTooling.Store;

/// <summary>
/// A snapshot could not be written or read safely: a refused path, a link, wrong permissions, a
/// manifest or input that does not have the expected shape, or stored bytes that do not match the
/// manifest. Messages name local paths and JSON paths only, never file or field content.
/// </summary>
public sealed class SnapshotException : Exception
{
    public SnapshotException()
    {
    }

    public SnapshotException(string message)
        : base(message)
    {
    }

    public SnapshotException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
