using System.Collections.Generic;

namespace LMReplacer
{
    internal sealed class OptimizationCandidateRequest
    {
        internal string GuideContent { get; set; }
        internal string StrictRules { get; set; }
        internal string CurrentPrompt { get; set; }
        internal string InputText { get; set; }
        internal string IdealAnswer { get; set; }
        internal string CurrentResult { get; set; }
        internal string PreviousFeedback { get; set; }
        internal List<string> Tools { get; set; }
        internal int BranchCount { get; set; }
    }

    internal sealed class OptimizationSelectionRequest
    {
        internal int CandidateCount { get; set; }
        internal string IdealAnswer { get; set; }
        internal List<string> CandidateResults { get; set; }
    }

    internal static class PromptOptimizationRequestBuilder
    {
        internal static string BuildStrictRules(PromptItem prompt, string tag, string closingTag)
        {
            return $@"## 1. 작성 시 지침 (Strict Rules)
1. **변수 유지**: 기존 프롬프트의 기본 매개변수 {{text}} 및 부가 매개변수({(prompt.Arguments != null ? string.Join(", ", prompt.Arguments) : "없음")})를 반드시 포함하여 작성하세요.
2. **변수 추가**: 기존 프롬프트에 기본 매개변수 {{text}}가 없다면 추가해도 좋습니다. 부가 매개변수({(prompt.Arguments != null ? string.Join(", ", prompt.Arguments) : "없음")})는 추가하지 않습니다. 필요시 사용자가 직접 추가합니다.
3. **중괄호 사용 금지**: 기본 매개변수 {{text}}와 기존의 부가 매개변수 외에는 중괄호를 사용하지 마세요. 중괄호로 표시된 변수들은 lmreplacer가 매개변수로 인식, 다른 text로 변환되어 사용됩니다.
4. **Parameter Isolation**: 치환되는 매개변수는 개행·특수문자를 포함할 수 있으므로 반드시 [Input], [Source], [Data] 등 독립된 섹션에만 배치하고, 지시문이나 출력 규칙 내부에 직접 포함하지 마세요.
5. **토큰 효율화**: 불필요한 서술어는 줄이세요.
6. **출력 태그 준수**: 결과물은 반드시 {tag} 태그 내에 출력되도록 설계하세요. (예: {tag}결과{closingTag})
7. **구조화**: 'structured report' 작성이 목표라면 가이드의 '구조화된 보고서 만들기' 설명을 참고하세요.
8. **프롬프트는 영문으로 작성**";
        }

        internal static string BuildCandidates(OptimizationCandidateRequest request)
        {
            return $@"
현재 프롬프트 개선을 진행하고 있습니다. 너는 LMReplacer 전용 프롬프트 엔지니어로서 아래 가이드와 지침을 준수하여 프롬프트를 최적화해야 합니다.

## 0. LMReplacer 사용자 가이드 (Manuals)
{request.GuideContent}

{request.StrictRules}

## 2. 현재 실행 정보 (Current Context)
- 기존 프롬프트:
{request.CurrentPrompt}

- 목적을 달성하기 위한 입력 텍스트:
{request.InputText}

- 원하는 모범 답안 (목표 형태):
{request.IdealAnswer}

- 기존 프롬프트 실행 결과:
{request.CurrentResult}

{request.PreviousFeedback}

[사용 가능한 추가 정보]
- 허용된 Tool 목록: {(request.Tools != null ? string.Join(", ", request.Tools) : "없음")}

## 3. 작업 지시 (Instructions)
위 결과를 철저히 분석하고, 모범 답안과 정확히 일치하는(또는 나은) 결과를 내기 위해 기존 프롬프트를 다양하게 개선한 새로운 프롬프트 후보를 정확히 {request.BranchCount}개 작성해 주세요. (형식 변경, 토큰 절약형, 상세 설명형, Few-shot 추가 등 다양하게 시도)

!중요!: JSON 객체 포맷으로 다음 구조에 맞게 응답해야 합니다.
{{
  ""prompts"": [
    ""후보 1 프롬프트 텍스트 전체"",
    ""후보 2 프롬프트 텍스트 전체""
  ]
}}";
        }

        internal static string BuildSelection(OptimizationSelectionRequest request)
        {
            // Preserve the legacy label's trailing space without trailing source whitespace.
            return $@"
다음은 {request.CandidateCount}개의 프롬프트 후보들을 시도한 검증 결과입니다. 모범 답안과 비교하여 가장 형태가 유사하고 에러가 없는 훌륭하고 안정적인 결과를 낸 단 하나의 프롬프트를 최종 선택해주세요.

모범답안:{" "}
{request.IdealAnswer}

후보별 프롬프트 및 복수 실행 결과:
{string.Join("\n\n---\n\n", request.CandidateResults)}

가장 좋은 프롬프트 부분의 순수 텍스트와 그 선택 이유/판단 피드백을 다음 JSON 구조로 응답해주세요:
{{
  ""best_prompt"": ""선택한 프롬프트 텍스트"",
  ""reasoning"": ""선택한 이유 (안정성 및 모범답안 일치도 등)""
}}";
        }
    }
}
