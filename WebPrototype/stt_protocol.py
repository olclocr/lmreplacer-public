from typing import Optional

from pydantic import BaseModel


class StartMessage(BaseModel):
    type: str = "start"
    sessionId: str
    sampleRate: int = 16000
    channels: int = 1
    encoding: str = "pcm_s16le"
    language: Optional[str] = None
    transcriptionOptionsText: Optional[str] = None


class StopMessage(BaseModel):
    type: str = "stop"
    sessionId: str


def session_started_event(session_id: str) -> dict:
    return {"type": "session_started", "sessionId": session_id, "message": "session started"}


def partial_event(text: str) -> dict:
    return {"type": "partial", "text": text or ""}


def final_event(text: str) -> dict:
    return {"type": "final", "text": text or ""}


def status_event(message: str) -> dict:
    return {"type": "status", "message": message}


def stopped_event(session_id: str) -> dict:
    return {"type": "stopped", "sessionId": session_id, "message": "stopped"}


def error_event(code: str, message: str) -> dict:
    return {"type": "error", "code": code, "message": message}
