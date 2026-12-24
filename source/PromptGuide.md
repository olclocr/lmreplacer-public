LMReplacer 사용자 가이드
설정 파일들은 실행파일과 같은 폴더에 저장됩니다.
프로그램을 종료하거나 `설정 창`과 `Main Panel`을 호출하려면 트레이 아이콘을 우클릭하세요. 


# 0. 빠르게 시작하기 (Quick Start)

### LMReplacer란?
AI를 이용해 text를 text로 편집하는 작업을 도와주는 도구 입니다.
사용자의 text + 준비한 프롬프트를 합쳐 AI에 전달하며, AI의 작업 결과를 붙여넣거나 다른 명령을 수행합니다.

### 화면 Main Panel 

1. `red` 박스 설정 버튼
2. `red` 박스 영역 (OCR 대상)
3. `Main Panel` 이동
4. `Main Panel`을 특정 프로그램에 고정.
5. `Main Panel` 닫기
6. 작동 버튼: AI가 프롬프트를 자동 선택
7. 작동 버튼: 사용자가 지정한 프롬프트를 작동. `<` 클릭하여 프롬프트 변경.
8. `R`, `G`, `B`를 누르면 `red`, `green`, `blue`영역의 text를 읽어 붙여넣기 실행.
9. 사용자가 영역을 지정하여 text를 읽어 붙여넣기 실행.
10. 마이크를 이용한 STT(speech-to-text) 기능 작동하여 붙여넣기 실행.
11. `설정` 창 불러오기

### 화면: 프롬프트 설정

1. 프롬프트 이름
2. 프롬프트 호출 방법 설정 (선택사항)
3. 프롬프트 내용 작성
4. 프롬프트 결과에 대한 작업 지시
   
### 핵심 기본 사용법
1. 입력 텍스트를 선택
2. 프롬프트 작동 버튼(main panel 7번) 누르기
    프롬프트의 `{text}`가 input text로 대체됩니다.
    AI가 프롬프트를 전달받아 작업을 수행합니다. 
    프로그램은 추출 태그 내부의 내용을 붙여넣기 합니다.
3. 붙여넣기 된 결과 확인.
  
### 고급 사용법 1.
1. 택스트를 입력 하기위해 OCR기능을 활용할 수 있습니다. 
   - `Main panel`에서 설정한 `red`, `green`, `blue`의 세가지 영역을 캡쳐하여, 프롬프트내의 `{red}`, `{green}`, `{blue}` 위치로 치환 합니다.
2. 프롬프트 작동 방법.
   - 기본 방법: 작동 버튼(main panel 6번, 7번)
   - 단축키 지정
   - AI 선택: `{text} description`에 `{text}`에 대한 설명을 적어두면 이를 읽고 AI가 가장 적절한 프롬프트를 선택합니다.
   - 호출 키워드: 선택된 {text}가 호출키워드와 일치하면 해당 프롬프트가 호출됩니다.
3. 붙여넣기 실행 방법
   - 바꾸기, 칸 띄우고 붙이기, 줄 바꾸고 붙이기, 클립보드에 보관.

### 고급 사용법 2.
- javascript tool, structured output, YAML 지식베이스 활용, 부가 매개변수 사용법 등이 있습니다 (후술).  


### 사용 예시
`그림 1.` '10, 20, 30 mm' 라는 텍스트를 선택하여 'volumetry'프롬프트를 버튼을 누릅니다.
`그림 2.` 계산된 volume '3.2 mL' 가 붙여넣기 됩니다. 
`그림 3.` 작업 과정과 결과를 보고하는 팝업창.
`그림 4.` 작업 내용에 대한 AI와의 추가 대화를 지원하는 팝업창.


```text
<<<volumetry 프롬프트>>>
[Task]
1. From the input text, extract exactly three numeric values.
2. Assign them as a, b, and c (ellipsoid diameters).
3. Calculate volume formula: a × b × c × 0.523
4. Round the result to one decimal place.
5. Unit is mL.
6. Output only the final value inside the specified tags.

[Input]
{text}

[Output Format]
<|FINAL|>
volume mL
<|/FINAL|>
```
```text
<<volumetry 프롬프트의 `{test} description` (자동 선택 기능 활용시 필요)>>
text containing exactly three numeric values representing ellipsoid diameters.
```




