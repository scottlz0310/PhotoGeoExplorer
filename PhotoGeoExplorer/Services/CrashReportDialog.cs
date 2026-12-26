using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PhotoGeoExplorer.Services;

[ExcludeFromCodeCoverage(Justification = "ContentDialog の組み立てと表示には実ウィンドウが必要なため。")]
internal sealed class CrashReportDialog : ICrashReportDialog
{
    private readonly IDialogService _dialogService;

    public CrashReportDialog(IDialogService dialogService)
    {
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
    }

    public async Task<CrashReportChoice> ChooseReportAsync(IReadOnlyList<string> summaryLines, Func<Task> openFolderAsync)
    {
        var dialog = new ContentDialog
        {
            Title = LocalizationService.GetString("CrashReportDialog.Title"),
            Content = BuildContent(summaryLines, openFolderAsync),
            PrimaryButtonText = LocalizationService.GetString("CrashReportDialog.GitHubButton"),
            SecondaryButtonText = LocalizationService.GetString("CrashReportDialog.CopyButton"),
            CloseButtonText = LocalizationService.GetString("CrashReportDialog.CloseButton")
        };

        return await _dialogService.ShowContentDialogAsync(dialog).ConfigureAwait(true) switch
        {
            ContentDialogResult.Primary => CrashReportChoice.GitHubIssue,
            ContentDialogResult.Secondary => CrashReportChoice.Mail,
            _ => CrashReportChoice.None
        };
    }

    private static StackPanel BuildContent(IReadOnlyList<string> summaryLines, Func<Task> openFolderAsync)
    {
        var panel = new StackPanel { Spacing = 8, MaxWidth = 480 };

        if (summaryLines.Count > 0)
        {
            var summary = new StackPanel { Spacing = 2 };
            foreach (var line in summaryLines)
            {
                summary.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap });
            }

            panel.Children.Add(summary);
        }

        panel.Children.Add(new TextBlock
        {
            Text = LocalizationService.GetString("CrashReportDialog.SupportNote"),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            FontSize = 12
        });

        var folderLink = new HyperlinkButton
        {
            Content = LocalizationService.GetString("CrashReportDialog.OpenFolderLink"),
            Padding = new Thickness(0)
        };
        folderLink.Click += async (_, _) => await openFolderAsync().ConfigureAwait(true);
        panel.Children.Add(folderLink);

        return panel;
    }
}
