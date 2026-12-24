import asyncio
import sys
import types
import unittest
from pathlib import Path

import numpy as np


WEB_ROOT = Path(__file__).resolve().parent
if str(WEB_ROOT) not in sys.path:
    sys.path.insert(0, str(WEB_ROOT))

if "faster_whisper" not in sys.modules:
    faster_whisper = types.ModuleType("faster_whisper")
    faster_whisper.WhisperModel = object
    sys.modules["faster_whisper"] = faster_whisper

from stt_server import _close_session_event_stream, _forward_events
from stt_session import MAX_ACTIVE_SECONDS, SttSession
from stt_transcription_options import (
    build_transcribe_kwargs,
    get_supported_transcribe_options,
)


class FailingModel:
    def __init__(self, message="model failure"):
        self.calls = 0
        self.message = message

    def transcribe(
        self,
        audio,
        task="transcribe",
        beam_size=5,
        temperature=0.0,
        condition_on_previous_text=False,
        hotwords=None,
        initial_prompt=None,
    ):
        self.calls += 1
        raise RuntimeError(self.message)


class SuccessfulModel:
    def transcribe(
        self,
        audio,
        task="transcribe",
        beam_size=5,
        temperature=0.0,
        condition_on_previous_text=False,
        hotwords=None,
        initial_prompt=None,
    ):
        return iter(()), object()


class FakeWebSocket:
    def __init__(self):
        self.sent = []
        self.closed_codes = []

    async def send_json(self, payload):
        self.sent.append(payload)

    async def close(self, code=1000):
        self.closed_codes.append(code)


class SttOptionValidationTests(unittest.TestCase):
    def test_supported_options_are_derived_from_model_signature(self):
        supported = get_supported_transcribe_options(SuccessfulModel().transcribe)

        kwargs = build_transcribe_kwargs(
            """
segments, info = model.transcribe(
    audio,
    task="translate",
    beam_size=3
)
""",
            supported,
        )

        self.assertEqual("translate", kwargs["task"])
        self.assertEqual(3, kwargs["beam_size"])

    def test_unknown_option_is_rejected_before_model_invocation(self):
        model = FailingModel()

        with self.assertRaisesRegex(
            ValueError,
            "Unsupported transcription option\\(s\\): not_a_real_option",
        ):
            SttSession(
                session_id="invalid-options",
                sample_rate=16000,
                model=model,
                update_interval=60,
                transcription_options_text="""
segments, info = model.transcribe(
    audio,
    not_a_real_option=1
)
""",
            )

        self.assertEqual(0, model.calls)


class SttFailureStateTests(unittest.IsolatedAsyncioTestCase):
    async def test_incremental_failure_emits_one_error_and_clears_audio(self):
        model = FailingModel("incremental boom")
        session = SttSession(
            session_id="incremental-failure",
            sample_rate=16000,
            model=model,
            update_interval=0.01,
        )

        seconds = int(MAX_ACTIVE_SECONDS + 5)
        samples = np.zeros(seconds * 16000, dtype=np.int16)
        session.add_audio_bytes(samples.tobytes(), 16000)

        event = await asyncio.wait_for(session.event_queue.get(), timeout=2)
        self.assertEqual("error", event["type"])
        self.assertEqual("transcription_failed", event["code"])
        self.assertIn("incremental boom", event["message"])
        self.assertTrue(session.failed)
        self.assertEqual(0, len(session._copy_audio_buffer()))

        additional = np.zeros(16000, dtype=np.int16)
        session.add_audio_bytes(additional.tobytes(), 16000)
        self.assertEqual(0, len(session._copy_audio_buffer()))

        self.assertFalse(await session.close())
        queued = []
        while not session.event_queue.empty():
            queued.append(session.event_queue.get_nowait())
        self.assertEqual([], [item for item in queued if item["type"] == "error"])

    async def test_final_failure_emits_error_and_returns_failed_close(self):
        model = FailingModel("final boom")
        session = SttSession(
            session_id="final-failure",
            sample_rate=16000,
            model=model,
            update_interval=60,
        )
        session.add_audio_bytes(np.zeros(16000, dtype=np.int16).tobytes(), 16000)

        self.assertFalse(await session.close())
        events = []
        while not session.event_queue.empty():
            events.append(session.event_queue.get_nowait())

        errors = [item for item in events if item["type"] == "error"]
        self.assertEqual(1, len(errors))
        self.assertEqual("transcription_failed", errors[0]["code"])
        self.assertIn("final boom", errors[0]["message"])
        self.assertNotIn("stopped", [item["type"] for item in events])
        self.assertEqual(0, len(session._copy_audio_buffer()))

    async def test_failed_session_stream_omits_stopped_event(self):
        session = SttSession(
            session_id="failed-terminal",
            sample_rate=16000,
            model=FailingModel("terminal boom"),
            update_interval=60,
        )
        session.add_audio_bytes(np.zeros(16000, dtype=np.int16).tobytes(), 16000)

        self.assertFalse(await _close_session_event_stream(session))
        events = []
        while not session.event_queue.empty():
            events.append(session.event_queue.get_nowait())

        self.assertEqual("error", events[0]["type"])
        self.assertIsNone(events[-1])
        self.assertNotIn(
            "stopped",
            [item["type"] for item in events if item is not None],
        )

    async def test_successful_session_stream_keeps_stopped_event(self):
        session = SttSession(
            session_id="successful-terminal",
            sample_rate=16000,
            model=SuccessfulModel(),
            update_interval=60,
        )

        self.assertTrue(await _close_session_event_stream(session))
        events = []
        while not session.event_queue.empty():
            events.append(session.event_queue.get_nowait())

        self.assertEqual("stopped", events[0]["type"])
        self.assertEqual("successful-terminal", events[0]["sessionId"])
        self.assertIsNone(events[-1])

    async def test_error_event_closes_forwarded_stream(self):
        session = SttSession(
            session_id="forwarded-error",
            sample_rate=16000,
            model=SuccessfulModel(),
            update_interval=60,
        )
        websocket = FakeWebSocket()
        await session.enqueue(
            {
                "type": "error",
                "code": "transcription_failed",
                "message": "failure",
            }
        )

        await _forward_events(session, websocket)

        self.assertEqual("error", websocket.sent[0]["type"])
        self.assertEqual([1011], websocket.closed_codes)
        await session.close()


if __name__ == "__main__":
    unittest.main()
