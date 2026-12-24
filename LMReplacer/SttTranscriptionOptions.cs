namespace LMReplacer
{
    public static class SttTranscriptionOptions
    {
        public static readonly string DefaultText =
@"segments, info = model.transcribe(
    audio,
    task=""translate"",
    beam_size=5,
    temperature=0.0,
    condition_on_previous_text=False,
    hotwords=""liver GB gallbladder pancreas spleen lesion mass nodule hyperechoic isoechoic hypoechoic solid cyst bile duct cm mm severe mild moderate, rule out"",
    initial_prompt=""Ultrasound radiology report in English.""
)";

        public static readonly string LegacyDefaultText =
@"segments, info = model.transcribe(
    audio,
    language=""en"",
    task=""transcribe"",
    beam_size=5,
    temperature=0.0,
    condition_on_previous_text=False,
    hotwords=""liver GB gallbladder pancreas spleen lesion mass nodule hyperechoic isoechoic hypoechoic solid cyst bile duct cm mm severe mild moderate"",
    initial_prompt=""Ultrasound radiology report in English.""
)";

        public static string GetEffectiveText(string configuredText)
        {
            string normalizedConfigured = NormalizeLineEndings(configuredText);
            if (string.IsNullOrWhiteSpace(normalizedConfigured))
            {
                return NormalizeLineEndings(DefaultText);
            }

            if (string.Equals(
                normalizedConfigured,
                NormalizeLineEndings(LegacyDefaultText),
                System.StringComparison.Ordinal))
            {
                return NormalizeLineEndings(DefaultText);
            }

            return normalizedConfigured;
        }

        public static string NormalizeLineEndings(string text)
        {
            string normalized = (text ?? string.Empty)
                .Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Replace("\n", System.Environment.NewLine);

            return normalized;
        }
    }
}
