using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PhotoGeoExplorer.Services;

[ExcludeFromCodeCoverage(Justification = "ContentDialog の組み立てと表示には実ウィンドウが必要なため。")]
internal sealed class HelpDialog : IHelpDialog
{
    private readonly IDialogService _dialogService;

    public HelpDialog(IDialogService dialogService)
    {
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
    }

    public Task<bool> ShowHelpAsync(string title, string message) => ShowAsync(title, CreateMessage(message));

    public async Task<bool?> ShowQuickStartAsync(string title, string message, bool showOnStartup)
    {
        var toggle = new CheckBox
        {
            Content = LocalizationService.GetString("Dialog.Help.QuickStartToggle"),
            IsChecked = showOnStartup
        };

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(CreateMessage(message));
        content.Children.Add(toggle);

        return await ShowAsync(title, content).ConfigureAwait(true) ? toggle.IsChecked ?? false : null;
    }

    private async Task<bool> ShowAsync(string title, UIElement content)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = content,
            CloseButtonText = LocalizationService.GetString("Common.Ok")
        };

        return await _dialogService.ShowContentDialogAsync(dialog).ConfigureAwait(true) is not null;
    }

    private static ScrollViewer CreateMessage(string message)
    {
        return new ScrollViewer
        {
            MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap
            }
        };
    }
}
