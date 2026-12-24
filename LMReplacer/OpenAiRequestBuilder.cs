using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace LMReplacer
{
    // Owns wire construction only; catalog IO, transport and diagnostics stay in the service.
    internal static class OpenAiRequestBuilder
    {
        public static Dictionary<string, object> CreateCompletion(
            ServerSettings settings,
            string promptMessage,
            string systemPrompt,
            bool? enableThinking,
            double? temperature)
        {
            var payload = CreatePayload(settings.ModelName, CreatePromptMessages(settings, promptMessage, systemPrompt), temperature);
            OpenAiModelRequestOptions.Apply(payload, settings.ModelName, settings.ServiceProvider, enableThinking);
            return payload;
        }

        public static Dictionary<string, object> CreateToolChoice(
            ServerSettings settings,
            string promptMessage,
            object toolDefinition,
            string toolName,
            string systemPrompt,
            bool? enableThinking,
            double? temperature)
        {
            var payload = CreatePayload(settings.ModelName, CreatePromptMessages(settings, promptMessage, systemPrompt), temperature);
            payload["tools"] = new List<object> { toolDefinition };
            payload["tool_choice"] = new { type = "function", function = new { name = toolName } };
            OpenAiModelRequestOptions.Apply(payload, settings.ModelName, settings.ServiceProvider, enableThinking);
            return payload;
        }

        public static Dictionary<string, object> CreateHistory(
            ServerSettings settings,
            List<Message> history,
            string systemPrompt,
            double? temperature)
        {
            // History deliberately accepts whitespace and does not inherit the base system prompt.
            var messages = new List<object>();
            if (!string.IsNullOrEmpty(systemPrompt)) messages.Add(new { role = "system", content = systemPrompt });
            foreach (var message in history) messages.Add(message);
            return CreatePayload(settings.ModelName, messages, temperature);
        }

        public static object CreateOcr(ServerSettings settings, string base64Image)
        {
            return new
            {
                model = settings.OcrModelName,
                messages = new[]
                {
                    new
                    {
                        role = "user",
                        content = new object[]
                        {
                            new { type = "text", text = settings.OcrSystemPrompt },
                            new { type = "image_url", image_url = new { url = $"data:image/png;base64,{base64Image}" } }
                        }
                    }
                },
                temperature = 0.0 // OCR should be deterministic
            };
        }

        public static string Serialize(IDictionary<string, object> payload, bool useStructuredOutput = false)
        {
            if (useStructuredOutput) payload["response_format"] = new { type = "json_object" };
            return JsonConvert.SerializeObject(payload, Formatting.Indented, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
        }

        private static List<object> CreatePromptMessages(ServerSettings settings, string promptMessage, string systemPrompt)
        {
            string effectiveSystemPrompt = string.IsNullOrWhiteSpace(systemPrompt) ? settings.BaseSystemPrompt : systemPrompt;
            var messages = new List<object>();
            if (!string.IsNullOrWhiteSpace(effectiveSystemPrompt)) messages.Add(new { role = "system", content = effectiveSystemPrompt });
            messages.Add(new { role = "user", content = promptMessage });
            return messages;
        }

        private static Dictionary<string, object> CreatePayload(string modelName, List<object> messages, double? temperature)
        {
            return new Dictionary<string, object>
            {
                { "model", modelName },
                { "messages", messages },
                { "temperature", temperature }
            };
        }
    }
}
