namespace Markwardt.AutoRemote.Client;

/// <summary>
/// One hit of a file search as the list shows it.
/// </summary>
/// <param name="Result">The hit.</param>
internal sealed record FileSearchItem(FileSearchResult Result)
{
    /// <summary>
    /// Gets the first line: the matching line of a content hit, the file name of a name hit.
    /// </summary>
    public string Primary => Result.Line > 0 ? Result.Text : Result.Path[(Result.Path.LastIndexOf('/') + 1)..];

    /// <summary>
    /// Gets the second line: the file path with the line number of a content hit, the folder of a name hit.
    /// </summary>
    public string Secondary => Result.Line > 0 ? $"{Result.Path}:{Result.Line}" : Result.Path.LastIndexOf('/') is > 0 and int slash ? Result.Path[..slash] : string.Empty;
}
