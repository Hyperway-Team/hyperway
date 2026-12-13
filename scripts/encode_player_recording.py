"""Encode Hyperway's opt-in player recording using the captured wall-clock times."""

import argparse
import array
import csv
import json
import math
import re
import subprocess
import sys
import tempfile
import wave
from itertools import pairwise
from pathlib import Path

FRAME_NAME = re.compile(r"frame-\d{6,}\.jpg")


def read_recording(folder, require_audio):
    with (folder / "frames.tsv").open(encoding="utf-8", newline="") as stream:
        frames = [
            (float(row["seconds"]), row["file"])
            for row in csv.DictReader(stream, delimiter="\t")
        ]
    if not frames:
        raise ValueError("No complete recorded video frames.")
    previous = -1.0
    for time, name in frames:
        if not math.isfinite(time) or time < 0 or time <= previous:
            raise ValueError(
                "Frame times must be finite, nonnegative and strictly increasing."
            )
        if not FRAME_NAME.fullmatch(name) or not (folder / name).is_file():
            raise ValueError(f"Missing or invalid recorded JPEG: {name}")
        previous = time
    completed = (folder / "duration.txt").is_file()
    if completed:
        end = float((folder / "duration.txt").read_text(encoding="utf-8"))
        if not math.isfinite(end) or end < previous:
            raise ValueError("Recording end precedes the last frame.")
    else:
        end = previous + 0.125  # A forcibly stopped run has no recorded end time.
    end = max(end, previous + 0.001)

    audio = None
    metadata = folder / "audio.json"
    mix = folder / "mix.wav"
    if metadata.is_file():
        details = json.loads(metadata.read_text(encoding="utf-8"))
        if details["sampleFrames"]:
            with wave.open(str(mix), "rb") as source:
                configuration = (
                    source.getnchannels(),
                    source.getframerate(),
                    source.getnframes(),
                    source.getsampwidth(),
                )
            if configuration != (
                details["channels"],
                details["sampleRate"],
                details["sampleFrames"],
                2,
            ):
                raise ValueError("WAV header and sampler metadata disagree.")
            if not math.isfinite(details["seconds"]) or details["seconds"] < 0:
                raise ValueError("Invalid mixer start time.")
            audio = details
    if require_audio and (not audio or not audio["peak"] or audio["droppedBlocks"]):
        raise ValueError("The listener did not record a complete, audible PCM track.")
    return frames, end, audio, completed


def concat_path(path):
    return "'" + path.as_posix().replace("'", r"'\''") + "'"


def tempo_filter(ratio):
    # Keep each pitch-preserving stage within FFmpeg's high-quality range.
    stages = max(1, math.ceil(abs(math.log2(ratio))))
    return ",".join([f"atempo={ratio ** (1 / stages):.12f}"] * stages)


