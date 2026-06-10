import argparse
import json
import math
import os
import sys
import uuid
import warnings
from pathlib import Path


_DLL_DIRECTORY_HANDLES = []


def configure_dll_directories() -> None:
    if not hasattr(os, "add_dll_directory"):
        return

    directories = os.environ.get("WHISHPER_DLL_DIRECTORIES")
    if not directories:
        return

    for directory in directories.split(os.pathsep):
        directory = directory.strip()
        if not directory or not Path(directory).is_dir():
            continue

        try:
            _DLL_DIRECTORY_HANDLES.append(os.add_dll_directory(directory))
        except OSError as exc:
            progress(0, f"Unable to register DLL directory {directory}: {exc}")


def progress(percent: int, message: str) -> None:
    print(f"WHISHPER_PROGRESS|{percent}|{message}", file=sys.stderr, flush=True)


def fail(message: str, code: int) -> int:
    print(message, file=sys.stderr)
    return code


def pyannote_access_message() -> str:
    return (
        "Unable to load pyannote speaker diarization. "
        "Check that your Hugging Face token has read access and that you accepted access terms for "
        "pyannote/speaker-diarization-3.1, pyannote/segmentation-3.0, and "
        "pyannote/speaker-diarization-community-1."
    )


def describe_exception(exc: Exception) -> str:
    messages = []
    current: BaseException | None = exc

    while current is not None:
        message = str(current).strip()
        if message:
            messages.append(message)
        current = current.__cause__ or current.__context__

    return " | ".join(messages)


def verify_huggingface_access(token: str) -> None:
    from huggingface_hub import HfApi

    required_repos = [
        "pyannote/speaker-diarization-3.1",
        "pyannote/segmentation-3.0",
        "pyannote/speaker-diarization-community-1",
    ]

    api = HfApi()
    failures = []

    for repo_id in required_repos:
        try:
            api.model_info(repo_id=repo_id, token=token)
        except Exception as exc:
            failures.append(f"{repo_id}: {describe_exception(exc)}")

    if failures:
        raise RuntimeError(
            "Hugging Face access check failed. "
            "Use a read token from https://huggingface.co/settings/tokens and accept access terms for all required pyannote repos. "
            + " ".join(failures)
        )


def patch_pyannote_stats_pool() -> None:
    with warnings.catch_warnings():
        warnings.simplefilter("ignore", UserWarning)
        from pyannote.audio.models.blocks import pooling

    def forward(self, sequences, weights=None):
        if weights is None:
            mean = sequences.mean(dim=-1)
            correction = 1 if sequences.shape[-1] > 1 else 0
            std = sequences.std(dim=-1, correction=correction)
            return pooling.torch.cat([mean, std], dim=-1)

        if weights.dim() == 2:
            has_speaker_dimension = False
            weights = weights.unsqueeze(dim=1)
        else:
            has_speaker_dimension = True

        _, _, num_frames = sequences.size()
        _, num_speakers, num_weights = weights.size()
        if num_frames != num_weights:
            weights = pooling.F.interpolate(weights, size=num_frames, mode="nearest")

        output = pooling.torch.stack(
            [
                pooling._pool(sequences, weights[:, speaker, :])
                for speaker in range(num_speakers)
            ],
            dim=1,
        )

        if not has_speaker_dimension:
            return output.squeeze(dim=1)

        return output

    pooling.StatsPool.forward = forward


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Run FasterWhisper transcription for Whishper Desktop.")
    parser.add_argument("--file", required=True, help="Input audio or video file path.")
    parser.add_argument("--model-size", default="small", help="FasterWhisper model size.")
    parser.add_argument("--language", default="auto", help="Language code or auto.")
    parser.add_argument("--device", default="cpu", choices=["cpu", "cuda"], help="Execution device.")
    parser.add_argument("--output", required=True, help="Output JSON path.")
    parser.add_argument("--models-dir", help="Directory where FasterWhisper models are stored.")
    parser.add_argument("--diarize", action="store_true", help="Separate transcript by speaker.")
    parser.add_argument("--hf-token", help="Hugging Face token for pyannote speaker diarization.")
    parser.add_argument("--min-speakers", type=int, help="Minimum number of speakers for diarization.")
    parser.add_argument("--max-speakers", type=int, help="Maximum number of speakers for diarization.")
    parser.add_argument("--num-speakers", type=int, help="Exact number of speakers for diarization.")
    return parser.parse_args()


def overlap_seconds(start: float, end: float, other_start: float, other_end: float) -> float:
    return max(0.0, min(end, other_end) - max(start, other_start))


