"""Validate fixture-only C# HTTP captures with the actual Hub model."""

import argparse
import hashlib
import json
import sys
from pathlib import Path

from pydantic import ValidationError

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "WebPrototype"))
from hub_models import PromptShare


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", type=Path)
    parser.add_argument("--compare-with", type=Path)
    args = parser.parse_args()
    raw = args.capture.read_bytes()
    captures = json.loads(raw.decode("utf-8-sig"))
    if not captures:
        raise AssertionError("No C# payload captures were supplied")
    valid = rejected = 0
    for capture in captures:
        try:
            model = PromptShare(**capture["body"])
        except ValidationError:
            if capture["python_valid"]:
                raise
            rejected += 1
        else:
            if not capture["python_valid"]:
                raise AssertionError(f"Expected legacy-model rejection: {capture['case']}")
            if model.prompt_id != capture["body"]["prompt_id"]:
                raise AssertionError(f"Prompt identity changed: {capture['case']}")
            valid += 1
    if args.compare_with and raw != args.compare_with.read_bytes():
        raise AssertionError("C# HTTP fixture captures changed byte-for-byte")
    print(
        f"C#/Python share contract passed: {valid} accepted, "
        f"{rejected} expected existing incompatibilities; "
        f"SHA256 {hashlib.sha256(raw).hexdigest()}"
    )


if __name__ == "__main__":
    main()
