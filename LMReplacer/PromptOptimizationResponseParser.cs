using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal sealed class OptimizationSelectionState
    {
        internal string Prompt { get; set; }
        internal string Result { get; set; }
        internal string Feedback { get; set; }
    }

    internal static class PromptOptimizationResponseParser
    {
        internal static List<string> ParseCandidates(string content, Action<Exception> reportParseError)
        {
            List<string> candidates = new List<string>();
            try {
                var jObj = JObject.Parse(content);
                if (jObj["prompts"] is JArray arr) {
                    candidates = arr.Select(t => t.ToString()).ToList();
                }
            } catch (Exception ex) {
                reportParseError(ex);
                candidates.Add(content); // fallback
            }
            return candidates;
        }

        internal static void ApplySelection(string content, List<string> candidates,
            OptimizationSelectionState state, Action<Exception> reportParseError)
        {
            try {
                var jObj = JObject.Parse(content);
                state.Prompt = jObj["best_prompt"]?.ToString() ?? candidates[0];
                state.Result = "선택된 프롬프트입니다. 이전 후보군 중 평가 결과에 기반합니다.";
                state.Feedback = $"이전 루프의 AI 평가 피드백: {jObj["reasoning"]}";
            } catch (Exception ex) {
                reportParseError(ex);
                state.Prompt = candidates[0];
                state.Feedback = "파싱 실패로 인한 폴백 후보 선정.";
            }
        }
    }
}
