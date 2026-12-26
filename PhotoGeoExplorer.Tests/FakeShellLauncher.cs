using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PhotoGeoExplorer.Services;

namespace PhotoGeoExplorer.Tests;

/// <summary>
/// OS を呼ばずに呼び出しを記録する <see cref="IShellLauncher"/>
/// </summary>
internal sealed class FakeShellLauncher : IShellLauncher
{
    public List<string> Calls { get; } = [];

    public Exception? UriFailure { get; set; }

    public Exception? CopyFailure { get; set; }

    public Task<bool> OpenFolderAsync(string folderPath)
    {
        Calls.Add($"folder {folderPath}");
        return Task.FromResult(true);
    }

    public Task<bool> OpenUriAsync(Uri uri)
    {
        Calls.Add($"uri {uri.OriginalString}");
        return UriFailure is null ? Task.FromResult(true) : Task.FromException<bool>(UriFailure);
    }

    public void ShowInExplorer(string itemPath) => Calls.Add($"show {itemPath}");

    public void CopyText(string text)
    {
        Calls.Add($"copy {text}");
        if (CopyFailure is not null)
        {
            throw CopyFailure;
        }
    }
}