# 1. 기본 사용 방법.

### 작동 로직
input text를 선택하여 전달합니다.
작동키를 눌러 프로그램을 호출합니다.
프롬프트는 작동키에 따라 자동으로 ai가 선택할 수도, 사용자가 수동으로 지정할 수도 있습니다.
input text는 프롬프트 내의 `{text}`로 치환되어 프롬프트가 완성됩니다. 
ai가 작업한 내용이 붙여넣기 됩니다.
붙여넣기 `후속 액션` 방식은 네가지 입니다: 칸 띄워 붙이기, 줄 바꿔 붙이기, 원문 대체하기, 클립보드에 보관만 하기.

### Input text 선택 방법
1. 평소 복사하기나 잘라내기 기능을 사용할 때 처럼 마우스로 텍스트를 드래그하여 선택합니다.
2. `OCR 호출 단축키`를 작동하여 캡쳐된 텍스트를 이용합니다.

### 프롬프트 선택 방법
1. 자동 호출키: 자동 `호출 단축키`를 누르면 ai가 후보군 중 적절한 프롬프트를 선택합니다.
2. 수동 호출키: 개별 프롬프트마다 개별 `호출 단축키`를 지정합니다. 지정된 호출키를 누르면 해당 프롬프트가 작동합니다.
3. 키워드 호출: input text가 프롬프트 설정의 `호출 키워드`와 일치하면 해당 프롬프트를 실행합니다.  
  
### 자동 호출키 사용 지침
1. 자동 호출로 사용하려는 프롬프트라면 `후보 등록` 체크박스를 활성화 합니다.
2. `{text} description` 항목에서는 프롬프트의 기능이 아니라, 입력 텍스트 `{text}`의 유형(Type/Nature)을 묘사해야 합니다.
3. AI는 입력된 텍스트와 가장 잘 어울리는 `{text} description` 가진 프롬프트를 찾아냅니다.  
- **Good Examples (입력 데이터의 특징 묘사)**:
  - 'complete or incomplete radiologic report'
  - 'text containing three numbers likely HU of adrenal mass'
  - 'three numbers diameter of prostate'
  - 'radiologic report of rectal cancer'
- **Bad Examples (행동 중심 서술)**:
  - 'Summarize the report' (X) -> *입력 텍스트가 '요약' 그 자체는 아닙니다.*
  - 'Calculate washout ratio' (X) -> *입력 텍스트가 '계산'은 아닙니다.*
  - 
### 프롬프트 작성 지침 (Prompt Engineering) 
<p><code>{text}</code>(원본), <code>{rag}</code>(참조 문서), <code>{변수}</code>(사용자 입력)를 조합하여 강력한 자동화 도구를 만드세요.</p>

1. 프롬프트 작성시 추천 형식
- **앞쪽 (지시)**: "다음 데이터에 대해 작업하라."
- **중간 (데이터)**: 분석할 원본 데이터 `{text}` 및 부가 매개 변수 배치.
- **뒷쪽 (필터)**: "반드시 최종 결과만 **<|FINAL|>** 태그 안에 넣고, 태그 외부에는 어떤 설명도 적지 마라." (가장 중요)

2. 핵심 치환자 (Placeholders)
- **`{text}`**: 단축키를 누르기 전 사용자가 선택한 input text가 들어갈 자리입니다.
- **`{red}`**: 'red' 영역을 OCR한 text가 들어갈 자리입니다. 
- **`{green}`**:'green' 영역을 OCR한 text가 들어갈 자리입니다.
- **`{blue}`**: 'blue' 영역을 OCR한 text가 들어갈 자리입니다.
- **`{rag}`**: **RAG(참조) 내용**이 들어갑니다. 설정 창의 RAG 버튼을 통해 텍스트를 저장해두고 활용할 수 있습니다.
- **`{clipboard}`**: clipboard의 텍스트가 들어갑니다. 이미지라면 OCR 실행한 이후 텍스트를 치환합니다.
- **`{pin}`**: 메인패널의 pin으로 지정한 텍스트박스에서 실행 시점의 전체 내용을 읽습니다. 다른 곳에 포커스가 있어도 지정한 컨트롤을 읽습니다. pin의 식별 정보와 창 안의 상대 좌표를 저장하여 재실행 후 기존 대상을 우선 찾고, 복구에 실패하면 저장한 위치에 pin을 새로 지정해 복구를 시도합니다. 창이 이동해도 창 안의 위치를 사용합니다. 대상 창이 아직 없으면 메인패널에서 자동 재시도하고, 프롬프트 실행 시에도 다시 시도합니다. 대상 창을 확인할 수 없거나 저장된 위치를 사용할 수 없으면 직접 pin을 다시 지정해야 합니다. 이전 pin은 정상 복구될 때 좌표를 자동 보완하며, 좌표도 없고 정상 복구도 안 되면 한 번 다시 지정해야 합니다. 직접 해제한 pin은 복원하지 않습니다. 비밀번호 필드와 텍스트 읽기를 지원하지 않는 컨트롤은 오류를 표시합니다.

