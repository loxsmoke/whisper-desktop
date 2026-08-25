# Whisper Desktop

Whisper Desktop is a local Avalonia desktop app for transcribing audio files.
The UI and transcription backend are both written in C#/.NET. Transcription is
powered by Whisper.net.

## Prerequisites

- Windows.
- .NET SDK 10.0 or newer, because the app targets `net10.0-windows`.

### Optional: GPU Transcription

- NVIDIA GPU with a current driver.
- CUDA 12 or newer runtime/toolkit.

When CUDA 12 cuBLAS is discoverable, the app shows `cuda` in the device
selector and enables GPU processing in the Whisper.net factory.

## Run The App

From the repo root:

```powershell
dotnet run --project Whisper.Desktop.App
```

On first transcription, the app downloads the selected ggml Whisper model.
Later runs reuse downloaded models.

## Verify Setup

Build:

```powershell
dotnet build Whisper.Desktop.App\Whisper.Desktop.App.csproj -v minimal
```

## Using The App

1. Click `Browse` and choose a local audio file (`.mp3`, `.wav`, `.m4a`, `.m2a`,
   `.aac`, `.flac`, or `.ogg`).
2. Pick a Whisper model.
3. Pick `auto` or a language code.
4. Pick `cpu` or `cuda`.
5. Click `Transcribe`.
6. Copy or save the transcript when complete.

## Whisper Models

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

Downloaded ggml models are stored under:

```text
%LOCALAPPDATA%\WhisperDesktop\stage1\models\ggml
```

## Settings

Settings are saved locally in:

```text
%LOCALAPPDATA%\WhisperDesktop\settings.json
```

The app stores the selected model, language, device, and timestamp rendering
preference.

## Current Limitations

- One active transcription at a time.
- Transcript save is text-only.
- Audio file ingestion only.
- No speaker separation.
- No job history.
- No subtitle editor.
- No SRT/VTT export yet.
- No translation flow yet.
- No URL ingestion or `yt-dlp` support yet.
