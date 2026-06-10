using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using System.Text;

namespace Whishper.Desktop.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private MainWindowViewModel ViewModel => (MainWindowViewModel)DataContext!;

    private async void BrowseButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose audio or video file",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Media files")
                {
                    Patterns = ["*.mp3", "*.wav", "*.m4a", "*.aac", "*.flac", "*.ogg", "*.mp4", "*.mkv", "*.webm", "*.mov"]
                },
                FilePickerFileTypes.All
            ]
        });

        var file = files.FirstOrDefault();
        if (file?.TryGetLocalPath() is { } path)
        {
            ViewModel.SelectedFilePath = path;
        }
    }

    private async void TranscribeButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        await ViewModel.TranscribeAsync();
    }

    private async void CopyErrorButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (Clipboard is not null)
        {
            var text = string.IsNullOrWhiteSpace(ViewModel.TranscriptText)
                ? ViewModel.StatusMessage
                : ViewModel.TranscriptText;

            await Clipboard.SetTextAsync(text);
        }
    }

    private async void CopyTranscriptButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (Clipboard is not null)
        {
            await Clipboard.SetTextAsync(ViewModel.TranscriptText);
        }
    }

    private async void SaveTranscriptButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save transcript",
            SuggestedFileName = ViewModel.SuggestedTranscriptFileName,
            FileTypeChoices =
            [
                new FilePickerFileType("Text file")
                {
                    Patterns = ["*.txt"],
                    MimeTypes = ["text/plain"]
                }
            ]
        });

        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        await File.WriteAllTextAsync(path, ViewModel.TranscriptText, Encoding.UTF8);
    }

    private async void RenameSpeakersButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var dialog = new RenameSpeakersWindow(ViewModel.GetSpeakerRenameEntries());
        var speakerNames = await dialog.ShowDialog<IReadOnlyDictionary<string, string>?>(this);

        if (speakerNames is not null)
        {
            ViewModel.RenameSpeakers(speakerNames);
        }
    }
}
