using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using Whisper.Desktop.Core;
using Whisper.Desktop.Infrastructure;

namespace Whisper.Desktop.App;

public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private readonly ITranscriptionEngine _transcriptionEngine;
    private AppSettings _settings;
    private string _selectedFilePath = string.Empty;
    private string _modelSize = "small";
    private string _language = "auto";
    private string _device = "cpu";
    private string _huggingFaceToken = string.Empty;
    private TranscriptionStatus _status = TranscriptionStatus.Idle;
    private string _statusMessage = "Choose a local file to begin.";
    private string _transcriptText = "Transcript will appear here.";
    private bool _speakerSeparationEnabled;
    private bool _addTimestamps;
    private bool _speakerSeparationSupported = true;
    private double _progressValue;
    private TranscriptDocument? _transcriptDocument;

    public MainWindowViewModel(
        ITranscriptionEngine transcriptionEngine,
        AppSettings settings,
        bool speakerSeparationSupported = true)
    {
        _transcriptionEngine = transcriptionEngine;
        _settings = settings;
        _speakerSeparationSupported = speakerSeparationSupported;
        _modelSize = Models.Contains(settings.ModelSize) ? settings.ModelSize : "small";
        _language = Languages.Contains(settings.Language) ? settings.Language : "auto";
        _device = Devices.Contains(settings.Device) ? settings.Device : "cpu";
        _huggingFaceToken = settings.HuggingFaceToken;
        _speakerSeparationEnabled = settings.SeparateSpeakers && IsSpeakerSeparationAvailable;
        _addTimestamps = settings.AddTimestamps;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<string> Models { get; } =
    [
        "tiny",
        "tiny.en",
        "base",
        "base.en",
        "small",
        "small.en",
        "medium",
        "medium.en",
        "large-v2",
        "large-v3"
    ];

    public IReadOnlyList<string> Languages { get; } =
    [
        "auto", "ar", "be", "bg", "bn", "ca", "cs", "cy", "da", "de", "el", "en",
        "es", "fr", "it", "ja", "nl", "pl", "pt", "ru", "sk", "sl", "sv", "tk", "tr", "zh"
    ];

    public IReadOnlyList<string> Devices { get; } = GetAvailableDevices();

    public bool IsSpeakerSeparationAvailable =>
        _speakerSeparationSupported && !string.IsNullOrWhiteSpace(EffectiveHuggingFaceToken);

    public bool IsSpeakerSeparationUnavailable => !IsSpeakerSeparationAvailable;

    public string SpeakerSeparationUnavailableMessage =>
        _speakerSeparationSupported
            ? "Add a token to enable speaker separation."
            : "Speaker separation requires the Python engine.";

    private string EffectiveHuggingFaceToken =>
        !string.IsNullOrWhiteSpace(HuggingFaceToken)
            ? HuggingFaceToken
            : Environment.GetEnvironmentVariable("WHISPER_HF_TOKEN") ?? string.Empty;

    public string SelectedFilePath
    {
        get => _selectedFilePath;
        set
        {
            if (SetField(ref _selectedFilePath, value))
            {
                OnPropertyChanged(nameof(CanStart));
            }
        }
    }

    public string ModelSize
    {
        get => _modelSize;
        set
        {
            if (SetField(ref _modelSize, value))
            {
                SaveSettings(_settings with { ModelSize = value });
            }
        }
    }

    public string Language
    {
        get => _language;
        set
        {
            if (SetField(ref _language, value))
            {
                SaveSettings(_settings with { Language = value });
            }
        }
    }

    public string Device
    {
        get => _device;
        set
        {
            if (SetField(ref _device, value))
            {
                SaveSettings(_settings with { Device = value });
            }
        }
    }

    public string HuggingFaceToken
    {
        get => _huggingFaceToken;
        set
        {
            if (!SetField(ref _huggingFaceToken, value))
            {
                return;
            }

            SaveSettings(_settings with { HuggingFaceToken = value });
            OnPropertyChanged(nameof(IsSpeakerSeparationAvailable));
            OnPropertyChanged(nameof(IsSpeakerSeparationUnavailable));
            OnPropertyChanged(nameof(SpeakerSeparationUnavailableMessage));
            if (!IsSpeakerSeparationAvailable)
            {
                SpeakerSeparationEnabled = false;
            }
        }
    }

    public bool SpeakerSeparationEnabled
    {
        get => _speakerSeparationEnabled;
        set
        {
            var enabled = value && IsSpeakerSeparationAvailable;
            if (SetField(ref _speakerSeparationEnabled, enabled))
            {
                SaveSettings(_settings with { SeparateSpeakers = enabled });
            }
        }
    }

    public bool AddTimestamps
    {
        get => _addTimestamps;
        set
        {
            if (SetField(ref _addTimestamps, value))
            {
                SaveSettings(_settings with { AddTimestamps = value });
                RenderTranscriptDocument();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetField(ref _statusMessage, value);
    }

    public string TranscriptText
    {
        get => _transcriptText;
        private set
        {
            if (SetField(ref _transcriptText, value))
            {
                OnPropertyChanged(nameof(HasTranscript));
                OnPropertyChanged(nameof(HasRenamableSpeakers));
            }
        }
    }

    public bool CanStart => _status != TranscriptionStatus.Running && File.Exists(SelectedFilePath);

    public bool IsError => _status == TranscriptionStatus.Error;

    public bool IsProgressVisible => _status == TranscriptionStatus.Running;

    public double ProgressValue
    {
        get => _progressValue;
        private set => SetField(ref _progressValue, value);
    }

    public bool HasTranscript => _status == TranscriptionStatus.Done && !string.IsNullOrWhiteSpace(TranscriptText);

    public bool HasRenamableSpeakers => HasTranscript && _transcriptDocument?.DetectedSpeakers.Count > 0;

    public string SuggestedTranscriptFileName
    {
        get
        {
            var baseName = string.IsNullOrWhiteSpace(SelectedFilePath)
                ? "transcript"
                : Path.GetFileNameWithoutExtension(SelectedFilePath);

            return $"{baseName}.txt";
        }
    }

    public static MainWindowViewModel CreateDefault()
    {
        var workingDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WhisperDesktop",
            "stage1");

        var settings = AppSettingsStore.Load();
        if (UseWhisperNetTranscriptionEngine())
        {
            return new MainWindowViewModel(
                new WhisperNetTranscriptionEngine(
                    new WhisperNetTranscriptionOptions(workingDirectory)),
                settings,
                speakerSeparationSupported: false);
        }

        var defaultScriptPath = Path.Combine(
            AppContext.BaseDirectory,
            "workers",
            "faster-whisper-cli",
            "transcribe_cli.py");

        var pythonExecutable = Environment.GetEnvironmentVariable("WHISPER_DESKTOP_PYTHON");
        if (string.IsNullOrWhiteSpace(pythonExecutable))
        {
            pythonExecutable = FindWorkspacePython() ?? "python";
        }

        var scriptPath = Environment.GetEnvironmentVariable("WHISPER_DESKTOP_CLI");
        if (string.IsNullOrWhiteSpace(scriptPath))
        {
            scriptPath = defaultScriptPath;
        }

        var cudaBinDirectories = CudaRuntimeLocator.FindCuda12BinDirectories();

        return new MainWindowViewModel(
            new CliTranscriptionEngine(
                new CliTranscriptionOptions(
                    pythonExecutable,
                    scriptPath,
                    workingDirectory)
                {
                    AdditionalPathDirectories = cudaBinDirectories
                }),
            settings);
    }

    private static bool UseWhisperNetTranscriptionEngine()
    {
        var engine = Environment.GetEnvironmentVariable("WHISPER_DESKTOP_ENGINE");
        return string.Equals(engine, "dotnet", StringComparison.OrdinalIgnoreCase)
            || string.Equals(engine, "whisper.net", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindWorkspacePython()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            foreach (var candidate in GetWorkspacePythonCandidates(directory.FullName))
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            directory = directory.Parent;
        }

        return null;
    }

    private static IEnumerable<string> GetWorkspacePythonCandidates(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(directory, ".venv", "Scripts", "python.exe");
        }

        yield return Path.Combine(directory, ".venv", "bin", "python");
        yield return Path.Combine(directory, ".venv", "bin", "python3");
    }

    private static IReadOnlyList<string> GetAvailableDevices()
    {
        return IsCudaRuntimeAvailable()
            ? ["cpu", "cuda"]
            : ["cpu"];
    }

    private static bool IsCudaRuntimeAvailable()
    {
        return CudaRuntimeLocator.FindCuda12BinDirectories().Count > 0;
    }

    public async Task TranscribeAsync()
    {
        if (!CanStart)
        {
            StatusMessage = "Choose an existing local file first.";
            return;
        }

        SetStatus(TranscriptionStatus.Running, "Transcribing...");
        ProgressValue = 0;
        _transcriptDocument = null;
        TranscriptText = string.Empty;
        OnPropertyChanged(nameof(HasRenamableSpeakers));
        var runLog = new List<string>();

        try
        {
            var progress = new Progress<string>(message =>
            {
                if (!string.IsNullOrWhiteSpace(message))
                {
                    runLog.Add(message);
                    ApplyProgressMessage(message);
                }
            });

            var result = await _transcriptionEngine.TranscribeAsync(
                new TranscriptionRequest(
                    SelectedFilePath,
                    ModelSize,
                    Language,
                    Device,
                    SpeakerSeparationEnabled,
                    EffectiveHuggingFaceToken),
                progress);

            _transcriptDocument = TranscriptDocument.FromResult(result);
            var transcriptText = _transcriptDocument.RenderText(AddTimestamps);
            TranscriptText = string.IsNullOrWhiteSpace(transcriptText)
                ? "(No transcript text returned.)"
                : transcriptText;
            ProgressValue = 100;
            var status = string.IsNullOrWhiteSpace(result.SpeakerSeparationError)
                ? $"Done. Language: {result.Language}, duration: {result.Duration:0.0}s."
                : $"Done without speaker labels. Language: {result.Language}, duration: {result.Duration:0.0}s.";
            SetStatus(TranscriptionStatus.Done, status);
        }
        catch (Exception ex)
        {
            TranscriptText = BuildErrorText(ex, runLog);
            _transcriptDocument = null;
            ProgressValue = 0;
            SetStatus(TranscriptionStatus.Error, "Transcription failed. See details below.");
        }
    }

    public IReadOnlyList<SpeakerRenameEntry> GetSpeakerRenameEntries()
    {
        return _transcriptDocument?.GetSpeakerRenameEntries() ?? [];
    }

    public void RenameSpeakers(IReadOnlyDictionary<string, string> speakerNames)
    {
        if (_transcriptDocument is null)
        {
            return;
        }

        _transcriptDocument.RenameSpeakers(speakerNames);
        RenderTranscriptDocument();
    }

    private void RenderTranscriptDocument()
    {
        if (_transcriptDocument is null)
        {
            return;
        }

        var transcriptText = _transcriptDocument.RenderText(AddTimestamps);
        TranscriptText = string.IsNullOrWhiteSpace(transcriptText)
            ? "(No transcript text returned.)"
            : transcriptText;
    }

    private static string BuildErrorText(Exception exception, IReadOnlyList<string> runLog)
    {
        var details = new StringBuilder();
        details.AppendLine("Transcription failed.");
        details.AppendLine();
        details.AppendLine(exception.Message);

        if (runLog.Count == 0)
        {
            return details.ToString().Trim();
        }

        if (exception.Message.Contains("WHISPER_PROGRESS|", StringComparison.Ordinal))
        {
            return details.ToString().Trim();
        }

        details.AppendLine();
        details.AppendLine("Worker log:");
        foreach (var message in runLog)
        {
            details.AppendLine(message);
        }

        return details.ToString().Trim();
    }

    private void ApplyProgressMessage(string message)
    {
        const string prefix = "WHISPER_PROGRESS|";
        if (!message.StartsWith(prefix, StringComparison.Ordinal))
        {
            StatusMessage = message;
            return;
        }

        var parts = message.Split('|', 3);
        if (parts.Length != 3 || !double.TryParse(parts[1], out var percent))
        {
            StatusMessage = message;
            return;
        }

        ProgressValue = Math.Clamp(percent, 0, 100);
        StatusMessage = parts[2];
    }

    private void SetStatus(TranscriptionStatus status, string message)
    {
        _status = status;
        StatusMessage = message;
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(IsProgressVisible));
        OnPropertyChanged(nameof(HasTranscript));
        OnPropertyChanged(nameof(HasRenamableSpeakers));
    }

    private void SaveSettings(AppSettings settings)
    {
        _settings = settings;
        AppSettingsStore.Save(_settings);
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
