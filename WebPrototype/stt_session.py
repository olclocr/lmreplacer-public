import asyncio
import time
import numpy as np
import threading
from typing import Any, Optional, Tuple

from stt_protocol import error_event, final_event, partial_event
from stt_transcription_options import (
    build_transcribe_kwargs,
    get_supported_transcribe_options,
    summarize_transcribe_kwargs,
)

OVERLAP_SECONDS = 0.6  # Fixed overlap for boundary recovery
MAX_ACTIVE_SECONDS = 30.0  # Emergency cap for a runaway uncommitted tail.

class SttSession:
    def __init__(
        self,
        session_id: str,
        sample_rate: int,
        model: Any,
        update_interval: float = 3.0,
        transcription_options_text: Optional[str] = None,
        save_input_wav_path: Optional[str] = None,
    ):
        self.session_id = session_id
        self.sample_rate = sample_rate
        self.started_at = time.time()
        self.last_audio_at = self.started_at

        self.event_queue: asyncio.Queue = asyncio.Queue()
        self._closed = False
        self._model = model
        self._update_interval = update_interval
        supported_options = get_supported_transcribe_options(model.transcribe)
        self._transcribe_kwargs = build_transcribe_kwargs(
            transcription_options_text,
            supported_options,
        )
        self._loop = asyncio.get_running_loop()
        self._stop_event = threading.Event()
        self._failure_lock = threading.Lock()
        self._failure_payload = None

        # Audio buffer for only the uncommitted tail
        self._audio_buffer = np.array([], dtype=np.float32)
        self._buffer_lock = threading.Lock()
        self._last_partial_text = ""

        # Background worker for transcription
        self._worker_thread = threading.Thread(target=self._transcription_loop, daemon=True)
        self._worker_thread.start()

    def describe_options(self) -> str:
        return summarize_transcribe_kwargs(self._transcribe_kwargs)

    def add_audio_bytes(self, payload: bytes, sample_rate: int):
        if self._closed or not payload:
            return

        samples = np.frombuffer(payload, dtype=np.int16)
        if samples.size == 0:
            return

        normalized = samples.astype(np.float32) / 32768.0

        with self._failure_lock:
            if self._failure_payload is not None:
                return

            self.last_audio_at = time.time()
            with self._buffer_lock:
                self._audio_buffer = np.concatenate((self._audio_buffer, normalized))

    def _copy_audio_buffer(self) -> np.ndarray:
        with self._buffer_lock:
            return self._audio_buffer.copy()

    def _emit_event_threadsafe(self, payload: dict):
        self._loop.call_soon_threadsafe(self.event_queue.put_nowait, payload)

    def _emit_partial_threadsafe(self, text: str):
        normalized = text or ""
        if normalized == self._last_partial_text:
            return

        self._last_partial_text = normalized
        self._emit_event_threadsafe(partial_event(normalized))

    @property
    def failed(self) -> bool:
        with self._failure_lock:
            return self._failure_payload is not None

    def _record_failure(self, code: str, message: str):
        with self._failure_lock:
            if self._failure_payload is not None:
                return None

            self._failure_payload = error_event(code, message)
            self._stop_event.set()
            return self._failure_payload

    def _clear_active_audio(self):
        with self._buffer_lock:
            self._audio_buffer = np.array([], dtype=np.float32)

    def _transcribe_segments(self, audio: np.ndarray):
        segments_gen, _ = self._model.transcribe(
            audio,
            **self._transcribe_kwargs,
        )
        return list(segments_gen)

    def _partition_segments(
        self,
        segments,
        audio_duration: float,
        flush_all: bool = False,
    ) -> Tuple[str, str, int]:
        stable_segments = []
        unstable_segments = []
        threshold = max(0.0, audio_duration - OVERLAP_SECONDS)

        for segment in segments:
            text = segment.text.strip()
            if not text:
                continue

            if flush_all or segment.end < threshold:
                stable_segments.append(segment)
            else:
                unstable_segments.append(segment)

        delta_text = "\n".join(segment.text.strip() for segment in stable_segments).strip()
        live_text = "\n".join(segment.text.strip() for segment in unstable_segments).strip()
        committed_samples = int(stable_segments[-1].end * self.sample_rate) if stable_segments else 0
        return delta_text, live_text, committed_samples

    def _trim_committed_audio(self, committed_samples: int):
        if committed_samples <= 0:
            return

        with self._buffer_lock:
            trim_size = min(committed_samples, len(self._audio_buffer))
            self._audio_buffer = self._audio_buffer[trim_size:]

    def _cap_active_audio_tail(self):
        max_samples = int(MAX_ACTIVE_SECONDS * self.sample_rate)
        if max_samples <= 0:
            return

        with self._buffer_lock:
            if len(self._audio_buffer) <= max_samples:
                return

            dropped_samples = len(self._audio_buffer) - max_samples
            self._audio_buffer = self._audio_buffer[-max_samples:]
            print(
                "Warning: dropping oldest uncommitted STT audio tail "
                f"({dropped_samples / self.sample_rate:.2f}s) to keep memory bounded."
            )

    def _run_incremental_pass(self):
        current_audio = self._copy_audio_buffer()
        if len(current_audio) == 0:
            return

        segments = self._transcribe_segments(current_audio)
        if not segments:
            self._cap_active_audio_tail()
            return

        audio_duration = len(current_audio) / self.sample_rate
        delta_text, live_text, committed_samples = self._partition_segments(
            segments,
            audio_duration,
            flush_all=False,
        )

        if delta_text:
            self._emit_event_threadsafe(final_event(delta_text))

        self._emit_partial_threadsafe(live_text)

        if committed_samples > 0:
            self._trim_committed_audio(committed_samples)
        else:
            self._cap_active_audio_tail()

    def _run_final_pass_sync(self, final_audio: np.ndarray) -> str:
        segments = self._transcribe_segments(final_audio)
        if not segments:
            return ""

        audio_duration = len(final_audio) / self.sample_rate
        delta_text, _, _ = self._partition_segments(segments, audio_duration, flush_all=True)
        return delta_text

    def _transcription_loop(self):
        while not self._stop_event.wait(self._update_interval):
            try:
                self._run_incremental_pass()
            except Exception as exc:
                payload = self._record_failure(
                    "transcription_failed",
                    f"Incremental transcription failed: {exc}",
                )
                self._clear_active_audio()
                if payload is not None:
                    self._emit_event_threadsafe(payload)
                return

    async def enqueue(self, payload):
        await self.event_queue.put(payload)

    async def close(self) -> bool:
        if self._closed:
            return not self.failed

        print(f"Closing STT session {self.session_id}...")
        self._closed = True
        self._stop_event.set()

        await self._loop.run_in_executor(None, self._worker_thread.join)

        if self.failed:
            self._clear_active_audio()
            if self._last_partial_text:
                self._last_partial_text = ""
                await self.event_queue.put(partial_event(""))
            return False

        with self._buffer_lock:
            final_audio = self._audio_buffer.copy()
            self._audio_buffer = np.array([], dtype=np.float32)

        final_delta = ""
        if len(final_audio) > 0:
            try:
                final_delta = await self._loop.run_in_executor(
                    None,
                    self._run_final_pass_sync,
                    final_audio,
                )
            except Exception as exc:
                payload = self._record_failure(
                    "transcription_failed",
                    f"Final transcription failed: {exc}",
                )
                if payload is not None:
                    await self.event_queue.put(payload)

        if self._last_partial_text:
            self._last_partial_text = ""
            await self.event_queue.put(partial_event(""))

        if final_delta:
            await self.event_queue.put(final_event(final_delta))

        return not self.failed
