using System;
using System.Drawing;
using System.Threading.Tasks;

namespace LMReplacer
{
    internal sealed class OcrProcessingService
    {
        private readonly OcrService _ocrService;

        public OcrProcessingService(OcrService ocrService)
        {
            _ocrService = ocrService ?? throw new ArgumentNullException(nameof(ocrService));
        }

        public async Task<string> ExtractTextAsync(Bitmap bitmap, bool disposeBitmap = true)
        {
            if (bitmap == null)
            {
                throw new ArgumentNullException(nameof(bitmap));
            }

            try
            {
                string result = await _ocrService.RecognizeAsync(bitmap).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(result))
                {
                    return string.Empty;
                }

                return SttTextBoxLineEndingNormalizer.Normalize(result);
            }
            finally
            {
                if (disposeBitmap)
                {
                    bitmap.Dispose();
                }
            }
        }
    }
}
