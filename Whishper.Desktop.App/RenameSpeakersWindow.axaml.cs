using Avalonia.Controls;

namespace Whishper.Desktop.App;

public partial class RenameSpeakersWindow : Window
{
    public RenameSpeakersWindow()
    {
        InitializeComponent();
    }

    public RenameSpeakersWindow(IReadOnlyList<SpeakerRenameEntry> speakers)
        : this()
    {
        DataContext = new RenameSpeakersViewModel(speakers);
    }

    private RenameSpeakersViewModel ViewModel => (RenameSpeakersViewModel)DataContext!;

    private void AcceptButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Close(ViewModel.ToSpeakerNameMap());
    }

    private void CancelButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Close(null);
    }
}
