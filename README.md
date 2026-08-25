# Whisper Desktop

Whisper Desktop is a local Avalonia desktop app for transcribing audio files.
The UI is written in C#/.NET and the default transcription engine is the Python
FasterWhisper worker. A .NET Whisper.net engine remains available as an opt-in
backend.

## Prerequisites

### Required

- Windows.
- .NET SDK 10.0 or newer, because the app targets `net10.0-windows`.

### Optional: GPU Transcription

- NVIDIA GPU with a current driver.
- CUDA 12 or newer runtime/toolkit. The Python worker and the opt-in Whisper.net
  engine both enable the `cuda` device when a CUDA 12 Toolkit `bin` directory is
  available.

### Python Worker

- Python 3.10 or newer, available through one of:
  - `py -3`
  - `python`
  - `python3`

### Optional: Speaker Separation With Python

- [Hugging Face account](https://huggingface.co/join).
- [Hugging Face read token](https://huggingface.co/settings/tokens).
- Accepted access terms for these pyannote models:
  - [pyannote/speaker-diarization-3.1](https://huggingface.co/pyannote/speaker-diarization-3.1)
  - [pyannote/segmentation-3.0](https://huggingface.co/pyannote/segmentation-3.0)
  - [pyannote/speaker-diarization-community-1](https://huggingface.co/pyannote/speaker-diarization-community-1)

## Run The App

From the repo root:

```powershell
dotnet run --project Whisper.Desktop.App
```

On first build, the build target bootstraps the Python worker:

1. Creates `.venv` in the repo root.
2. Installs `workers/faster-whisper-cli/requirements.txt`.
3. Installs `faster-whisper` and `pyannote.audio`.
4. If CUDA 12 is detected, verifies PyTorch can use CUDA.
5. If PyTorch is CPU-only, installs CUDA-enabled `torch` and `torchaudio`.

The Python setup can take a while because Python packages and Whisper models are
large.

To run the opt-in .NET Whisper.net engine:

```powershell
$env:WHISPER_DESKTOP_ENGINE = "dotnet"
dotnet run --project Whisper.Desktop.App -p:WhisperDesktopEngine=dotnet
```

On first Whisper.net transcription, the .NET engine downloads the selected ggml
Whisper model. Later runs reuse downloaded models.

## Verify Setup

Build:

```powershell
dotnet build Whisper.Desktop.App\Whisper.Desktop.App.csproj -v minimal
```

Check Python packages:

```powershell
.\.venv\Scripts\python.exe -m pip check
```

Check whether PyTorch can use the GPU for speaker separation:

```powershell
.\.venv\Scripts\python.exe -c "import torch; print(torch.__version__); print(torch.cuda.is_available()); print(torch.version.cuda); print(torch.cuda.get_device_name(0) if torch.cuda.is_available() else 'none')"
```

Expected GPU output has `True` for `torch.cuda.is_available()`.

## Using The App

1. Click `Browse` and choose a local audio file (`.mp3`, `.wav`, `.m4a`, `.m2a`,
   `.aac`, `.flac`, or `.ogg`).
2. Pick a Whisper model.
3. Pick `auto` or a language code.
4. Pick `cpu` or `cuda`.
5. Click `Transcribe`.
6. Copy or save the transcript when complete.

With the default Python engine:

1. Paste a Hugging Face token and enable `Separate speakers`.
2. Click `Transcribe`.
3. Copy or save the transcript when complete.
4. If speaker labels are present, use `Rename Speakers` to assign display names.

## Whisper Models

The default Python engine downloads FasterWhisper models from Hugging Face using
this pattern:

```text
Systran/faster-whisper-{model-size}
```

Available model sizes in the UI:

- `tiny`
- `tiny.en`
- `base`
- `base.en`
- `small`
- `small.en`
- `medium`
- `medium.en`
- `large-v2`
- `large-v3`

The opt-in .NET engine downloads ggml Whisper models through Whisper.net and
stores them under:

```text
%LOCALAPPDATA%\WhisperDesktop\stage1\models\ggml
```

## CUDA Notes

CUDA is optional. CPU transcription works without it.

When CUDA is available, the app:

- Shows `cuda` in the device selector.
- Enables GPU processing in the .NET Whisper factory.

The default Python engine also prepends the CUDA Toolkit `bin` directory to the
worker process `PATH` and passes the same directory through
`WHISPER_DLL_DIRECTORIES`.

If CUDA was installed while the app was already open, restart the app.

## Hugging Face Speaker Separation Setup

Speaker separation uses `pyannote.audio` through the default Python engine.
Transcription works without a Hugging Face token, but speaker separation
requires a token.

Setup:

1. Create or sign in to a [Hugging Face account](https://huggingface.co/join).
2. Create a [read token](https://huggingface.co/settings/tokens).
3. Visit each required model page while signed in and accept the access terms:
   - [pyannote/speaker-diarization-3.1](https://huggingface.co/pyannote/speaker-diarization-3.1)
   - [pyannote/segmentation-3.0](https://huggingface.co/pyannote/segmentation-3.0)
   - [pyannote/speaker-diarization-community-1](https://huggingface.co/pyannote/speaker-diarization-community-1)
4. Paste the token into the app's `Hugging Face token` field.
5. Enable `Separate speakers`.

The token is saved locally in:

```text
%LOCALAPPDATA%\WhisperDesktop\settings.json
```

You can also provide the token with an environment variable:

```powershell
$env:WHISPER_DESKTOP_ENGINE = "python"
$env:WHISPER_HF_TOKEN = "hf_..."
dotnet run --project Whisper.Desktop.App -p:WhisperDesktopEngine=python
```

When GPU speaker separation is active, the worker log includes a message like:

```text
Using CUDA for speaker separation on NVIDIA GeForce ...
```

If PyTorch cannot see CUDA, speaker separation falls back to CPU and logs the
Torch version and CUDA status.

## Environment Overrides

- `WHISPER_DESKTOP_ENGINE=dotnet`: use the opt-in .NET Whisper.net engine
  instead of the default Python worker.
- `WHISPER_DESKTOP_PYTHON`: use a custom Python interpreter and skip the
  repo-local venv bootstrap.
- `WHISPER_DESKTOP_CLI`: use a custom worker script path.
- `WHISPER_HF_TOKEN`: provide the Hugging Face token without saving it in the
  app settings file.
- `SkipWhisperPythonBootstrap=true`: skip the MSBuild Python bootstrap target.
- `SkipWhisperCudaTorchInstall=true`: skip automatic CUDA PyTorch installation.

Example:

```powershell
$env:WHISPER_DESKTOP_PYTHON = "C:\Python313\python.exe"
dotnet run --project Whisper.Desktop.App -p:WhisperDesktopEngine=python
```

## Current Limitations

- One active transcription at a time.
- Transcript save is text-only.
- Speaker separation is Python-only.
- Video ingestion is Python-only.
- No job history.
- No subtitle editor.
- No SRT/VTT export yet.
- No translation flow yet.
- No URL ingestion or `yt-dlp` support yet.
