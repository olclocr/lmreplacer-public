import asyncio
import json
import os
from typing import Dict, Optional

from fastapi import FastAPI, WebSocket, WebSocketDisconnect
from fastapi.responses import JSONResponse
from faster_whisper import WhisperModel

from stt_protocol import StartMessage, error_event, session_started_event, status_event, stopped_event
from stt_session import SttSession

app = FastAPI()

ACTIVE_SESSIONS: Dict[str, SttSession] = {}

# Whisper Configuration
WHISPER_MODEL_NAME = os.getenv("WHISPER_MODEL", "large-v3").strip()
WHISPER_DEVICE = os.getenv("WHISPER_DEVICE", "cpu").strip()
WHISPER_COMPUTE_TYPE = os.getenv("WHISPER_COMPUTE_TYPE", "int8").strip()
UPDATE_INTERVAL = float(os.getenv("STT_UPDATE_INTERVAL", "5.0"))

# Global model instance
GLOBAL_MODEL: Optional[WhisperModel] = None

@app.on_event("startup")
async def startup_event():
    global GLOBAL_MODEL
    
    is_offline = os.getenv("HF_HUB_OFFLINE") == "1"
    status_msg = " [OFFLINE MODE]" if is_offline else ""
    
    print(f"Loading Whisper model from: {WHISPER_MODEL_NAME}{status_msg}")
    print(f"Device: {WHISPER_DEVICE}, Compute Type: {WHISPER_COMPUTE_TYPE}")
    
    try:
        GLOBAL_MODEL = WhisperModel(
            WHISPER_MODEL_NAME, 
            device=WHISPER_DEVICE, 
            compute_type=WHISPER_COMPUTE_TYPE,
            local_files_only=is_offline
        )
        print("Whisper model loaded successfully.")
    except Exception as e:
        print(f"ERROR: Failed to load Whisper model: {e}")
        # Keep GLOBAL_MODEL as None so health check reflects failure

def _model_ready() -> bool:
    return GLOBAL_MODEL is not None

@app.get("/api/stt/health")
async def stt_health():
    return JSONResponse(
        {
            "ok": True,
            "model_ready": _model_ready(),
            "model_name": WHISPER_MODEL_NAME,
            "device": WHISPER_DEVICE,
            "compute_type": WHISPER_COMPUTE_TYPE,
            "active_sessions": len(ACTIVE_SESSIONS),
        }
    )

async def _forward_events(session: SttSession, websocket: WebSocket):
    while True:
        payload = await session.event_queue.get()
        if payload is None:
            return
        await websocket.send_json(payload)
        if payload.get("type") == "error":
            await websocket.close(code=1011)
            return


async def _close_session_event_stream(session: SttSession) -> bool:
    close_succeeded = await session.close()
    if close_succeeded:
        await session.enqueue(stopped_event(session.session_id))
    await session.event_queue.put(None)
    return close_succeeded


@app.websocket("/ws/stt")
async def stt_websocket(websocket: WebSocket):
    await websocket.accept()

    if not _model_ready():
        await websocket.send_json(error_event("model_not_ready", "Whisper model is still loading or failed to load."))
        await websocket.close(code=1011)
        return

    session = None
    sender_task = None

    try:
        start_payload = await websocket.receive_text()
        start_message = StartMessage(**json.loads(start_payload))
        if start_message.type != "start":
            raise ValueError("First websocket message must be a start payload.")

        try:
            session = SttSession(
                session_id=start_message.sessionId,
                sample_rate=start_message.sampleRate,
                model=GLOBAL_MODEL,
                update_interval=UPDATE_INTERVAL,
                transcription_options_text=start_message.transcriptionOptionsText,
            )
        except ValueError as exc:
            await websocket.send_json(
                error_event("invalid_transcription_options", str(exc))
            )
            await websocket.close(code=1008)
            return
        ACTIVE_SESSIONS[start_message.sessionId] = session

        sender_task = asyncio.create_task(_forward_events(session, websocket))
        await websocket.send_json(session_started_event(start_message.sessionId))
        await websocket.send_json(status_event(session.describe_options()))
        await websocket.send_json(status_event("recording"))

        while True:
            message = await websocket.receive()
            message_type = message.get("type")

            if message_type == "websocket.disconnect":
                break

            if message_type != "websocket.receive":
                continue

            payload_bytes = message.get("bytes")
            if payload_bytes is not None:
                session.add_audio_bytes(payload_bytes, start_message.sampleRate)
                continue

            payload_text = message.get("text")
            if not payload_text:
                continue

            decoded = json.loads(payload_text)
            if decoded.get("type") == "stop":
                break
    except WebSocketDisconnect:
        pass
    except Exception as exc:
        try:
            await websocket.send_json(error_event("stt_server_error", str(exc)))
        except Exception:
            pass
    finally:
        if session is not None:
            await _close_session_event_stream(session)
            ACTIVE_SESSIONS.pop(session.session_id, None)

        if sender_task is not None:
            try:
                # 4. Wait for all events to be forwarded to the websocket
                await sender_task
            except Exception:
                pass

        try:
            await websocket.close()
        except Exception:
            pass
