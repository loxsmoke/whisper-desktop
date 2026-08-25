# Whisper Desktop Implementation Spec

## Table of Contents

1. [Purpose](#1-purpose)
2. [Current Solution Layout](#2-current-solution-layout)
3. [Runtime Flow](#3-runtime-flow)
4. [UI Surface](#4-ui-surface)
5. [Settings](#5-settings)
6. [Worker Data](#6-worker-data)
7. [CUDA Discovery](#7-cuda-discovery)
8. [Transcription Engine Contract](#8-transcription-engine-contract)
9. [Transcript Rendering](#9-transcript-rendering)
10. [Error Handling](#10-error-handling)
11. [Implemented Features](#11-implemented-features)
12. [Not Implemented](#12-not-implemented)
13. [Verification Commands](#13-verification-commands)
14. [Near-Term Backlog](#14-near-term-backlog)

## 1. Purpose

Whisper Desktop is a local-first Avalonia desktop app for transcribing one audio
file at a time. The app runs the UI and transcription backend in .NET and uses
Whisper.net for local transcription.

The current implementation is not a full migration of the original web stack.
It does not include a job queue, editor, translation, URL ingestion, MongoDB,
WebSockets, or a local HTTP service.

## 2. Current Solution Layout

```text
Whisper.Desktop.slnx
Whisper.Desktop.App/
  Avalonia UI, settings, transcript rendering, speaker renaming UI
Whisper.Desktop.Core/
  Shared models and ITranscriptionEngine
Whisper.Desktop.Infrastructure/
  Whisper.net transcription engine and CUDA runtime discovery
```

## 3. Runtime Flow

1. The user launches the app with `dotnet run --project Whisper.Desktop.App`
   or by running the built Avalonia executable.
2. The Avalonia app starts with `MainWindowViewModel.CreateDefault()`.
3. The view model creates `WhisperNetTranscriptionEngine`.
4. The user selects a local audio file, model, language, device, and timestamp
   rendering option.
5. The engine downloads the requested ggml model if needed.
6. The engine converts the input audio to 16 kHz mono WAV.
7. Whisper.net transcribes the prepared WAV and returns segment/token timing
   data.
8. The app renders transcript text and exposes copy and save actions.

## 4. UI Surface

The main window is a single-screen workflow:

- File picker for local audio files.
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
- `Add timestamp` checkbox for rendered speaker blocks if speaker labels exist
  in a result.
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
%LOCALAPPDATA%\WhisperDesktop\settings.json
```

Current settings:

- `modelSize`
- `language`
- `device`
- `addTimestamps`

The app tolerates missing or invalid settings by falling back to defaults.

## 6. Worker Data

Scratch data and model downloads are stored under:

```text
%LOCALAPPDATA%\WhisperDesktop\stage1
```

Downloaded ggml models are stored under:

```text
%LOCALAPPDATA%\WhisperDesktop\stage1\models\ggml
```

Temporary WAV files are deleted after each run. The app does not currently
persist a job history or managed media library.

## 7. CUDA Discovery

CUDA support is intentionally discovered without scanning the whole filesystem.

The app checks:

- Existing `PATH` entries.
- `CUDA_PATH`.
- `CUDA_PATH_V12*`.
- `HKLM\SOFTWARE\NVIDIA Corporation\GPU Computing Toolkit\CUDA\v12.*`.
- `HKLM\SOFTWARE\WOW6432Node\NVIDIA Corporation\GPU Computing Toolkit\CUDA\v12.*`.

Only directories containing `cublas64_12.dll` are accepted. If CUDA is detected,
the UI allows the `cuda` device and `WhisperFactoryOptions.UseGpu` is enabled.

## 8. Transcription Engine Contract

`Whisper.Desktop.Core` defines:

```csharp
public interface ITranscriptionEngine
{
    Task<WhisperResult> TranscribeAsync(
        TranscriptionRequest request,
        IProgress<string>? logProgress = null,
        CancellationToken cancellationToken = default);
}
```

`WhisperNetTranscriptionEngine` implements this contract by:

- Downloading ggml models through `WhisperGgmlDownloader`.
- Preparing input files with NAudio.
- Creating a Whisper.net processor with probabilities, token timestamps, and
  progress callbacks.
- Returning `WhisperResult` with text, language, duration, segments, and words.

## 9. Transcript Rendering

The UI renders successful results through `TranscriptDocument`.

Without speaker labels:

- The transcript is rendered as the combined `text`.

With speaker labels:

- Adjacent segments with the same normalized speaker are grouped.
- Each speaker block is rendered as `Speaker: text`.
- If `Add timestamp` is enabled, the speaker label includes the block start
  offset, for example `SPEAKER_00 (03:12): text`.
- Speaker IDs can be renamed in-memory through the Rename Speakers dialog.

Renames affect rendered text in the current result only. They are not persisted
across app launches.

## 10. Error Handling

The view model catches transcription exceptions and renders:

- A fixed `Transcription failed.` heading.
- The exception message.
- Log lines captured during the run, unless the exception already embeds raw
  progress messages.

## 11. Implemented Features

- Avalonia desktop UI.
- Local audio file picker.
- Single active transcription at a time.
- Whisper.net transcription.
- Model download and reuse.
- CPU transcription.
- CUDA transcription when CUDA 12 cuBLAS is discoverable.
- Settings persistence for model, language, device, and timestamp rendering.
- Progress reporting.
- Error detail copy.
- Transcript copy.
- UTF-8 text transcript save.
- Speaker rename for results that contain speaker labels.

## 12. Not Implemented

- Job queue.
- Job history.
- Persistent transcript library.
- Managed media copy/import.
- JSON, SRT, or VTT export.
- Subtitle segment editor.
- Autosave/manual transcript edits.
- Undo/redo.
- Speaker separation.
- Translation.
- LibreTranslate integration.
- Video ingestion.
- URL ingestion.
- `yt-dlp`.
- Retry UI.
- Cancel UI.
- Packaging/installers.
- Automated tests.

## 13. Verification Commands

Build the app:

```powershell
dotnet build Whisper.Desktop.App\Whisper.Desktop.App.csproj -v minimal
```

Run the app:

```powershell
dotnet run --project Whisper.Desktop.App
```

## 14. Near-Term Backlog

1. Add a cancel button wired to engine cancellation support.
2. Persist completed transcript JSON and speaker rename mappings.
3. Add JSON export of the raw `WhisperResult`.
4. Add SRT/VTT export from segment timings.
5. Add a lightweight transcript history list.
6. Add focused tests for transcript rendering and Whisper.net result mapping.
7. Package Windows distribution artifacts.
