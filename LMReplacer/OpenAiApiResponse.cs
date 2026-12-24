using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace LMReplacer
{
    public class OpenAiApiResponse
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("object")]
        public string Object { get; set; }

        [JsonProperty("created")]
        public long Created { get; set; }

        [JsonProperty("model")]
        public string Model { get; set; }

        [JsonProperty("choices")]
        public List<Choice> Choices { get; set; }

        [JsonProperty("usage")]
        public Usage Usage { get; set; }

        [JsonProperty("response")]
        public OpenAiResponse Response { get; set; } 
        
        
        [JsonProperty("output")]
        public List<ResponseOutput> Output { get; set; }

        [JsonIgnore]
        public string RawJson { get; set; } 

        [JsonIgnore]
        public string FullTranscript { get; set; }

        [JsonIgnore]
        public List<ToolExecutionRecord> ToolExecutionHistory { get; set; } = new List<ToolExecutionRecord>();

        internal static Message GetFirstMessage(OpenAiApiResponse response)
        {
            if (response == null || response.Choices == null || response.Choices.Count == 0)
            {
                return null;
            }

            return response.Choices[0].Message;
        }

        internal static string ExtractReasoningText(OpenAiApiResponse response)
        {
            var choiceMessage = response?.Choices?.FirstOrDefault()?.Message;
            if (!string.IsNullOrWhiteSpace(choiceMessage?.ReasoningContent))
            {
                return choiceMessage.ReasoningContent.Trim();
            }

            if (!string.IsNullOrWhiteSpace(choiceMessage?.Reasoning))
            {
                return choiceMessage.Reasoning.Trim();
            }

            var reasoningParts = new List<string>();
            AppendReasoningParts(reasoningParts, response?.Output);
            AppendReasoningParts(reasoningParts, response?.Response?.Output);

            if (reasoningParts.Count == 0)
            {
                return null;
            }

            return string.Join(Environment.NewLine + Environment.NewLine, reasoningParts.Distinct());
        }

        private static void AppendReasoningParts(List<string> reasoningParts, IEnumerable<ResponseOutput> outputs)
        {
            if (reasoningParts == null || outputs == null)
            {
                return;
            }

            foreach (var output in outputs)
            {
                if (output == null)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(output.Reasoning))
                {
                    reasoningParts.Add(output.Reasoning.Trim());
                }

                if (string.Equals(output.Type, "reasoning", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(output.Text))
                {
                    reasoningParts.Add(output.Text.Trim());
                }

                if (output.Content == null)
                {
                    continue;
                }

                foreach (var content in output.Content)
                {
                    if (content == null)
                    {
                        continue;
                    }

                    if (string.Equals(content.Type, "reasoning_text", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(content.Text))
                    {
                        reasoningParts.Add(content.Text.Trim());
                    }
                }
            }
        }
    }

    public class ToolExecutionRecord
    {
        public string ToolName { get; set; }
        public string Arguments { get; set; }
        public string Result { get; set; }
        public DateTime Timestamp { get; set; }
    }

    
    public class OpenAiResponse
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("object")]
        public string Object { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("output")]
        public List<ResponseOutput> Output { get; set; }
    }

    public class ResponseOutput
    {
        [JsonProperty("id")]
        public string Id { get; set; } 

        [JsonProperty("type")]
        public string Type { get; set; } // "reasoning", "message", "function_call"

        [JsonProperty("text")]
        public string Text { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; } 

        [JsonProperty("arguments")]
        public string Arguments { get; set; } 

        [JsonProperty("call_id")]
        public string CallId { get; set; } 

        [JsonProperty("reasoning")]
        public string Reasoning { get; set; }

        [JsonProperty("tool_calls")]
        public List<ToolCall> ToolCalls { get; set; }
        
        
        [JsonProperty("content")]
        public List<ResponseContent> Content { get; set; }
    }
    
    
    public class ResponseContent
    {
        [JsonProperty("type")]
        public string Type { get; set; } // "reasoning_text", "output_text"
        
        [JsonProperty("text")]
        public string Text { get; set; }
    }

    public class Choice
    {
        [JsonProperty("index")]
        public int Index { get; set; }

        [JsonProperty("message")]
        public Message Message { get; set; }

        [JsonProperty("finish_reason")]
        public string FinishReason { get; set; }
    }

    public class Message
    {
        [JsonProperty("role")]
        public string Role { get; set; }

        [JsonProperty("content")]
        public string Content { get; set; }

        [JsonProperty("reasoning_content")]
        public string ReasoningContent { get; set; } 

        [JsonProperty("reasoning")]
        public string Reasoning { get; set; }

        [JsonProperty("tool_calls")]
        public List<ToolCall> ToolCalls { get; set; } 

        [JsonProperty("tool_call_id")]
        public string ToolCallId { get; set; } 
    }

    public class ToolCall
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("function")]
        public FunctionCall Function { get; set; }
    }

    public class FunctionCall
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("arguments")]
        public string Arguments { get; set; }
    }

    public class Usage
    {
        [JsonProperty("prompt_tokens")]
        public int PromptTokens { get; set; }

        [JsonProperty("completion_tokens")]
        public int CompletionTokens { get; set; }

        [JsonProperty("total_tokens")]
        public int TotalTokens { get; set; }
    }
}