def clocked_mix(source, audio, end, completed, temp, ffmpeg):
    """Match the exact output sample at each recorded mixer clock anchor."""
    hz = audio["sampleRate"]
    channels = audio["channels"]
    count = audio["sampleFrames"]
    origin = audio["seconds"]
    anchors = audio.get("clockAnchors")
    if anchors is None:
        if not completed:
            return source, "anull"
        if end <= origin:
            raise ValueError("Recording end precedes mixer start.")
        return source, tempo_filter(count / (hz * (end - origin)))
    if len(anchors) < 2 or tuple(anchors[0]) != (0, origin):
        raise ValueError("Missing mixer clock origin.")
    if anchors[-1][0] != count:
        raise ValueError("Missing mixer clock end.")

    destination = temp / "wall-clock-mix.wav"
    overlap = round(0.016 * hz)
    following = round(0.3 * hz)
    tail = array.array("h")
    pcm = "s16le" if sys.byteorder == "little" else "s16be"
    with wave.open(str(source), "rb") as wav, wave.open(str(destination), "wb") as out:
        out.setparams(wav.getparams())
        for (first, start), (last, stop) in pairwise(anchors):
            if (
                not all(map(math.isfinite, (first, start, last, stop)))
                or first != int(first)
                or last != int(last)
                or last <= first
                or stop <= start
            ):
                raise ValueError("Invalid mixer clock interval.")
            first, last = int(first), int(last)
            wav.setpos(first)
            # Each segment gets real following samples for its short crossfade.
            samples = wav.readframes(last - first + following)
            ratio = (last - first) / (hz * (stop - start))
            converted = subprocess.run(
                [
                    ffmpeg,
                    "-v",
                    "error",
                    "-nostdin",
                    "-f",
                    pcm,
                    "-ar",
                    str(hz),
                    "-ac",
                    str(channels),
                    "-i",
                    "pipe:0",
                    "-af",
                    tempo_filter(ratio),
                    "-f",
                    pcm,
                    "pipe:1",
                ],
                input=samples,
                stdout=subprocess.PIPE,
                check=True,
            )
            chunk = array.array("h", converted.stdout)
            frames = round((stop - origin) * hz) - round((start - origin) * hz)
            length = frames * channels
            if len(chunk) < length:
                # At EOF the last analysis window can be shorter than a mixer frame.
                if last != count or length - len(chunk) > 0.15 * hz * channels:
                    raise ValueError(
                        "Tempo filter ended before its mixer clock anchor."
                    )
                chunk.extend([0] * (length - len(chunk)))
            blend = min(overlap, len(tail) // channels, frames)
            for k in range(blend):
                weight = (k + 1) / blend
                for channel in range(channels):
                    i = k * channels + channel
                    chunk[i] = round((1 - weight) * tail[i] + weight * chunk[i])
            out.writeframesraw(chunk[:length].tobytes())
            tail = chunk[length : length + overlap * channels]
    return destination, "anull"


def encode(folder, output, ffmpeg, width, height, frames, end, audio, completed):
    duration = end - frames[0][0]
    ffmpeg = str(Path(ffmpeg).resolve()) if Path(ffmpeg).is_file() else ffmpeg
    ffmpeg_args = [
        ffmpeg,
        "-hide_banner",
        "-nostdin",
        "-n",
        "-f",
        "concat",
        "-safe",
        "0",
    ]
    with tempfile.TemporaryDirectory(prefix="hyperway-recording-") as temp:
        manifest = Path(temp) / "images.ffconcat"
        with manifest.open("w", encoding="utf-8", newline="\n") as stream:
            stream.write("ffconcat version 1.0\n")
            frame_ends = [time for time, _ in frames[1:]] + [end]
            for (time, name), next_time in zip(frames, frame_ends, strict=True):
                stream.write(f"file {concat_path(folder / name)}\n")
                stream.write(
                    f"option framerate 1000\nduration {next_time - time:.6f}\n"
                )
            stream.write(
                f"file {concat_path(folder / frames[-1][1])}\noption framerate 1000\n"
            )
        ffmpeg_args += ["-i", str(manifest)]
        if audio:
            mix, clock = clocked_mix(
                folder / "mix.wav", audio, end, completed, Path(temp), ffmpeg
            )
            off = audio["seconds"] - frames[0][0]
            if off >= 0:
                align = f"adelay={round(off * 1000)}:all=1"
            else:
                align = f"atrim=start={-off:.6f},asetpts=PTS-STARTPTS"
            ffmpeg_args += [
                "-i",
                str(mix),
                "-map",
                "0:v:0",
                "-map",
                "1:a:0",
                "-af",
                f"{clock},{align},apad,atrim=duration={duration:.6f}",
                "-c:a",
                "aac",
                "-b:a",
                "160k",
            ]
        vf = (
            f"scale={width}:{height}:force_original_aspect_ratio=decrease:force_divisible_by=2,"
            f"pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p"
        )
        subprocess.run(
            [
                *ffmpeg_args,
                "-vf",
                vf,
                "-fps_mode:v",
                "vfr",
                "-enc_time_base:v",
                "1:1000",
                "-c:v",
                "libx264",
                "-bf",
                "0",
                "-preset",
                "fast",
                "-crf",
                "19",
                "-movflags",
                "+faststart",
                str(output),
            ],
            check=True,
            cwd=temp,
        )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "folder", type=Path, help="Observation folder or its recording subdirectory"
    )
    parser.add_argument(
        "output",
        nargs="?",
        type=Path,
        help="New .mp4 output; omit to verify the source capture",
    )
    parser.add_argument(
        "--ffmpeg", default="ffmpeg", help="Path to an offline FFmpeg executable"
    )
    parser.add_argument("--size", default="960x540", help="Output width and height")
    parser.add_argument(
        "--require-audio",
        action="store_true",
        help="Require a non-silent listener WAV with zero dropped blocks",
    )
    args = parser.parse_args()
    folder = args.folder.resolve()
    if (folder / "recording").is_dir():
        folder /= "recording"
    try:
        match = re.fullmatch(r"(\d+)x(\d+)", args.size)
        if not match:
            raise ValueError("Use --size WIDTHxHEIGHT.")
        width, height = map(int, match.groups())
        if min(width, height) < 2 or width % 2 or height % 2:
            raise ValueError("Width and height must be positive even numbers.")
        frames, end, audio, completed = read_recording(folder, args.require_audio)
        if args.output:
            if args.output.suffix.lower() != ".mp4":
                raise ValueError("Specify an .mp4 output.")
            encode(
                folder,
                args.output.resolve(),
                args.ffmpeg,
                width,
                height,
                frames,
                end,
                audio,
                completed,
            )
    except (
        KeyError,
        OSError,
        ValueError,
        wave.Error,
        subprocess.CalledProcessError,
    ) as error:
        parser.exit(1, f"Recording error: {error}\n")
    print(
        json.dumps(
            {
                "frames": len(frames),
                "firstFrameSeconds": frames[0][0],
                "lastFrameSeconds": frames[-1][0],
                "durationSeconds": round(end - frames[0][0], 6),
                "cleanlyFinalized": completed,
                "audio": audio,
            },
            indent=2,
        )
    )


if __name__ == "__main__":
    main()
