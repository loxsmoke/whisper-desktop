namespace Whisper.Desktop.Infrastructure;

public sealed record WhisperNetTranscriptionOptions(string WorkingDirectory)
{
    public string ModelsDirectory => Path.Combine(WorkingDirectory, "models", "ggml");
}
