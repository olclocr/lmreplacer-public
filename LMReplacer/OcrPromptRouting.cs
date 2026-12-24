namespace LMReplacer
{
    internal static class OcrPromptRouting
    {
        public const string RedKeyword = "OCR red \uD638\uCD9C";
        public const string GreenKeyword = "OCR green \uD638\uCD9C";
        public const string BlueKeyword = "OCR blue \uD638\uCD9C";
        public const string RoiKeyword = "OCR \uC601\uC5ED \uC9C0\uC815 \uC2E4\uD589";

        public static string GetKeyword(CaptureOverlayColor color)
        {
            switch (color)
            {
                case CaptureOverlayColor.Green:
                    return GreenKeyword;
                case CaptureOverlayColor.Blue:
                    return BlueKeyword;
                default:
                    return RedKeyword;
            }
        }
    }
}