3. `{red}` 영역을 캡쳐하여 오타를 수정하는 프롬프트 예시
```text
[Task]
1. Objective: Identify only clear spelling or typographical errors (e.g., 'recieve' → 'receive'). 
2. Strict Constraint (No Semantic Changes): 
   - DO NOT flag words that are spelled correctly even if they are contextually awkward or semantically incorrect (e.g., if "informed" is used instead of "inferred", do NOT flag it because "informed" is a valid English word).
   - Only modify a word if the typo is unmistakable (i.e., the word does not exist in the dictionary or is a clear character substitution error).
3. Identity Check: If your proposed "corrected" word is identical to the "original" word, it is NOT a typo. Do not include such instances in the final report.
4. Review Process:
   - Step 1 (Detection): Scan for spelling errors.
   - Step 2 (Verification): For every detected error, verify: "Is this a valid dictionary word?" If yes, discard the error.
   - Step 3 (Finalization): Output report inside specified tags. Report must contain confirmed typographical errors or 'Typos: none' if there is no typo.

[Source Text] 
{red}
 
[Output Format]
<|FINAL|>
Typos:
- Line X: original → corrected
  context: ...
<|/FINAL|>
```

### `후속 액션` 지침
- AI의 출력결과를 적용하는 방식을 지정합니다.
- 5가지 방식이 있습니다: `none`, `AI 선택`, `기존 {text} 교체`, `칸 띄우고 추가`, `줄 바꾸고 추가`, `클립보드에 보관`
- `AI 선택`에 대해: `신규` 버튼을 눌러 AI가 판단 대상으로 삼을 `후속 액션 프리셋`을 생성할 수 있습니다. `AI 선택 기준`에 작성해둔 내용에 따라 AI가 적절한 `후속 액션`을 선택합니다. 출력결과를 적용하는 것에 더해 단축키 입력을 등록할 수 있습니다. 예를 들어 `기존 {text} 교체`와 `ctrl+shift+f1` 단축키를 후속 액션에 등록해두면, `{text}`를 바꾸기 한 이후 `ctrl+shift+f1`이 실행됩니다. 
- 프리셋 옆의 `저장`은 해당 프리셋의 내용만 저장하며 현재의 AI/수동 실행 선택은 유지합니다. 실행 방식을 바꾸려면 목록에서 `AI 선택` 또는 사용할 고정 프리셋을 고른 뒤 프롬프트를 저장합니다.
- 프리셋의 `팝업 skip`을 체크하면 해당 결과를 갱신한 후 창을 뒤로 보냅니다. 체크하지 않은 결과는 응답 완료 시점에 설정된 팝업 표시 방식(예: 한 번만 가장 위에)을 적용합니다. 팝업의 재시도도 새 결과로 후속 액션을 다시 선택해 표시 방식을 적용하며, 텍스트 붙여넣기나 단축키는 반복하지 않습니다.


# 2. 고급 사용 방법

