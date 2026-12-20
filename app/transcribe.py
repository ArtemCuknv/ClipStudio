"""Offline speech worker. Input is mono 16 kHz PCM and an editor-owned task file."""
import json
import os
from pathlib import Path
import sys
import wave

base = Path(sys.executable).parent
os.environ.update(
    HF_HUB_OFFLINE="1", HF_HUB_DISABLE_TELEMETRY="1", TRANSFORMERS_OFFLINE="1",
    HF_HOME=str(base / "cache"), TOKENIZERS_PARALLELISM="false", OMP_NUM_THREADS="4"
)
sys.stdout.reconfigure(encoding="utf-8")
sys.stderr.reconfigure(encoding="utf-8")

import numpy as np
from faster_whisper import WhisperModel


def transcribe(task_folder):
    with (task_folder / "task.json").open(encoding="utf-8-sig") as src:
        task = json.load(src)
    model = WhisperModel(str(base / "model"), device="cpu", compute_type="int8",
                         cpu_threads=min(os.cpu_count() or 2, 4), num_workers=1, local_files_only=True)
    words = []
    time_done = 0.0
    print("READY", flush=True)
    for i, part in enumerate(task["ranges"]):
        start, end = part["start"], part["end"]
        with wave.open(str(task_folder / (str(i) + ".wav")), "rb") as wav:
            samples = np.frombuffer(wav.readframes(wav.getnframes()), dtype="<i2").astype(np.float32)
            samples *= 1.0 / 32768
        if samples.size:
            segments, info = model.transcribe(
                samples, language=None if task["language"] == "auto" else task["language"],
                word_timestamps=True, beam_size=3, temperature=0.0,
                condition_on_previous_text=False, vad_filter=True,
                vad_parameters=dict(min_silence_duration_ms=450, speech_pad_ms=250)
            )
            for segment in segments:
                for word in segment.words or []:
                    text = " ".join(word.word.split())
                    if not text:
                        continue
                    a = max(start, min(end, start + word.start))
                    b = min(end, max(a + 0.01, start + word.end))
                    if b > a:
                        words.append([round(a, 3), round(b, 3), text])
                print("TIME=" + str(time_done + segment.end), flush=True)
        time_done += end - start
        print("TIME=" + str(time_done), flush=True)
    with (task_folder / "words.json").open("w", encoding="utf-8") as out:
        json.dump(words, out, ensure_ascii=False, separators=(",", ":"))


if __name__ == "__main__":
    transcribe(Path(sys.argv[1]))
