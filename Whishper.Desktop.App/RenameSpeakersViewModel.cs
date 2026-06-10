using System.Collections.ObjectModel;

namespace Whishper.Desktop.App;

public sealed class RenameSpeakersViewModel
{
    public RenameSpeakersViewModel(IReadOnlyList<SpeakerRenameEntry> speakers)
    {
        Speakers = new ObservableCollection<SpeakerRenameItem>(
            speakers.Select(speaker => new SpeakerRenameItem(speaker.SpeakerId, speaker.DisplayName)));
    }

    public ObservableCollection<SpeakerRenameItem> Speakers { get; }

    public IReadOnlyDictionary<string, string> ToSpeakerNameMap()
    {
        return Speakers.ToDictionary(
            speaker => speaker.SpeakerId,
            speaker => speaker.DisplayName,
            StringComparer.Ordinal);
    }
}