### Tool 사용법.
- tool이란: AI가 모델 외부에서 이용할 수 있는 기능입니다. 예를 들어 계산기, 외부 API 호출 등이 있습니다. LM replacer는 javascript를 이용한 tool 작동을 지원합니다. ai가 요청한 tool은 클라이언트 측에서 작동됩니다. 네트워크 통신은 지원되지 않습니다. 파일 I/O는 제한적으로 지원됩니다.
- tool 사용 이유: Launguage model은 수학 계산이 정확하지 않을 수 있습니다. 따라서 계산 기능은 tool을 이용하는 것이 좋습니다. 
- AI의 tool 선택: AI는 tool 설정 페이지의 `설명`을 보고 tool을 선택합니다. 프롬프트 설정란의 `사용할 tool` 영역에 이름이 적힌 tool이 후보로서 ai에게 전달되며, 이 칸이 공란인 경우 전체 tool이 후보로 전달됩니다.
- tool 호출 강제하기: 
    Tool 호출을 강제하기 위해서는 구조적, 논리적으로 tool 없이 결과 반환이 불가능하도록 설계해야 합니다. 
    이를 위해 미호출시 '출력 금지' 규칙을 명시합니다. (If the specified tool is NOT called successfully, output NOTHING.) 
    최종 출력 포멧은 tool 반환값에 직접 의존 합니다. (TOOL_RESULT is defined strictly as the literal output returned by the tool.)
```text
<<<수식을 'calculate_expression'이름의 tool을 사용하여 계산하는 프롬프트 예시>>>
[Task]
1. Determine whether the source text represents a valid arithmetic expression.
2. If valid, call the calculate_expression tool using the source text as input.
3. Do not modify, rewrite, or interpret the expression.
4. If the tool call fails or is not executed, produce a fail report using the 'Output Format'.
5. TOOL_RESULT is strictly the literal output returned by the calculate_expression tool.
6. Output ONLY TOOL_RESULT inside the FINAL tags.

[Source]
{text}

[Output Format]
<|FINAL|>
TOOL_RESULT
<|/FINAL|>
```

### 부가 매개변수 사용하기  
- **사용법:** 프롬프트 내에 중괄호 `{}` 를 이용하여 원하는 변수명을 임의로 추가하세요 (text, red, green, blue, rag 제외).
- **예시:** Translate to {target_lang} with {tone} tone.
- **효과:** 실행 시 사용자가 `{target_lang}`과 `{tone}`을 추가 입력하는 입력창이 팝업 됩니다.
```text
[Task]
Translate the source text into {target_lang} using a {tone} tone, and output the result inside <|FINAL|> tags.
 
[Source Text]
{text}
 
[Output format]
<|FINAL|>
Result here.
<|/FINAL|>
```

### 구조화된 보고서 만들기 (Structured Output via Text)
- YAML 형식의 JSON 스키마를 이용하는 이유: structured report를 결과물로 원할 때 AI에게 결과값들의 형식을 명확히 알려주는 방법입니다. 스키마를 이용하면 성별을 `남/녀`, `male/female`, `m/f` 같은 형식 들 중 어떤 형태로 작성하게 할지 엄격하게 정해 줄 수 있습니다. 특히 YAML 형식은 괄호나 따옴표 등 불필요한 기호가 적어 LLM의 토큰을 절약하고, 구조를 직관적으로 이해하게 돕는 데 매우 유리합니다.
- 작성 방법: 복잡한 스키마를 처음부터 YAML로 직접 짜는 것은 번거롭습니다. 다른 AI (Copilot, ChatGPT) 등을 활용하여 변환하거나 생성하세요.
"AI에게 보고서 작성을 지시하려고 해. AI에게 항목별 형식과 가능한 결과값을 지시할 수 있도록 YAML 형식의 JSON 스키마를 짜줘. 정보가 없을 때는 null 값을 허용하도록 해줘."
- 필수 사항: Null 값 허용하기
원본 텍스트에 정보가 없을 때 AI가 거짓말(Hallucination)을 하지 못하게 하려면, "모르면 null을 써라"라고 명시해야 합니다.
```text
<<<YAML 형식의 JSON 스키마를 이용한 환자 정보 structured report 프롬프트 예시>>>
[Task]
1. 분석: `Source Text` 내부에서 정보 추출 및 BMI(kg/m^2) 계산. 
2. 규칙: 보고 양식은 후술하는 `JSON Schema`를 따르며 정보 부재 시 null 처리.계산에는 `calculate_expression` tool 이용. 
3. 출력: 보고서를 `Output Format`에 따라 작성.

[JSON Schema (YAML Format)]
type: object
properties:
  age:
    type:
      - integer
      - "null"
  sex:
    type:
      - string
      - "null"
    enum:
      - Male
      - Female
      - Unknown
      - null
  height:
    type:
      - number
      - "null"
  weight:
    type:
      - number
      - "null"
required:
  - age
  - sex
  - height
  - weight

[Source Text]
{text}

[Output Format]
<|FINAL|>
[진단 보고서]
* age: 
* sex: 
* height: 
* weight: 
* BMI: 
<|/FINAL|>
```
```
<<<예시: 결과물 >>> 
[진단 보고서]
* age: 45
* sex: Male
* height: 180
* weight: 75
* BMI: 23.15
 ```

