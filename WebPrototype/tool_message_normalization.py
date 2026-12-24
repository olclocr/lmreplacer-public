import json
import uuid


def detect_and_fix_pseudo_tool_call(message_dict, db_tools):
    """Detects JSON in content and converts it to a standard tool_call,
    matching against available tools as the C# client does.
    Supports both raw ToolItem dicts and OpenAI-formatted tool dicts.
    """
    if message_dict.get("tool_calls"):
        return

    content = message_dict.get("content")
    if not content or not content.strip():
        return

    content = content.strip()

    try:
        # Check if the content ends with a JSON block, like the C# client
        # Look for the last matching braces
        last_brace_start = content.rfind("{")
        last_brace_end = content.rfind("}")

        if last_brace_start >= 0 and last_brace_end > last_brace_start:
            json_part = content[last_brace_start : last_brace_end + 1]
            try:
                jobj = json.loads(json_part)

                # Try to find a matching tool based on name and required properties
                for tool in db_tools:
                    try:
                        # Normalize tool metadata for matching
                        t_name = ""
                        t_params = {}

                        if "function" in tool: # OpenAI Format
                            t_name = tool["function"].get("name", "")
                            t_params = tool["function"].get("parameters", {})
                        else: # Raw ToolItem Format
                            t_name = tool.get("name", "")
                            params_val = tool.get("parameters_json")
                            if isinstance(params_val, str):
                                t_params = json.loads(params_val)
                            elif isinstance(params_val, dict):
                                t_params = params_val

                        if not t_name:
                            continue

                        # Matching logic:
                        # 1. If JSON has a top-level key matching the tool name (rare but possible)
                        # 2. Or if all 'required' properties of the tool are present in the JSON
                        req_props = t_params.get("required", [])

                        is_match = False
                        if req_props and all(prop in jobj for prop in req_props):
                            is_match = True
                        elif t_name in jobj:
                            is_match = True

                        if is_match:
                            message_dict["tool_calls"] = [{
                                "id": f"pseudo_{uuid.uuid4().hex[:8]}",
                                "type": "function",
                                "function": {
                                    "name": t_name,
                                    "arguments": json_part
                                }
                            }]
                            message_dict["content"] = "" # Clear content to trigger tool execution loop
                            return
                    except Exception as e:
                        print(f"Error checking tool match: {e}")
                        continue
            except json.JSONDecodeError:
                pass
    except Exception as e:
        print(f"Pseudo-tool detection exception: {e}")
        pass
