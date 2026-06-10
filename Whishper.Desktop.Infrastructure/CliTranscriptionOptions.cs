namespace Whishper.Desktop.Infrastructure;

public sealed record CliTranscriptionOptions(
    string PythonExecutable,
    string ScriptPath,
    string WorkingDirectory)
{
    public IReadOnlyList<string> AdditionalPathDirectories { get; init; } = [];
}
