using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal static class ResultChatSeedBuilder
    {
        internal static List<Message> Build(HistoryItem seed, Action<Exception> reportParseError)
        {
            var history = new List<Message>();
            if (!TryInitializeFromTranscript(seed, history, reportParseError))
            {
                InitializeFallback(seed, history);
            }

            return history;
        }

        private static bool TryInitializeFromTranscript(HistoryItem seed, List<Message> history, Action<Exception> reportParseError)
        {
            if (string.IsNullOrWhiteSpace(seed.FullTranscript))
            {
                return false;
            }

            try
            {
                string requestJson;
                string responseJson;
                if (!ResultChatTranscriptParser.TryExtractJson(
                    seed.FullTranscript,
                    out requestJson,
                    out responseJson))
                {
                    return false;
                }

                var requestPayload = JObject.Parse(requestJson);
                var messagesToken = requestPayload["messages"];
                if (messagesToken == null || messagesToken.Type != JTokenType.Array)
                {
                    return false;
                }

                var parsedMessages = messagesToken.ToObject<List<Message>>() ?? new List<Message>();
                foreach (var message in parsedMessages.Where(IsUsableMessage))
                {
                    history.Add(message);
                }

                if (!string.IsNullOrWhiteSpace(responseJson))
                {
                    var response = JsonConvert.DeserializeObject<OpenAiApiResponse>(responseJson);
                    Message finalMessage = OpenAiApiResponse.GetFirstMessage(response);
                    if (finalMessage != null)
                    {
                        history.Add(finalMessage);
                    }
                }

                return history.Count > 0;
            }
            catch (Exception ex)
            {
                reportParseError(ex);
                history.Clear();
                return false;
            }
        }

        private static void InitializeFallback(HistoryItem seed, List<Message> history)
        {
            if (!string.IsNullOrWhiteSpace(seed.SystemPrompt))
            {
                history.Add(new Message { Role = "system", Content = seed.SystemPrompt });
            }

            string context = BuildFallbackContext(seed);
            if (!string.IsNullOrWhiteSpace(context))
            {
                history.Add(new Message { Role = "system", Content = context });
            }

            string prompt = seed.ExecutedPrompt_Content;
            if (string.IsNullOrWhiteSpace(prompt))
            {
                prompt = seed.ExecutedPrompt_Template;
            }

            if (!string.IsNullOrWhiteSpace(prompt))
            {
                history.Add(new Message { Role = "user", Content = prompt });
            }

            if (!string.IsNullOrWhiteSpace(seed.ReplacementText))
            {
                history.Add(new Message { Role = "assistant", Content = seed.ReplacementText });
            }
        }

        private static string BuildFallbackContext(HistoryItem seed)
        {
            var sb = new StringBuilder();
            sb.AppendLine("The following information came from the popup result that opened this chat.");
            AppendSection(sb, "Prompt Title", seed.ExecutedPrompt_Title);
            AppendSection(sb, "Selected Text", seed.SelectedText);
            AppendSection(sb, "Full Text", seed.FullText);
            AppendSection(sb, "Executed Prompt", seed.ExecutedPrompt_Content);
            AppendSection(sb, "Result", seed.ReplacementText);

            if (seed.ToolExecutionHistory != null && seed.ToolExecutionHistory.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Tool Execution History:");
                foreach (var record in seed.ToolExecutionHistory)
                {
                    sb.AppendLine("- " + record.ToolName);
                    AppendSection(sb, "Arguments", record.Arguments);
                    AppendSection(sb, "Result", record.Result);
                }
            }

            return sb.ToString();
        }

        private static void AppendSection(StringBuilder sb, string title, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            sb.AppendLine();
            sb.AppendLine("[" + title + "]");
            sb.AppendLine(value);
        }

        private static bool IsUsableMessage(Message message)
        {
            return message != null && !string.IsNullOrWhiteSpace(message.Role);
        }
    }
}
