using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Whishper.Desktop.Core;

namespace Whishper.Desktop.Infrastructure;

public sealed class CliTranscriptionEngine : ITranscriptionEngine
{
    private readonly CliTranscriptionOptions _options;

    public CliTranscriptionEngine(CliTranscriptionOptions options)
    {
        _options = options;
    }

    public async Task<WhisperResult> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<string>? logProgress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(request.FilePath))
        {
            throw new FileNotFoundException("Audio file was not found.", request.FilePath);
        }

        if (!File.Exists(_options.ScriptPath))
        {
            throw new FileNotFoundException("FasterWhisper CLI script was not found.", _options.ScriptPath);
        }

        Directory.CreateDirectory(_options.WorkingDirectory);
        var outputPath = Path.Combine(_options.WorkingDirectory, $"transcript-{Guid.NewGuid():N}.json");

        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = _options.PythonExecutable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        process.StartInfo.ArgumentList.Add(_options.ScriptPath);
        process.StartInfo.ArgumentList.Add("--file");
        process.StartInfo.ArgumentList.Add(request.FilePath);
        process.StartInfo.ArgumentList.Add("--model-size");
        process.StartInfo.ArgumentList.Add(request.ModelSize);
        process.StartInfo.ArgumentList.Add("--language");
        process.StartInfo.ArgumentList.Add(request.Language);
        process.StartInfo.ArgumentList.Add("--device");
        process.StartInfo.ArgumentList.Add(request.Device);
        process.StartInfo.ArgumentList.Add("--output");
        process.StartInfo.ArgumentList.Add(outputPath);
        process.StartInfo.ArgumentList.Add("--models-dir");
        process.StartInfo.ArgumentList.Add(Path.Combine(_options.WorkingDirectory, "models"));
        PrependPathDirectories(process.StartInfo, _options.AdditionalPathDirectories);
        AddWorkerDllDirectories(process.StartInfo, _options.AdditionalPathDirectories);

        if (request.SeparateSpeakers && !string.IsNullOrWhiteSpace(request.HuggingFaceToken))
        {
            process.StartInfo.ArgumentList.Add("--diarize");
            process.StartInfo.Environment["WHISHPER_HF_TOKEN"] = request.HuggingFaceToken;
        }

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        process.OutputDataReceived += (_, args) =>
        {
            if (args.Data is null)
            {
                return;
            }

            stdout.AppendLine(args.Data);
            logProgress?.Report(args.Data);
        };

        process.ErrorDataReceived += (_, args) =>
        {
            if (args.Data is null)
            {
                return;
            }

            stderr.AppendLine(args.Data);
            logProgress?.Report(args.Data);
        };

        logProgress?.Report("Starting FasterWhisper CLI...");
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start FasterWhisper CLI process.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            throw;
        }

        if (process.ExitCode != 0)
        {
            var error = stderr.Length > 0 ? stderr.ToString() : stdout.ToString();
            if (request.Device == "cuda" && error.Contains("cublas64_12.dll", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "CUDA transcription failed because NVIDIA cuBLAS was not found or could not be loaded. Select the CPU device, or install the CUDA 12 runtime and restart the app.");
            }

            throw new InvalidOperationException($"FasterWhisper CLI failed with exit code {process.ExitCode}.{Environment.NewLine}{error}");
        }

        if (!File.Exists(outputPath))
        {
            throw new FileNotFoundException("FasterWhisper CLI completed but did not write output JSON.", outputPath);
        }

        await using var output = File.OpenRead(outputPath);
        var result = await JsonSerializer.DeserializeAsync<WhisperResult>(
            output,
            new JsonSerializerOptions(JsonSerializerDefaults.Web),
            cancellationToken);

        return result ?? throw new InvalidOperationException("FasterWhisper CLI returned empty JSON.");
    }

    private static void PrependPathDirectories(ProcessStartInfo startInfo, IReadOnlyList<string> directories)
    {
        if (directories.Count == 0)
        {
            return;
        }

        var existingPath = startInfo.Environment.TryGetValue("PATH", out var path)
            ? path
            : Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

        startInfo.Environment["PATH"] = string.Join(Path.PathSeparator, directories) +
            Path.PathSeparator +
            existingPath;
    }

    private static void AddWorkerDllDirectories(ProcessStartInfo startInfo, IReadOnlyList<string> directories)
    {
        if (directories.Count == 0)
        {
            return;
        }

        startInfo.Environment["WHISHPER_DLL_DIRECTORIES"] = string.Join(Path.PathSeparator, directories);
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best-effort cancellation cleanup.
        }
    }
}
