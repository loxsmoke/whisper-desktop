using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Whisper.Desktop.Core;
using Whisper.net;
using Whisper.net.Ggml;

namespace Whisper.Desktop.Infrastructure;

public sealed class WhisperNetTranscriptionEngine : ITranscriptionEngine
{
    private const int WhisperSampleRate = 16000;
    private readonly WhisperNetTranscriptionOptions _options;

    public WhisperNetTranscriptionEngine(WhisperNetTranscriptionOptions options)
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

        if (request.SeparateSpeakers)
        {
            logProgress?.Report("Speaker separation is not available in the .NET transcription engine yet.");
        }

        Directory.CreateDirectory(_options.WorkingDirectory);
        Directory.CreateDirectory(_options.ModelsDirectory);

        var modelType = ResolveModelType(request.ModelSize);
        var modelPath = await EnsureModelAsync(modelType, request.ModelSize, logProgress, cancellationToken);
        var wavPath = await PrepareWaveFileAsync(request.FilePath, logProgress, cancellationToken);

        try
        {
            logProgress?.Report($"Loading .NET Whisper model {request.ModelSize} on {request.Device}...");
            using var whisperFactory = WhisperFactory.FromPath(
                modelPath,
                new WhisperFactoryOptions
                {
                    UseGpu = string.Equals(request.Device, "cuda", StringComparison.OrdinalIgnoreCase),
                    UseDtwTimeStamps = true,
                    HeadsPreset = ResolveAlignmentHeadsPreset(modelType)
                });

            var processorBuilder = whisperFactory.CreateBuilder()
                .WithProbabilities()
                .WithTokenTimestamps()
                .WithProgressHandler(progress =>
                    logProgress?.Report($"WHISPER_PROGRESS|{Math.Clamp(progress, 0, 99)}|Transcribing audio..."));

            if (string.Equals(request.Language, "auto", StringComparison.OrdinalIgnoreCase))
            {
                processorBuilder.WithLanguageDetection();
            }
            else
            {
                processorBuilder.WithLanguage(request.Language);
            }

            using var processor = processorBuilder.Build();
            await using var wavStream = File.OpenRead(wavPath);

            var segments = new List<Segment>();
            string language = request.Language == "auto" ? string.Empty : request.Language;

            await foreach (var segment in processor.ProcessAsync(wavStream, cancellationToken))
            {
                if (!string.IsNullOrWhiteSpace(segment.Language))
                {
                    language = segment.Language;
                }

                segments.Add(ToCoreSegment(segment));
            }

            var text = string.Join(" ", segments.Select(segment => segment.Text.Trim()));
            text = string.Join(" ", text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var duration = segments.Count == 0 ? 0 : segments.Max(segment => segment.End);
            logProgress?.Report("WHISPER_PROGRESS|100|Transcription complete.");

            return new WhisperResult
            {
                Text = text,
                Language = string.IsNullOrWhiteSpace(language) ? "unknown" : language,
                Duration = duration,
                Segments = segments,
                SpeakerSeparationError = request.SeparateSpeakers
                    ? "Speaker separation is not available in the .NET transcription engine yet."
                    : null
            };
        }
        finally
        {
            TryDeleteTemporaryFile(wavPath, request.FilePath);
        }
    }

    private async Task<string> EnsureModelAsync(
        GgmlType modelType,
        string modelSize,
        IProgress<string>? logProgress,
        CancellationToken cancellationToken)
    {
        var modelPath = Path.Combine(_options.ModelsDirectory, $"ggml-{NormalizeModelFileName(modelSize)}-q5_1.bin");
        if (File.Exists(modelPath))
        {
            logProgress?.Report($"Model {modelSize} is already available.");
            return modelPath;
        }

        var tempPath = modelPath + ".tmp";
        logProgress?.Report($"Downloading .NET Whisper model {modelSize}...");
        await using (var modelStream = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(
            modelType,
            QuantizationType.Q5_1,
            cancellationToken))
        await using (var fileStream = File.Create(tempPath))
        {
            await modelStream.CopyToAsync(fileStream, cancellationToken);
        }

        File.Move(tempPath, modelPath, overwrite: true);
        logProgress?.Report($"Model {modelSize} downloaded.");
        return modelPath;
    }