def best_speaker_for_interval(start: float, end: float, speaker_turns: list[dict]) -> str | None:
    best_speaker = None
    best_overlap = 0.0

    for turn in speaker_turns:
        overlap = overlap_seconds(start, end, turn["start"], turn["end"])
        if overlap > best_overlap:
            best_overlap = overlap
            best_speaker = turn["speaker"]

    if best_speaker is not None:
        return best_speaker

    if not speaker_turns:
        return None

    midpoint = (start + end) / 2
    nearest_turn = min(
        speaker_turns,
        key=lambda turn: min(abs(midpoint - turn["start"]), abs(midpoint - turn["end"])),
    )
    return nearest_turn["speaker"]


def speaker_turns_from_diarization(diarization) -> list[dict]:
    annotation = getattr(diarization, "exclusive_speaker_diarization", None)
    if annotation is None:
        annotation = getattr(diarization, "speaker_diarization", None)
    if annotation is None:
        annotation = diarization

    if not hasattr(annotation, "itertracks"):
        raise RuntimeError(
            f"Unsupported pyannote diarization output: {type(diarization).__name__}"
        )

    return [
        {"start": turn.start, "end": turn.end, "speaker": speaker}
        for turn, _, speaker in annotation.itertracks(yield_label=True)
    ]


def configure_diarization_device(pipeline, torch, requested_device: str) -> None:
    if requested_device == "cuda" and torch.cuda.is_available():
        device_name = torch.cuda.get_device_name(0) if torch.cuda.device_count() else "CUDA"
        progress(0, f"Using CUDA for speaker separation on {device_name}...")
        pipeline.to(torch.device("cuda"))
        return

    if requested_device == "cuda":
        torch_cuda_version = getattr(torch.version, "cuda", None) or "none"
        progress(
            0,
            f"CUDA was selected, but PyTorch CUDA is unavailable. Falling back to CPU for speaker separation. "
            f"torch={torch.__version__}, torch.cuda={torch_cuda_version}.",
        )
    else:
        progress(0, "Using CPU for speaker separation...")

    pipeline.to(torch.device("cpu"))


def diarize_audio(input_path: Path, args: argparse.Namespace) -> list[dict]:
    matplotlib_config_dir = Path(args.output).parent / "matplotlib-cache"
    matplotlib_config_dir.mkdir(parents=True, exist_ok=True)
    os.environ.setdefault("MPLCONFIGDIR", str(matplotlib_config_dir))

    try:
        import torch
        from faster_whisper import decode_audio
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", UserWarning)
            from pyannote.audio import Pipeline
        patch_pyannote_stats_pool()
    except Exception as exc:
        raise RuntimeError(
            "Speaker separation requires pyannote.audio. Install worker requirements before using diarization."
        ) from exc

    token = args.hf_token or os.environ.get("WHISHPER_HF_TOKEN")
    if not token:
        progress(100, "Speaker separation skipped because WHISHPER_HF_TOKEN is not set.")
        return []

    progress(0, "Checking Hugging Face access...")
    verify_huggingface_access(token)

    progress(0, "Loading speaker diarization model...")
    try:
        pipeline = Pipeline.from_pretrained(
            "pyannote/speaker-diarization-3.1",
            token=token,
        )
    except Exception as exc:
        raise RuntimeError(f"{pyannote_access_message()} Details: {describe_exception(exc)}") from exc

    if pipeline is None:
        raise RuntimeError(pyannote_access_message())

    configure_diarization_device(pipeline, torch, args.device)

    diarization_kwargs = {}
    if args.num_speakers is not None:
        diarization_kwargs["num_speakers"] = args.num_speakers
    if args.min_speakers is not None:
        diarization_kwargs["min_speakers"] = args.min_speakers
    if args.max_speakers is not None:
        diarization_kwargs["max_speakers"] = args.max_speakers

    progress(0, "Separating speakers...")
    audio = decode_audio(str(input_path), sampling_rate=16000)
    waveform = torch.from_numpy(audio).unsqueeze(0)
    diarization = pipeline(
        {"waveform": waveform, "sample_rate": 16000},
        **diarization_kwargs,
    )

    return speaker_turns_from_diarization(diarization)


def split_segments_by_speaker(result_segments: list[dict], speaker_turns: list[dict]) -> list[dict]:
    if not speaker_turns:
        return result_segments

    separated_segments = []

    for segment in result_segments:
        words = segment.get("words") or []
        if not words:
            segment["speaker"] = best_speaker_for_interval(segment["start"], segment["end"], speaker_turns)
            separated_segments.append(segment)
            continue

        speaker_words = []
        for word in words:
            speaker = best_speaker_for_interval(word["start"], word["end"], speaker_turns)
            speaker_word = {**word, "speaker": speaker}
            speaker_words.append(speaker_word)

        current_speaker = None
        current_words = []

        def flush_current_words() -> None:
            if not current_words:
                return

            text = "".join(word["word"] for word in current_words)
            score_values = [word["score"] for word in current_words if word.get("score") is not None]
            separated_segments.append(
                {
                    "id": uuid.uuid4().hex,
                    "text": text,
                    "start": current_words[0]["start"],
                    "end": current_words[-1]["end"],
                    "score": round(sum(score_values) / len(score_values), 2) if score_values else segment["score"],
                    "speaker": current_speaker,
                    "words": current_words.copy(),
                }
            )

        for word in speaker_words:
            speaker = word.get("speaker")
            if current_words and speaker != current_speaker:
                flush_current_words()
                current_words = []

            current_speaker = speaker
            current_words.append(word)

        flush_current_words()

    return separated_segments


