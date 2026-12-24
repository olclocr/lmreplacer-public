import json
args_json = '{"expression": "22 * 33"}'
code = f"var ArgsJson = JSON.parse({json.dumps(args_json)});"
print(code)
