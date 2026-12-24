namespace LMReplacer
{
    internal sealed class MainPanelSttActionResult
    {
        public bool Attempted { get; set; }
        public bool Succeeded { get; set; }
        public string PromptName { get; set; } = "none";
        public string OutputText { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
        public string StatusText { get; set; } = string.Empty;

        internal static MainPanelSttActionResult CreateDefault()
        {
            return new MainPanelSttActionResult
            {
                Attempted = false,
                Succeeded = true,
                PromptName = "none",
                OutputText = string.Empty,
                Notes = string.Empty
            };
        }

        internal static MainPanelSttActionResult CreateSpeechParameter(string transcript)
        {
            string normalizedTranscript = SttTextBoxLineEndingNormalizer.Normalize(transcript);
            bool hasTranscript = !string.IsNullOrWhiteSpace(normalizedTranscript);
            string message = hasTranscript
                ? "Speech transcript captured for prompt parameter."
                : "There was no speech transcript to process.";

            return new MainPanelSttActionResult
            {
                Attempted = true,
                Succeeded = hasTranscript,
                PromptName = "{speech}",
                OutputText = normalizedTranscript,
                Notes = message,
                StatusText = message
            };
        }

        internal static MainPanelSttActionResult CreateCanceled(PromptExecutionSession operation)
        {
            string note;
            if (operation != null &&
                operation.CancellationReason == PromptExecutionCancellationReason.ApplicationShutdown)
            {
                note = "Transcript postprocessing was canceled because the application is shutting down.";
            }
            else
            {
                note = "Transcript postprocessing was canceled because the main panel was closed.";
            }

            return new MainPanelSttActionResult
            {
                Attempted = false,
                Succeeded = false,
                PromptName = "none",
                OutputText = string.Empty,
                Notes = note,
                StatusText = "Transcript postprocessing was canceled."
            };
        }
    }
}
