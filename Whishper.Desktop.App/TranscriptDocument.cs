using System.Text;
using Whishper.Desktop.Core;

namespace Whishper.Desktop.App;

public sealed class TranscriptDocument
{
    private readonly Dictionary<string, string> _speakerNames;

    private TranscriptDocument(WhisperResult result, Dictionary<string, string> speakerNames)
    {
        Result = result;
        _speakerNames = speakerNames;
        DetectedSpeakers = result.Segments
            .Select(segment => NormalizeSpeaker(segment.Speaker))
            .Where(speaker => speaker is not null)
            .Select(speaker => speaker!)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    public WhisperResult Result { get; }

    public IReadOnlyList<string> DetectedSpeakers { get; }

    public static TranscriptDocument FromResult(WhisperResult result)
    {
        var speakerNames = result.Segments
            .Select(segment => NormalizeSpeaker(segment.Speaker))
            .Where(speaker => speaker is not null)
            .Select(speaker => speaker!)
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(speaker => speaker, speaker => speaker, StringComparer.Ordinal);

        return new TranscriptDocument(result, speakerNames);
    }

    public IReadOnlyList<SpeakerRenameEntry> GetSpeakerRenameEntries()
    {
        return DetectedSpeakers
            .Select(speaker => new SpeakerRenameEntry(speaker, ResolveSpeakerName(speaker)))
            .ToArray();
    }

    public void RenameSpeakers(IReadOnlyDictionary<string, string> speakerNames)
    {
        foreach (var speaker in DetectedSpeakers)
        {
            if (!speakerNames.TryGetValue(speaker, out var displayName))
            {
                continue;
            }

            _speakerNames[speaker] = string.IsNullOrWhiteSpace(displayName)
                ? speaker
                : displayName.Trim();
        }
    }

    public string RenderText(bool addTimestamps)
    {
        var speakerSeparationNote = string.IsNullOrWhiteSpace(Result.SpeakerSeparationError)
            ? string.Empty
            : $"Speaker separation note: {Result.SpeakerSeparationError}{Environment.NewLine}{Environment.NewLine}";

        if (DetectedSpeakers.Count == 0)
        {
            return speakerSeparationNote + Result.Text;
        }

        var lines = new List<string>();
        string? currentSpeaker = null;
        double currentStart = 0;
        var currentText = new List<string>();

        void FlushCurrentSpeaker()
        {
            if (currentSpeaker is null || currentText.Count == 0)
            {
                return;
            }

            var speakerLabel = ResolveSpeakerName(currentSpeaker);
            if (addTimestamps)
            {
                speakerLabel = $"{speakerLabel} ({FormatOffset(currentStart)})";
            }

            lines.Add($"{speakerLabel}: {string.Join(' ', currentText)}");
            lines.Add(string.Empty);
            currentText.Clear();
        }

        foreach (var segment in Result.Segments)
        {
            var speaker = NormalizeSpeaker(segment.Speaker) ?? "SPEAKER_UNKNOWN";

            if (!string.Equals(currentSpeaker, speaker, StringComparison.Ordinal))
            {
                FlushCurrentSpeaker();
                currentSpeaker = speaker;
                currentStart = Math.Max(0, segment.Start);
            }

            if (!string.IsNullOrWhiteSpace(segment.Text))
            {
                currentText.Add(segment.Text.Trim());
            }
        }

        FlushCurrentSpeaker();
        return speakerSeparationNote + string.Join(Environment.NewLine, lines).Trim();
    }

    private string ResolveSpeakerName(string speaker)
    {
        return _speakerNames.TryGetValue(speaker, out var displayName) && !string.IsNullOrWhiteSpace(displayName)
            ? displayName
            : speaker;
    }

    private static string? NormalizeSpeaker(string? speaker)
    {
        return string.IsNullOrWhiteSpace(speaker)
            ? null
            : speaker.Trim();
    }

    private static string FormatOffset(double seconds)
    {
        var wholeSeconds = (int)Math.Floor(Math.Max(0, seconds));
        var time = TimeSpan.FromSeconds(wholeSeconds);

        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes:00}:{time.Seconds:00}";
    }
}

public sealed record SpeakerRenameEntry(string SpeakerId, string DisplayName);