### RAG를 위한 YAML 지식베이스 생성 프롬프트
- RAG를 위한 가이드라인, staging 규칙, 진단 알고리즘 등을 YAML 형식으로 구조화한 지식베이스를 생성하는 프롬프트 입니다.
- chat-gpt, gemini, claude 같이 성능 좋은 LLM에 해당 프롬프트를 입력해서 생성하세요.
- 결과물은 프롬프트 설정란의 'RAG' 버튼(또는 상태 표시 라벨)을 눌러 나타나는 팝업창에 입력하세요. 프롬프트 본문에 `{rag}` 변수를 추가하면 작동 시 해당 내용으로 치환되어 AI에게 전달됩니다.

```text
Thoroughly analyze the official literature of the [Target Disease and Guidelines] provided below, and create a single, fully internalized [YAML Knowledge Base] so that a local 20B LLM can perform zero-shot diagnostic assistance and staging determination.

[Target Disease and Guidelines]
- Target Disease: [e.g., Prostate Cancer / Breast Cancer / Lung Cancer]
- Applied System: [e.g., PI-RADS v2.1 / BI-RADS 5th ed / AJCC TNM 8th ed]
- References/Links: 
  1. [Full text of guideline PDF, web page link, or text input]
  2. [Standard reporting template or manual PDF, web page link, or text input]

[Mandatory Guidelines]
- The goal is not to create an "explanatory summary," but to generate a "single YAML knowledge base that structures the rules specified in the official literature into a mechanically executable format without omission."
- The final YAML must be detailed enough to assist in standard terminology mapping, risk calculation, staging determination, and the generation of a standard plain text report upon receiving a free-text medical report.
- Do not include anything not found in the provided literature. Structure the rules, exceptions, tie-breakers, thresholds, sequence fallbacks, lesion count limits, staging mapping, and management rules strictly as stated in the original text.
- The original text of the provided official literature strictly supersedes general medical knowledge or the model's memory.
 
[Technical and Structural Requirements]
1. Lexicon Dictionary: Explicitly state the 'Definition' and 'Options (allowed word lists)' for all imaging/pathological findings defined in the guideline, so the LLM can convert the user's free text into standard terminology.
2. Diagnostic/Staging Logic: Do not hardcode arbitrary logical structures. Thoroughly analyze the original guideline to structure the diagnostic algorithm specific to that system. Organize it into logic blocks that 100% faithfully follow the reasoning methods stated in the original text (e.g., combinations of findings, score summation, size thresholds, T/N/M mapping).
3. Management: Include clinical recommendations (e.g., biopsy, follow-up interval, surgery) according to the derived grade/stage.
4. Output Reporting Template: If the reference literature includes a standard reporting template, create an `output_reporting_template` block.
   - Constraint 1: Strictly instruct that any missing information must be assigned a `null` value or `[Not described]`. Do not arbitrarily assume 'Benign' or 'Negative' if specific findings are not mentioned.
   - Constraint 2: Include a specific sub-key named `instruction_for_llm` within this block that states: "Use this YAML structure as a checklist. Your final output must be a plain text report using standard terminology, not a YAML file."
5. If there is any content not specified above, document it first and have it reviewed later.

[Output Format and Initial Validation]
Please provide your response in the following order:
1. **[YAML Knowledge Base]**: Provide the complete result inside a single YAML code block.
2. **[Validation Report]**: After the YAML block, provide a brief report comparing your generated logic against the references, explicitly checking for any omissions, unhandled edge cases, or potential errors.
```
