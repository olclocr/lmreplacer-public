import json
from hub_server import run_js_tool_sandboxed

try:
    result = run_js_tool_sandboxed('return ArgsJson.expression;', json.dumps({"expression": "22 * 33 * 55 * 0.523 / 1000"}))
    print(f"SUCCESS: {result}")
except Exception as e:
    import traceback
    traceback.print_exc()