def ensure_model(model_size: str, models_dir: Path) -> Path:
    from huggingface_hub import HfApi, hf_hub_download

    repo_id = f"Systran/faster-whisper-{model_size}"
    model_dir = models_dir / f"faster-whisper-{model_size}"

    if model_dir.exists() and any(model_dir.iterdir()):
        progress(100, f"Model {model_size} is already available.")
        return model_dir

    model_dir.mkdir(parents=True, exist_ok=True)
    progress(0, f"Finding files for model {model_size}...")
    files = [
        file
        for file in HfApi().list_repo_files(repo_id=repo_id)
        if not file.startswith(".")
    ]

    total = max(len(files), 1)
    for index, filename in enumerate(files, start=1):
        percent = int((index - 1) / total * 100)
        progress(percent, f"Downloading model file {index}/{total}: {filename}")
        hf_hub_download(
            repo_id=repo_id,
            filename=filename,
            local_dir=str(model_dir),
        )

    progress(100, f"Model {model_size} downloaded.")
    return model_dir


def main() -> int:
    configure_dll_directories()

    args = parse_args()
    input_path = Path(args.file)
    output_path = Path(args.output)

    if not input_path.exists():
        return fail(f"Input file not found: {input_path}", 2)

    output_path.parent.mkdir(parents=True, exist_ok=True)
    models_dir = Path(args.models_dir) if args.models_dir else output_path.parent / "models"

    try:
        from faster_whisper import WhisperModel
    except Exception as exc:
        return fail(f"Unable to import faster_whisper: {exc}", 3)

    language = None if args.language == "auto" else args.language

    try:
        model_path = ensure_model(args.model_size, models_dir)
        progress(100, f"Loading model {args.model_size} on {args.device}...")
        model = WhisperModel(str(model_path), device=args.device, compute_type="int8")
    except Exception as exc:
        return fail(f"Unable to load FasterWhisper model: {exc}", 4)

    try:
        progress(0, f"Transcribing {input_path}...")
        segments, info = model.transcribe(
            str(input_path),
            beam_size=5,
            word_timestamps=True,
            language=language,
        )

        result_segments = []
        for segment in segments:
            if info.duration:
                progress(min(99, int((segment.end / info.duration) * 100)), "Transcribing audio...")

            words = []
            if segment.words is not None:
                words = [
                    {
                        "word": word.word,
                        "start": word.start,
                        "end": word.end,
                        "score": round(word.probability, 2),
                    }
                    for word in segment.words
                ]

            result_segments.append(
                {
                    "id": uuid.uuid4().hex,
                    "text": segment.text,
                    "start": segment.start,
                    "end": segment.end,
                    "score": round(math.exp(segment.avg_logprob), 2),
                    "speaker": None,
                    "words": words,
                }
            )

        speaker_separation_error = None
        if args.diarize:
            try:
                speaker_turns = diarize_audio(input_path, args)
                result_segments = split_segments_by_speaker(result_segments, speaker_turns)
                if not any(segment.get("speaker") for segment in result_segments):
                    speaker_separation_error = "Speaker separation completed but did not return speaker labels."
                    progress(100, speaker_separation_error)
            except Exception as exc:
                speaker_separation_error = f"Speaker separation failed; returning transcript without speakers: {exc}"
                progress(100, speaker_separation_error)

        text = " ".join(segment["text"] for segment in result_segments)
        text = " ".join(text.strip().split())
        result = {
            "text": text,
            "language": info.language,
            "duration": info.duration,
            "segments": result_segments,
            "speaker_separation_error": speaker_separation_error,
        }

        temp_output_path = output_path.with_suffix(output_path.suffix + ".tmp")
        temp_output_path.write_text(json.dumps(result, ensure_ascii=False), encoding="utf-8")
        os.replace(temp_output_path, output_path)
        progress(100, f"Wrote transcript JSON to {output_path}")
        return 0
    except Exception as exc:
        return fail(f"Transcription failed: {exc}", 5)


if __name__ == "__main__":
    raise SystemExit(main())
