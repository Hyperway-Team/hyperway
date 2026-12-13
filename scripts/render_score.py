"""Render the original Hyperway score to three synchronized stereo loops using NumPy and FFmpeg."""

import argparse
import subprocess
import tempfile
import wave
from pathlib import Path

import numpy as np

RATE = 32000
BEAT = 0.8
BAR = 4 * BEAT
CHORDS = [
    (38, 57, 64, 65),
    (34, 53, 57, 64),
    (41, 55, 60, 64),
    (36, 55, 62, 67),
    (43, 53, 57, 62),
    (34, 53, 60, 65),
    (33, 52, 59, 64),
    (36, 55, 57, 62),
]
MELODY = [69, 65, 64, 67, 69, 72, 71, 67]


def render(part):
    length = round(len(CHORDS) * BAR * RATE)
    track = np.zeros((length, 2))

    def note(start, pitch, duration, level, bowed, pan):
        t = np.arange(round(duration * RATE)) / RATE
        phase = 2 * np.pi * 440 * 2 ** ((pitch - 69) / 12) * t
        if bowed:
            phase += 0.45 * np.sin(2 * np.pi * 4.2 * t) * (1 - np.exp(-t))
            sound = sum(np.sin(k * phase) / k**1.7 for k in range(1, 7))
            envelope = (1 - np.exp(-t * 3)) * np.minimum(1, (duration - t) / 0.8)
        else:
            sound = (
                np.sin(phase)
                + 0.32 * np.sin(phase * 2.002)
                + 0.15 * np.sin(phase * 3.006)
            )
            envelope = (1 - np.exp(-t * 110)) * np.exp(-t * 2.6)
        mono = sound * envelope * np.minimum(1, (duration - t) / 0.09) * level
        stereo = np.column_stack((mono * np.sqrt(1 - pan), mono * np.sqrt(pan)))
        offset = round(start * RATE) % length
        first = min(len(t), length - offset)
        track[offset : offset + first] += stereo[:first]
        track[: len(t) - first] += stereo[first:]

    for bar, (root, low, mid, high) in enumerate(CHORDS):
        start = bar * BAR
        if part == "Hearth":
            for beat, pitch in [(0, low), (1.5, mid), (3, high)]:
                note(start + beat * BEAT, pitch, 2.8, 0.28, False, 0.36 + beat * 0.09)
            note(start, root, BAR + 0.45, 0.11, True, 0.48)
        elif part == "Passage":
            note(start, root, BAR + 0.55, 0.26, True, 0.43)
            note(start + 0.18, high, BAR + 0.6, 0.16, True, 0.7)
            for pulse, pitch in enumerate(
                (low, mid, high, mid, low + 12, high, mid, low)
            ):
                note(
                    start + pulse * BEAT / 2,
                    pitch,
                    1.4,
                    0.19,
                    False,
                    0.27 + 0.05 * pulse,
                )
        else:
            note(start, root + 12, BAR + 0.5, 0.22, True, 0.35)
            note(start + BEAT / 2, MELODY[bar], BAR, 0.23, True, 0.62)
            note(start + 2.5 * BEAT, mid, 2.2, 0.28, False, 0.7)
    wet = track.copy()
    for seconds, gain in ((0.13, 0.12), (0.31, 0.10), (0.48, 0.07), (0.72, 0.045)):
        wet += np.roll(track[:, ::-1], round(seconds * RATE), axis=0) * gain
    return (wet * (21500 / max(1, np.max(np.abs(wet))))).astype("<i2")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("ffmpeg")
    args = parser.parse_args()
    output = (
        Path(__file__).resolve().parents[1] / "unity/Assets/Hyperway/Resources/Score"
    )
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as folder:
        wav = Path(folder) / "stem.wav"
        for part in ("Hearth", "Passage", "Echo"):
            with wave.open(str(wav), "wb") as stream:
                stream.setparams((2, 2, RATE, 0, "NONE", "NONE"))
                stream.writeframes(render(part).tobytes())
            subprocess.run(
                [
                    args.ffmpeg,
                    "-loglevel",
                    "error",
                    "-y",
                    "-i",
                    str(wav),
                    "-c:a",
                    "libvorbis",
                    "-q:a",
                    "6",
                    str(output / (part + ".ogg")),
                ],
                check=True,
            )


if __name__ == "__main__":
    main()
