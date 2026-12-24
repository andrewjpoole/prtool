using PrTooling.Core.Model;

namespace PrTooling.Store;

/// <summary>A file whose diff is replaced and whose content is not stored (manifest <c>excludedFiles[]</c>).</summary>
public sealed record ExcludedFile(string Path, Side Side, string Reason);

/// <summary>The diff as stored, with excluded files' content replaced, and the files that were excluded.</summary>
public sealed record ExcludedDiff(string Text, IReadOnlyList<ExcludedFile> ExcludedFiles);
