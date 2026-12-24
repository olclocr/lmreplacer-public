using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LMReplacer
{
    public sealed class SttPromptRunner
    {
        private readonly Form1 _mainForm;

        public SttPromptRunner(Form1 mainForm)
        {
            _mainForm = mainForm ?? throw new ArgumentNullException(nameof(mainForm));
        }

        public IReadOnlyList<PromptItem> GetAvailablePrompts()
        {
            return SettingsService.Instance.LoadPrompts() ?? new List<PromptItem>();
        }

        public async Task<string> ExecuteAsync(PromptItem promptItem, string inputText, string fullText = "")
        {
            return await ExecuteAsync(
                promptItem,
                inputText,
                fullText,
                CancellationToken.None).ConfigureAwait(false);
        }

        internal async Task<string> ExecuteAsync(
            PromptItem promptItem,
            string inputText,
            string fullText,
            CancellationToken cancellationToken)
        {
            return await ExecuteAsync(
                promptItem,
                inputText,
                fullText,
                null,
                cancellationToken).ConfigureAwait(false);
        }

        internal async Task<string> ExecuteAsync(
            PromptItem promptItem,
            string inputText,
            string fullText,
            IDictionary<string, string> reservedValues,
            CancellationToken cancellationToken)
        {
            if (promptItem == null)
            {
                throw new InvalidOperationException("No STT prompt is selected.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            reservedValues = await _mainForm.ResolveReservedArgumentsAsync(
                promptItem,
                reservedValues,
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            string finalPrompt;
            try
            {
                finalPrompt = BuildPromptText(promptItem, inputText ?? string.Empty, fullText ?? string.Empty, reservedValues);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog(
                    "Prompt execution failed - Build prompt message",
                    $"Prompt: {promptItem?.Title}\n{ex}");
                throw;
            }
            OpenAiApiResponse response = await _mainForm.ExecuteApiWithToolLoop(
                finalPrompt,
                promptItem,
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (response == null || response.Choices == null || response.Choices.Count == 0)
            {
                LoggingService.AppendToLog(
                    "Prompt execution failed - Apply API response",
                    $"Prompt: {promptItem?.Title}\nReason: API response did not include choices.\nRaw response:\n{response?.RawJson}");
                throw new InvalidOperationException("The prompt did not return a usable response.");
            }
            string rawOutput = response.Choices[0].Message?.Content ?? string.Empty;
            return _mainForm.PromptService.ApplyResponseStrategy(rawOutput, _mainForm.CurrentServerSettings);
        }

        private static string BuildPromptText(
            PromptItem promptItem,
            string inputText,
            string fullText,
            IDictionary<string, string> reservedValues)
        {
            string prompt = PromptItem.RenderPrompt(
                promptItem.Prompt,
                inputText,
                fullText,
                promptItem.RagContent,
                reservedValues,
                PromptItem.GetEffectiveArguments(promptItem).ToDictionary(parameter => parameter, parameter => string.Empty));
            return prompt;
        }
    }
}
