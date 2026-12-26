using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace PhotoGeoExplorer.Services;

[ExcludeFromCodeCoverage(Justification = "OS のシェルとクリップボードを呼ぶだけで、実行すると他のアプリが開くため。")]
internal sealed class ShellLauncher : IShellLauncher
{
    public Task<bool> OpenFolderAsync(string folderPath) => Launcher.LaunchFolderPathAsync(folderPath).AsTask();

    public Task<bool> OpenUriAsync(Uri uri) => Launcher.LaunchUriAsync(uri).AsTask();

    public void ShowInExplorer(string itemPath)
    {
        using var _ = Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{itemPath}\"",
            UseShellExecute = true
        });
    }

    public void CopyText(string text)
    {
        var dataPackage = new DataPackage();
        dataPackage.SetText(text);
        Clipboard.SetContent(dataPackage);
    }
}
