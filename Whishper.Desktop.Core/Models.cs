using System.Text.Json.Serialization;

namespace Whishper.Desktop.Core;

public enum TranscriptionStatus
{
    Idle,
    Running,
    Done,
    Error
}

public sealed record TranscriptionRequest(
    string FilePath,
    string ModelSize,
    string Language,
    string Device,
    bool SeparateSpeakers,
    string? HuggingFaceToken);

public sealed record WhisperResult
{
    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("language")]
    public string Language { get; init; } = string.Empty;

    [JsonPropertyName("duration")]
    public double Duration { get; init; }

    [JsonPropertyName("segments")]
    public IReadOnlyList<Segment> Segments { get; init; } = [];

    [JsonPropertyName("speaker_separation_error")]
    public string? SpeakerSeparationError { get; init; }
}

public sealed record Segment
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("start")]
    public double Start { get; init; }

    [JsonPropertyName("end")]
    public double End { get; init; }

    [JsonPropertyName("score")]
    public double Score { get; init; }

    [JsonPropertyName("speaker")]
    public string? Speaker { get; init; }

    [JsonPropertyName("words")]
    public IReadOnlyList<Word> Words { get; init; } = [];
}

public sealed record Word
{
    [JsonPropertyName("word")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("start")]
    public double Start { get; init; }

    [JsonPropertyName("end")]
    public double End { get; init; }

    [JsonPropertyName("speaker")]
    public string? Speaker { get; init; }

    [JsonPropertyName("score")]
    public double Score { get; init; }
}

public interface ITranscriptionEngine
{
    Task<WhisperResult> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<string>? logProgress = null,
        CancellationToken cancellationToken = default);
}
