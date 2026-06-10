# Whishper Desktop Implementation Spec

## Table of Contents

1. [Purpose](#1-purpose)
2. [Current Solution Layout](#2-current-solution-layout)
3. [Runtime Flow](#3-runtime-flow)
4. [UI Surface](#4-ui-surface)
5. [Settings](#5-settings)
6. [Worker Data](#6-worker-data)
7. [Python Bootstrap](#7-python-bootstrap)
8. [CUDA Discovery and DLL Loading](#8-cuda-discovery-and-dll-loading)
9. [Transcription Engine Contract](#9-transcription-engine-contract)
10. [Python Worker Contract](#10-python-worker-contract)
11. [Speaker Separation](#11-speaker-separation)
12. [Transcript Rendering](#12-transcript-rendering)
13. [Error Handling](#13-error-handling)
14. [Implemented Features](#14-implemented-features)
15. [Not Implemented](#15-not-implemented)
16. [Verification Commands](#16-verification-commands)
17. [Near-Term Backlog](#17-near-term-backlog)

## 1. Purpose

Whishper Desktop is a local-first Avalonia desktop app for transcribing one
audio or video file at a time with FasterWhisper. The app runs the UI in .NET
and delegates transcription and optional speaker separation to a local Python
CLI worker.

The current implementation is not a full migration of the original web stack.
It does not include a transcription library, job queue, editor, translation,
URL ingestion, MongoDB, WebSockets, or a local HTTP service.

## 2. Current Solution Layout

```text
Whishper.Desktop.slnx
Whishper.Desktop.App/
  Avalonia UI, settings, transcript rendering, speaker renaming
Whishper.Desktop.Core/
  Shared models and ITranscriptionEngine
Whishper.Desktop.Infrastructure/
  Python CLI process runner and CUDA runtime discovery
workers/
  faster-whisper-cli/
    transcribe_cli.py
    requirements.txt
tools/
  bootstrap-python-worker.ps1
```

## 3. Runtime Flow

1. The user launches the app with `dotnet run --project Whishper.Desktop.App`
   or by running the built Avalonia executable.
2. The app project build target runs `tools/bootstrap-python-worker.ps1` unless
   `SkipWhishperPythonBootstrap=true`.
3. The bootstrap script creates or reuses the repo-local `.venv`.
4. The bootstrap installs `workers/faster-whisper-cli/requirements.txt`.
5. If CUDA 12 is detected and CUDA PyTorch is not available, the bootstrap
   installs CUDA-enabled `torch` and `torchaudio` wheels from the PyTorch CUDA
   12.8 wheel index.
6. The Avalonia app starts with `MainWindowViewModel.CreateDefault()`.
7. The user selects a local media file, model, language, device, timestamp
   rendering option, and optionally speaker separation.
8. The app invokes `workers/faster-whisper-cli/transcribe_cli.py` as a child
   process.
9. The worker downloads the requested FasterWhisper model if needed, transcribes
   the file, optionally runs pyannote speaker diarization, and writes a result
   JSON file.
10. The app reads the JSON result, renders transcript text, and exposes copy,
    save, and speaker rename actions.

## 4. UI Surface

The main window is a single-screen workflow:

- File picker for local audio/video files.
- Model selector:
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
- Language selector:
  - `auto`, `ar`, `be`, `bg`, `bn`, `ca`, `cs`, `cy`, `da`, `de`, `el`, `en`,
    `es`, `fr`, `it`, `ja`, `nl`, `pl`, `pt`, `ru`, `sk`, `sl`, `sv`, `tk`,
    `tr`, `zh`
- Device selector:
  - `cpu`
  - `cuda` only when CUDA 12 cuBLAS is discoverable
- Hugging Face token input for speaker separation.
- `Separate speakers` checkbox, enabled only when a token is available either
  in settings or `WHISHPER_HF_TOKEN`.
- `Add timestamp` checkbox for rendered speaker blocks.
- Status text and progress bar.
- Transcript output pane.
- Error copy button when transcription fails.
- Copy transcript button after success.
- Save transcript button after success.
- Rename speakers button when speaker labels are present.

The save action currently writes a UTF-8 `.txt` transcript. There is no JSON,
SRT, VTT, subtitle editor, or translation export in the current app.

## 5. Settings

Settings are stored as JSON at:

```text
%LOCALAPPDATA%\WhishperDesktop\settings.json
```

Current settings:

- `huggingFaceToken`
- `modelSize`
- `language`
- `device`
- `separateSpeakers`
- `addTimestamps`

The app tolerates missing or invalid settings by falling back to defaults.

## 6. Worker Data

Worker scratch data and model downloads are stored under:

```text
%LOCALAPPDATA%\WhishperDesktop\stage1
```

The C# process runner writes each transcription result to:

```text
%LOCALAPPDATA%\WhishperDesktop\stage1\transcript-{guid}.json
```

Downloaded FasterWhisper models are stored under:

```text
%LOCALAPPDATA%\WhishperDesktop\stage1\models
```

The app does not currently persist a job history or managed media library.

## 7. Python Bootstrap

`Whishper.Desktop.App.csproj` runs the `PreparePythonWorker` MSBuild target
before normal builds, except for design-time builds or when
`SkipWhishperPythonBootstrap=true`.

The bootstrap script:

- Locates Python 3.10 or newer through `py -3`, `python`, or `python3`.
- Creates `.venv` in the repo root when needed.
- Verifies the venv Python executable can run.
- Installs and upgrades `pip`.
- Installs `workers/faster-whisper-cli/requirements.txt`.
- Hashes `requirements.txt` into `.venv\.whishper-worker-requirements.sha256`
  so later builds can skip repeated installs.
- Detects CUDA 12 from `CUDA_PATH`, `CUDA_PATH_V12*`, and NVIDIA CUDA Toolkit
  registry keys.
- Validates CUDA candidates by checking for `bin\cublas64_12.dll`.
- Installs CUDA-enabled `torch` and `torchaudio` when CUDA 12 is present but
  `torch.cuda.is_available()` is false.

Bootstrap overrides:

- `WHISHPER_DESKTOP_PYTHON`: use a custom Python interpreter and skip workspace
  venv bootstrap.
- `SkipWhishperPythonBootstrap=true`: skip the MSBuild bootstrap target.
- `SkipWhishperCudaTorchInstall=true`: skip CUDA PyTorch installation.

## 8. CUDA Discovery and DLL Loading

CUDA support is intentionally discovered without scanning the whole filesystem.

The app checks:

- Existing `PATH` entries.
- `CUDA_PATH`.
- `CUDA_PATH_V12*`.
- `HKLM\SOFTWARE\NVIDIA Corporation\GPU Computing Toolkit\CUDA\v12.*`.
- `HKLM\SOFTWARE\WOW6432Node\NVIDIA Corporation\GPU Computing Toolkit\CUDA\v12.*`.

Only directories containing `cublas64_12.dll` are accepted. Accepted CUDA `bin`
directories are:

- Prepended to the Python worker process `PATH`.
- Passed to the worker through `WHISHPER_DLL_DIRECTORIES`.
- Registered inside Python with `os.add_dll_directory(...)` before importing or
  loading FasterWhisper/CTranslate2 CUDA code.

This allows the app to use an installed CUDA Toolkit without copying CUDA DLLs
or changing the global system PATH.

## 9. Transcription Engine Contract

`Whishper.Desktop.Core` defines:

```csharp
public interface ITranscriptionEngine
{
    Task<WhisperResult> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<string>? logProgress = null,
        CancellationToken cancellationToken = default);
}
```

`CliTranscriptionEngine` implements this contract by launching the Python worker
with `ProcessStartInfo`:

- `UseShellExecute = false`
- redirected stdout
- redirected stderr
- hidden child window

Arguments passed to the worker:

- `--file`
- `--model-size`
- `--language`
- `--device`
- `--output`
- `--models-dir`
- `--diarize` when speaker separation is enabled

When speaker separation is enabled, the Hugging Face token is provided through
`WHISHPER_HF_TOKEN`.

Progress and logs are streamed from stdout/stderr to the view model. Messages
that start with `WHISHPER_PROGRESS|` update the progress bar and status text.
Other messages become status text and are included in the error detail log if
the run fails.

Cancellation is supported at the engine level by killing the process tree, but
the current UI does not expose a cancel button.

## 10. Python Worker Contract

The worker is `workers/faster-whisper-cli/transcribe_cli.py`.

Required arguments:

- `--file`
- `--output`

Optional arguments:

- `--model-size`, default `small`
- `--language`, default `auto`
- `--device`, `cpu` or `cuda`, default `cpu`
- `--models-dir`
- `--diarize`
- `--hf-token`
- `--min-speakers`
- `--max-speakers`
- `--num-speakers`

The worker:

- Validates the input file exists.
- Creates the output directory.
- Registers DLL directories from `WHISHPER_DLL_DIRECTORIES`.
- Imports FasterWhisper.
- Downloads the selected model from `Systran/faster-whisper-{model-size}` into
  the configured models directory when missing.
- Loads `WhisperModel(..., compute_type="int8")`.
- Transcribes with `beam_size=5`, `word_timestamps=True`.
- Produces segment and word timing data.
- Optionally runs pyannote speaker diarization.
- Writes JSON using a temporary file followed by atomic replace.

Stable exit codes:

- `0`: success
- `2`: input file missing
- `3`: FasterWhisper import failed
- `4`: model load failed
- `5`: transcription failed

## 11. Speaker Separation

Speaker separation is optional and uses `pyannote.audio`.

Requirements:

- A Hugging Face read token.
- Accepted model access terms for:
  - `pyannote/speaker-diarization-3.1`
  - `pyannote/segmentation-3.0`
  - `pyannote/speaker-diarization-community-1`

Before loading the diarization pipeline, the worker verifies access to all
required repos with `huggingface_hub.HfApi().model_info(...)`.

The worker decodes audio with `faster_whisper.decode_audio`, converts it to a
PyTorch tensor, and passes in-memory waveform data to pyannote. This avoids
depending on pyannote/torchcodec file decoding for the current path.

If `--device cuda` is selected and `torch.cuda.is_available()` is true, the
pyannote pipeline is moved to CUDA and the worker logs:

```text
Using CUDA for speaker separation on {gpu name}...
```

If CUDA is selected but PyTorch cannot see CUDA, the worker falls back to CPU
and logs the installed Torch version and Torch CUDA version.

If speaker separation fails, transcription still succeeds. The worker returns
the transcript without speaker labels and sets `speaker_separation_error`.

## 12. Transcript Rendering

The UI renders successful results through `TranscriptDocument`.

Without speaker labels:

- The transcript is rendered as the worker's combined `text`.

With speaker labels:

- Adjacent segments with the same normalized speaker are grouped.
- Each speaker block is rendered as `Speaker: text`.
- If `Add timestamp` is enabled, the speaker label includes the block start
  offset, for example `SPEAKER_00 (03:12): text`.
- Speaker IDs can be renamed in-memory through the Rename Speakers dialog.

Renames affect rendered text in the current result only. They are not persisted
across app launches.

## 13. Error Handling

The view model catches transcription exceptions and renders:

- A fixed `Transcription failed.` heading.
- The exception message.
- Worker log lines captured during the run, unless the exception already embeds
  raw progress messages.

CUDA cuBLAS load failures are rewritten into a user-facing message that suggests
selecting CPU or installing/restarting after CUDA 12 runtime changes.

## 14. Implemented Features

- Avalonia desktop UI.
- Local media file picker.
- Single active transcription at a time.
- FasterWhisper Python worker invocation.
- Repo-local Python venv bootstrap during `dotnet run`/build.
- Model download and reuse.
- CPU transcription.
- CUDA transcription when CUDA 12 cuBLAS is discoverable.
- CUDA DLL directory registration without copying CUDA DLLs.
- CUDA-enabled PyTorch bootstrap for speaker separation.
- Optional pyannote speaker separation.
- Hugging Face token persistence.
- Settings persistence for model, language, device, token, speaker separation,
  and timestamp rendering.
- Progress reporting.
- Error detail copy.
- Transcript copy.
- UTF-8 text transcript save.
- Speaker rename for the current transcript.

## 15. Not Implemented

- Job queue.
- Job history.
- Persistent transcript library.
- Managed media copy/import.
- JSON, SRT, or VTT export.
- Subtitle segment editor.
- Autosave/manual transcript edits.
- Undo/redo.
- Translation.
- LibreTranslate integration.
- URL ingestion.
- `yt-dlp`.
- Retry UI.
- Cancel UI.
- Packaging/installers.
- Automated tests.

## 16. Verification Commands

Build the app:

```powershell
dotnet build Whishper.Desktop.App\Whishper.Desktop.App.csproj -v minimal
```

Run the app:

```powershell
dotnet run --project Whishper.Desktop.App
```

Verify Python worker dependencies:

```powershell
.\.venv\Scripts\python.exe -m pip check
```

Verify PyTorch CUDA support for speaker separation:

```powershell
.\.venv\Scripts\python.exe -c "import torch; print(torch.__version__); print(torch.cuda.is_available()); print(torch.version.cuda); print(torch.cuda.get_device_name(0) if torch.cuda.is_available() else 'none')"
```

## 17. Near-Term Backlog

1. Add a cancel button wired to the existing cancellation support.
2. Persist completed transcript JSON and speaker rename mappings.
3. Add JSON export of the raw `WhisperResult`.
4. Add SRT/VTT export from segment timings.
5. Add a lightweight transcript history list.
6. Add focused tests for transcript rendering and CLI result deserialization.
7. Package Python/runtime expectations for Windows distribution.

