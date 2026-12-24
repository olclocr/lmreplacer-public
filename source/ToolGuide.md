# Tool 작성 가이드
LMReplacer는 `Jint` 자바스크립트 엔진을 내장하여, 사용자가 직접 자바스크립트 코드로 AI 도구(Tool)를 만들어 사용할 수 있습니다.


## 📌 주요 개념
- **도구 이름 (Name)**: 영문 소문자와 언더스코어(_)등을 활용해 간결하게 작성하세요. (예: `calculate`, `get_current_time`)
- **설명 (Description)**: LLM이 이 도구를 **언제 사용해야 하는지** 명확히 설명해 주어야 합니다.
- **파라미터 (Parameters JSON)**: LLM이 도구에 넘겨줄 인자값들의 스펙을 정의합니다. (OpenAI Function Calling 스펙과 동일한 Parameters 속성의 하위 스펙입니다.)
- **스크립트 (Script Body)**: 파라미터를 입력받았을 때 실행될 자바스크립트 코드를 작성합니다.


## 💻 필수 내장 변수 가이드
스크립트 실행 시, LLM이 넘겨준 파라미터(Arguments)는 런타임에 **`ArgsJson`** 이라는 이름의 전역 문자열(String) 변수로 자동 전달됩니다.
사용자는 반드시 `JSON.parse`를 통해 객체로 변환하여 속성에 접근해야 합니다.


## 예제: 수학 계산기 (`calculate_expression`)
`ArgsJson`으로 `{"expression": "10 * 20 *30 * 0.523"}` 가 전달된 경우의 예시

**Parameters JSON:**
```json
{
  "type": "object",
  "properties": {
    "expression": {
      "type": "string",
      "description": "A valid arithmetic expression to evaluate (e.g., '10 * 20 * 30*  0.523'). The expression must contain only numeric values and arithmetic operators."
    }
  },
  "required": ["expression"]
}
```

**Script Body:**
```javascript
// Built-in tool: LMReplacer evaluates the expression with its strict arithmetic parser.
// This script body is retained only for tool-definition compatibility.
```

`calculate_expression`은 내장 도구이므로 저장된 Script Body를 실행하지 않습니다. 예전 설정에 `eval` 스크립트가 남아 있어도 숫자, 괄호, `+`, `-`, `*`, `/`, `%`, `^`, `**`만 허용하는 파서가 사용됩니다.

**프롬프트 예시**  
``` text
[Task]
1. Extract EXACTLY three numeric values from the source text.
2. Assign them as a, b, and c.
3. Determine the unit:
   - "cm" present → centimeters
   - otherwise → millimeters
4. You MUST call the calculate_expression tool with:
   - mm: a * b * c * 0.523 / 1000
   - cm: a * b * c * 0.523
5. The tool output will be referred to as CALC_RESULT.
6. Do NOT compute, round, or modify CALC_RESULT yourself.
7. If the calculate_expression tool is NOT called, output NOTHING.
8. Output ONLY the content inside <|FINAL|> tags.

[Source]
{text}

[Output Format]
<|FINAL|>
Volume: CALC_RESULT mL
<|/FINAL|>

```


## ⚠️ 작성 팁 및 주의사항
1. **보안 지향**: 모든 사용자 스크립트는 실행 시간, 문장 수, 재귀 깊이, 취소 제한을 적용받으며 `ArgsJson`만 제공됩니다. 계산기와 워크스페이스 파일 도구는 저장된 Script Body를 실행하지 않고 각 내장 서비스로 직접 라우팅됩니다.
2. **리턴 포맷**: 스크립트 실행의 최종 결괏값(Evaluated Result)이 문자열로 변환되어 LLM에게 전달되므로, 복잡한 객체 반환 시 마지막에 `JSON.stringify(obj);` 를 호출해 주는 것을 권장합니다.
3. **오류 처리**: 스크립트 도중 에러가 나면 해당 예외 메시지가 LLM에게 전송되므로 걱정 말고 코드를 실험해 보세요.


## 예제: 제한된 작업 폴더 파일 I/O (`workspace_file`)
LMReplacer는 JavaScript에 파일 I/O 호스트 객체를 노출하지 않습니다. 이름이 `workspace_file`인 내장 도구의 인자만 실행파일 폴더 아래 `ai_workspace` 서비스로 직접 전달되며, `.txt`, `.csv` 파일만 다룰 수 있습니다.

- 허용 루트: `{실행파일 폴더}/ai_workspace`
- 허용 확장자: `.txt`, `.csv`
- 허용 작업: `read`, `create`, `write`, `append`, `delete`, `list`
- 삭제 방식: 실제 삭제가 아니라 `ai_workspace/휴지통` 폴더로 이동
- 경로 규칙: `path`는 `ai_workspace` 기준 상대 경로만 사용합니다. 절대 경로, 드라이브 경로, `..` 경로 이동은 거부됩니다.

**Parameters JSON:**
```json
{
  "type": "object",
  "properties": {
    "operation": {
      "type": "string",
      "enum": ["read", "create", "write", "append", "delete", "list"],
      "description": "The file operation to perform. write overwrites or creates a file. delete moves the file to the trash folder."
    },
    "path": {
      "type": "string",
      "description": "Relative path inside ai_workspace, including a .txt or .csv extension for file operations. Example: notes/today.txt"
    },
    "folder": {
      "type": "string",
      "description": "Optional relative folder inside ai_workspace. Used with filename, or alone for list."
    },
    "filename": {
      "type": "string",
      "description": "Optional file name including .txt or .csv. Used when path is not supplied."
    },
    "content": {
      "type": "string",
      "description": "Text content for create, write, or append. For CSV, provide valid CSV text."
    },
    "prepend_newline": {
      "type": "boolean",
      "description": "For append only, add a newline before the appended content when the file already has content."
    }
  },
  "required": ["operation"]
}
```

**Script Body (JavaScript):**
```javascript
// Built-in tool: LMReplacer routes arguments directly to the constrained workspace service.
// This script body is retained only for tool-definition compatibility.
```

`workspace_file`도 저장된 Script Body를 실행하지 않습니다. 예전 설정에 `WorkspaceFileIO` 호출이 남아 있어도 런타임은 요청 JSON만 제한된 워크스페이스 서비스로 전달합니다.

**호출 예시**
```json
{
  "operation": "create",
  "path": "reports/today.csv",
  "content": "name,value\nalpha,10\nbeta,20"
}
```

**결과 예시**
```json
{"ok":true,"operation":"create","path":"reports\\today.csv","extension":".csv","chars":27}
```

### 설계 권장사항
- 파일명과 폴더명을 따로 받기보다 `path` 하나를 표준으로 쓰는 편이 모델에게 더 단순합니다. 필요할 때만 `folder` + `filename`을 보조 입력으로 허용하세요.
- CSV는 우선 “텍스트 파일”로 읽고 씁니다. 행/열 단위 편집이 필요하면 별도 `csv_rows` 도구를 만들고, 그 안에서 CSV 파서를 사용하세요.
- 파괴적 작업은 `delete` 하나로 제한하고, 실제 삭제 대신 휴지통 이동만 지원하는 방식을 권장합니다.
