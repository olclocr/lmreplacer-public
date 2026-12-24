import json


def serialize_prompt_row(row):
    p = dict(row)
    p["arguments"] = json.loads(p["arguments"]) if p["arguments"] else []
    p["keywords"] = json.loads(p["keywords"]) if p["keywords"] else []
    p["tools"] = json.loads(p["tools"]) if p["tools"] else []
    p["following_action_presets"] = json.loads(p["following_action_presets"]) if p.get("following_action_presets") else []
    return p
