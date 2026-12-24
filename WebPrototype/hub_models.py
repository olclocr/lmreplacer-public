from typing import List, Optional

from pydantic import BaseModel


class PromptShare(BaseModel):
    creator_id: str
    prompt_id: str
    parent_creator_id: Optional[str] = None
    parent_prompt_id: Optional[str] = None
    title: str
    description: Optional[str] = ""
    prompt_content: str
    system_prompt: Optional[str] = ""
    arguments: List[str] = []
    keywords: List[str] = []
    rag_content: Optional[str] = ""
    department: Optional[str] = "신경계"
    is_public: bool = True
    example_input: Optional[str] = ""
    reasoning_effort: Optional[str] = None
    enable_thinking: Optional[bool] = None
    operation_method: Optional[str] = "Replace"
    post_action_delay_seconds: Optional[float] = 0
    post_action_hotkey: Optional[int] = 0
    post_action_hotkey_modifiers: Optional[int] = 0
    following_action_presets: List[dict] = []
    use_ai_following_action: bool = False
    selected_following_action_preset_id: Optional[str] = None
    tools: List[dict] = []
    last_run_prompt_content: Optional[str] = None
    last_run_system_prompt: Optional[str] = None
    last_run_at: Optional[str] = None
    shared_model_name: Optional[str] = None
    shared_temperature: Optional[float] = None
    shared_use_model_default_temperature: bool = True

class PromptLastRunUpdate(BaseModel):
    prompt_content: str
    system_prompt: Optional[str] = ""


class UsageRecord(BaseModel):
    creator_id: str
    prompt_id: str
    user_id: str

class TestRequest(BaseModel):
    prompt_id: str
    creator_id: str
    input_text: str

class LikeRequest(BaseModel):
    creator_id: str
    prompt_id: str
    user_id: str
    is_liked: Optional[bool] = None

class ForumCommentRequest(BaseModel):
    content: str
    author_name: str = "익명"
    password: str

class ForumCommentUpdateRequest(BaseModel):
    content: str
    password: str

class ForumPostCreate(BaseModel):
    title: str
    content: str
    author_name: Optional[str] = "익명"
    password: str
    prompt_creator_id: Optional[str] = None
    prompt_prompt_id: Optional[str] = None
    author_ip: Optional[str] = None

class ForumDeleteRequest(BaseModel):
    password: str

class ForumPostUpdateRequest(BaseModel):
    title: str
    content: str
    password: str