    private async Task<string> PrepareWaveFileAsync(
        string inputPath,
        IProgress<string>? logProgress,
        CancellationToken cancellationToken)
    {
        var outputPath = Path.Combine(_options.WorkingDirectory, $"audio-{Guid.NewGuid():N}.wav");
        logProgress?.Report("Converting audio to 16 kHz mono WAV...");

        await Task.Run(
            () =>
            {
                using var reader = new AudioFileReader(inputPath);
                ISampleProvider sampleProvider = reader;
                sampleProvider = ToMono(sampleProvider);
                sampleProvider = new WdlResamplingSampleProvider(sampleProvider, WhisperSampleRate);
                WaveFileWriter.CreateWaveFile16(outputPath, sampleProvider);
            },
            cancellationToken);

        return outputPath;
    }

    private static ISampleProvider ToMono(ISampleProvider sampleProvider)
    {
        return sampleProvider.WaveFormat.Channels switch
        {
            1 => sampleProvider,
            2 => sampleProvider.ToMono(0.5f, 0.5f),
            _ => throw new NotSupportedException(
                $"Audio files with {sampleProvider.WaveFormat.Channels} channels are not supported yet.")
        };
    }

    private static Segment ToCoreSegment(SegmentData segment)
    {
        return new Segment
        {
            Id = Guid.NewGuid().ToString("N"),
            Text = segment.Text,
            Start = segment.Start.TotalSeconds,
            End = segment.End.TotalSeconds,
            Score = Math.Round(segment.Probability, 2),
            Speaker = null,
            Words = ToWords(segment.Tokens)
        };
    }

    private static IReadOnlyList<Word> ToWords(IReadOnlyList<WhisperToken>? tokens)
    {
        if (tokens is null || tokens.Count == 0)
        {
            return [];
        }

        return tokens
            .Where(token => !string.IsNullOrWhiteSpace(token.Text))
            .Select(token => new Word
            {
                Text = token.Text ?? string.Empty,
                Start = TokenTimeToSeconds(token.Start),
                End = TokenTimeToSeconds(token.End),
                Score = Math.Round(token.Probability, 2),
                Speaker = null
            })
            .ToArray();
    }

    private static double TokenTimeToSeconds(long value)
    {
        return Math.Max(0, value) / 100.0;
    }

    private static GgmlType ResolveModelType(string modelSize)
    {
        return modelSize switch
        {
            "tiny" => GgmlType.Tiny,
            "tiny.en" => GgmlType.TinyEn,
            "base" => GgmlType.Base,
            "base.en" => GgmlType.BaseEn,
            "small" => GgmlType.Small,
            "small.en" => GgmlType.SmallEn,
            "medium" => GgmlType.Medium,
            "medium.en" => GgmlType.MediumEn,
            "large-v2" => GgmlType.LargeV2,
            "large-v3" => GgmlType.LargeV3,
            _ => throw new NotSupportedException($"Model size '{modelSize}' is not supported by Whisper.net.")
        };
    }

    private static WhisperAlignmentHeadsPreset ResolveAlignmentHeadsPreset(GgmlType modelType)
    {
        return modelType switch
        {
            GgmlType.Tiny => WhisperAlignmentHeadsPreset.Tiny,
            GgmlType.TinyEn => WhisperAlignmentHeadsPreset.TinyEn,
            GgmlType.Base => WhisperAlignmentHeadsPreset.Base,
            GgmlType.BaseEn => WhisperAlignmentHeadsPreset.BaseEn,
            GgmlType.Small => WhisperAlignmentHeadsPreset.Small,
            GgmlType.SmallEn => WhisperAlignmentHeadsPreset.SmallEn,
            GgmlType.Medium => WhisperAlignmentHeadsPreset.Medium,
            GgmlType.MediumEn => WhisperAlignmentHeadsPreset.MediumEn,
            GgmlType.LargeV1 => WhisperAlignmentHeadsPreset.LargeV1,
            GgmlType.LargeV2 => WhisperAlignmentHeadsPreset.LargeV2,
            GgmlType.LargeV3 => WhisperAlignmentHeadsPreset.LargeV3,
            GgmlType.LargeV3Turbo => WhisperAlignmentHeadsPreset.LargeV3Turbo,
            _ => WhisperAlignmentHeadsPreset.None
        };
    }

    private static string NormalizeModelFileName(string modelSize)
    {
        return modelSize.Replace('.', '-');
    }

    private static void TryDeleteTemporaryFile(string path, string originalInputPath)
    {
        if (string.Equals(path, originalInputPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
