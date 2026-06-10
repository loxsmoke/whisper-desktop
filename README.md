# Whishper Desktop

Whishper Desktop is a local Avalonia desktop app for transcribing audio and
video files with FasterWhisper. The UI is written in C#/.NET, and transcription
runs through a local Python worker.

## Prerequisites

### Required

- Windows.
- .NET SDK 10.0 or newer, because the projects target `net10.0`.
- Python 3.10 or newer, available through one of:
  - `py -3`
  - `python`
  - `python3`

### Optional: GPU Transcription

- NVIDIA GPU with a current driver.
- CUDA 12 runtime/toolkit containing `cublas64_12.dll`.
- The app can find CUDA from `PATH`, `CUDA_PATH`, `CUDA_PATH_V12*`, or NVIDIA
  CUDA Toolkit registry entries. It does not need CUDA DLLs copied into the app
  folder.

### Optional: Speaker Separation

- [Hugging Face account](https://huggingface.co/join).
- [Hugging Face read token](https://huggingface.co/settings/tokens).
- Accepted access terms for these pyannote models:
  - [pyannote/speaker-diarization-3.1](https://huggingface.co/pyannote/speaker-diarization-3.1)
  - [pyannote/segmentation-3.0](https://huggingface.co/pyannote/segmentation-3.0)
  - [pyannote/speaker-diarization-community-1](https://huggingface.co/pyannote/speaker-diarization-community-1)

## Run The App

From the repo root:

```powershell
dotnet run --project Whishper.Desktop.App
```

On first run, the build target bootstraps the Python worker:

1. Creates `.venv` in the repo root.
2. Installs `workers/faster-whisper-cli/requirements.txt`.
3. Installs `faster-whisper` and `pyannote.audio`.
4. If CUDA 12 is detected, verifies PyTorch can use CUDA.
5. If PyTorch is CPU-only, installs CUDA-enabled `torch` and `torchaudio`.

The first run can take a while because Python packages and Whisper models are
large. Later runs reuse the venv and downloaded models.

## Verify Setup

Build:

```powershell
dotnet build Whishper.Desktop.App\Whishper.Desktop.App.csproj -v minimal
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

1. Click `Browse` and choose a local audio or video file.
2. Pick a Whisper model.
3. Pick `auto` or a language code.
4. Pick `cpu` or `cuda`.
5. Optional: paste a Hugging Face token and enable `Separate speakers`.
6. Click `Transcribe`.
7. Copy or save the transcript when complete.
8. If speaker labels are present, use `Rename Speakers` to assign display names.

## Whisper Models

The app downloads FasterWhisper models from Hugging Face using this pattern:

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

Model files are stored under:

```text
%LOCALAPPDATA%\WhishperDesktop\stage1\models
```

## CUDA Notes

CUDA is optional. CPU transcription works without it.

When CUDA is available, the app:

- Shows `cuda` in the device selector.
- Prepends the CUDA Toolkit `bin` directory to the Python worker process `PATH`.
- Passes the same directory to Python through `WHISHPER_DLL_DIRECTORIES`.
- Calls `os.add_dll_directory(...)` in the worker before loading CUDA native
  libraries.

This lets the app use an installed CUDA Toolkit without copying
`cublas64_12.dll` or changing the global system PATH.

If CUDA was installed while the app was already open, restart the app.

## Hugging Face Speaker Separation Setup

Speaker separation uses `pyannote.audio`. Transcription works without a Hugging
Face token, but speaker separation requires one.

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
%LOCALAPPDATA%\WhishperDesktop\settings.json
```

You can also provide the token with an environment variable:

```powershell
$env:WHISHPER_HF_TOKEN = "hf_..."
dotnet run --project Whishper.Desktop.App
```

When GPU speaker separation is active, the worker log includes a message like:

```text
Using CUDA for speaker separation on NVIDIA GeForce ...
```

If PyTorch cannot see CUDA, speaker separation falls back to CPU and logs the
Torch version and CUDA status.

## Environment Overrides

- `WHISHPER_DESKTOP_PYTHON`: use a custom Python interpreter and skip the
  repo-local venv bootstrap.
- `WHISHPER_DESKTOP_CLI`: use a custom worker script path.
- `WHISHPER_HF_TOKEN`: provide the Hugging Face token without saving it in the
  app settings file.
- `SkipWhishperPythonBootstrap=true`: skip the MSBuild Python bootstrap target.
- `SkipWhishperCudaTorchInstall=true`: skip automatic CUDA PyTorch installation.

Example:

```powershell
$env:WHISHPER_DESKTOP_PYTHON = "C:\Python313\python.exe"
dotnet run --project Whishper.Desktop.App
```

## Current Limitations

- One active transcription at a time.
- Transcript save is text-only.
- No job history.
- No subtitle editor.
- No SRT/VTT export yet.
- No translation flow yet.
- No URL ingestion or `yt-dlp` support yet.
