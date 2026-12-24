import ast
import inspect
from typing import Any, Callable, Dict, FrozenSet, Optional


DEFAULT_TRANSCRIPTION_OPTIONS_TEXT = """segments, info = model.transcribe(
    audio,
    task="translate",
    beam_size=5,
    temperature=0.0,
    condition_on_previous_text=False,
    hotwords="liver GB gallbladder pancreas spleen lesion mass nodule hyperechoic isoechoic hypoechoic solid cyst bile duct cm mm severe mild moderate",
    initial_prompt="Ultrasound radiology report in English."
)"""


def build_transcribe_kwargs(
    options_text: Optional[str],
    supported_options: Optional[FrozenSet[str]] = None,
) -> Dict[str, Any]:
    source = (options_text or "").strip()
    if not source:
        source = DEFAULT_TRANSCRIPTION_OPTIONS_TEXT

    kwargs = _extract_transcribe_kwargs(source)
    if supported_options is not None:
        unsupported = sorted(set(kwargs) - supported_options)
        if unsupported:
            raise ValueError(
                "Unsupported transcription option(s): " + ", ".join(unsupported)
            )

    return kwargs


def get_supported_transcribe_options(
    transcribe: Callable[..., Any],
) -> FrozenSet[str]:
    try:
        signature = inspect.signature(transcribe)
    except (TypeError, ValueError) as exc:
        raise ValueError(
            "The model transcribe options could not be inspected."
        ) from exc

    supported = set()
    positional_input_skipped = False
    for parameter in signature.parameters.values():
        if parameter.name == "audio":
            positional_input_skipped = True
            continue

        if (
            not positional_input_skipped
            and parameter.kind
            in (
                inspect.Parameter.POSITIONAL_ONLY,
                inspect.Parameter.POSITIONAL_OR_KEYWORD,
            )
        ):
            positional_input_skipped = True
            continue

        if parameter.kind == inspect.Parameter.VAR_KEYWORD:
            raise ValueError(
                "The model transcribe options cannot be validated from a **kwargs signature."
            )

        if parameter.kind in (
            inspect.Parameter.POSITIONAL_OR_KEYWORD,
            inspect.Parameter.KEYWORD_ONLY,
        ):
            supported.add(parameter.name)

    if not supported:
        raise ValueError("The model transcribe call exposes no supported options.")

    return frozenset(supported)


def summarize_transcribe_kwargs(kwargs: Dict[str, Any]) -> str:
    task = kwargs.get("task", "transcribe")
    language = kwargs.get("language", "auto")
    beam_size = kwargs.get("beam_size", "default")
    return f"STT options applied: task={task}, language={language}, beam_size={beam_size}"


def _extract_transcribe_kwargs(source: str) -> Dict[str, Any]:
    try:
        tree = ast.parse(source, mode="exec")
    except SyntaxError as exc:
        raise ValueError(f"Invalid transcription options syntax: {exc.msg}") from exc

    call = _find_transcribe_call(tree)
    if call is None:
        raise ValueError("Transcription options must contain a model.transcribe(...) call.")

    kwargs: Dict[str, Any] = {}
    for keyword in call.keywords:
        if keyword.arg is None:
            raise ValueError("Transcription options do not support **kwargs.")

        if keyword.arg in kwargs:
            raise ValueError(f"Duplicate transcription option: {keyword.arg}")

        try:
            kwargs[keyword.arg] = ast.literal_eval(keyword.value)
        except Exception as exc:
            raise ValueError(
                f"Transcription option '{keyword.arg}' must use a literal value."
            ) from exc

    return kwargs


def _find_transcribe_call(tree: ast.AST) -> Optional[ast.Call]:
    for node in ast.walk(tree):
        if not isinstance(node, ast.Call):
            continue

        func = node.func
        if isinstance(func, ast.Attribute) and func.attr == "transcribe":
            return node

    return None
