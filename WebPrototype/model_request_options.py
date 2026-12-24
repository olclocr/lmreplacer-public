# Model-specific feature registry for backend-specific request parameters.
MODEL_ADAPTERS = {
    "gemma-4": {
        "temperature": 1.0,
        "top_p": 0.95,
        "top_k": 64,
    },
}

def normalized_model_name(target_model: str) -> str:
    return (target_model or "").strip().lower()

def is_gpt_oss_model(target_model: str) -> bool:
    model = normalized_model_name(target_model)
    return model.startswith("openai/gpt-oss-") or model.startswith("gpt-oss-") or "/gpt-oss-" in model

def is_qwen36_reasoning_model(target_model: str) -> bool:
    return "qwen3.6-27b" in normalized_model_name(target_model)

def get_enable_thinking(payload: dict) -> bool:
    chat_template_kwargs = payload.get("chat_template_kwargs") or {}
    return chat_template_kwargs.get("enable_thinking") is True

def apply_model_specific_adaptation(payload: dict, target_model: str) -> None:
    enable_thinking = get_enable_thinking(payload)
    payload.pop("reasoning_effort", None)
    if is_gpt_oss_model(target_model):
        payload.pop("chat_template_kwargs", None)
        payload["reasoning_effort"] = "high" if enable_thinking else "low"
        return
    if is_qwen36_reasoning_model(target_model):
        payload.pop("chat_template_kwargs", None)
        payload["reasoning_effort"] = "default" if enable_thinking else "none"
        return

    model_key = next((k for k in MODEL_ADAPTERS if k in target_model.lower()), None)
    if not model_key:
        if "chat_template_kwargs" in payload:
            payload["chat_template_kwargs"].pop("enable_thinking", None)
            if not payload["chat_template_kwargs"]:
                payload.pop("chat_template_kwargs", None)
        return

    config = MODEL_ADAPTERS[model_key]
    if config.get("temperature") is not None and payload.get("temperature") is None:
        payload["temperature"] = config["temperature"]
    if config.get("top_p") is not None and payload.get("top_p") is None:
        payload["top_p"] = config["top_p"]
    if config.get("top_k") is not None and payload.get("top_k") is None:
        payload["top_k"] = config["top_k"]

    chat_template_kwargs = payload.get("chat_template_kwargs") or {}
    enable_thinking = chat_template_kwargs.get("enable_thinking")
    if enable_thinking is None:
        enable_thinking = False
    payload["chat_template_kwargs"] = {"enable_thinking": enable_thinking}
