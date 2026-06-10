using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Whishper.Desktop.App;

public sealed class SpeakerRenameItem : INotifyPropertyChanged
{
    private string _displayName;

    public SpeakerRenameItem(string speakerId, string displayName)
    {
        SpeakerId = speakerId;
        _displayName = displayName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string SpeakerId { get; }

    public string DisplayName
    {
        get => _displayName;
        set
        {
            if (value == _displayName)
            {
                return;
            }

            _displayName = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
        }
    }
}
