using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed class ClipboardPlaceholderResolver
    {
        private readonly OcrProcessingService _ocrProcessingService;

        public ClipboardPlaceholderResolver(OcrProcessingService ocrProcessingService)
        {
            _ocrProcessingService = ocrProcessingService ?? throw new ArgumentNullException(nameof(ocrProcessingService));
        }

        public async Task<string> ResolveAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (ClipboardPlaceholderContent content = ClipboardPlaceholderReader.Capture())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (content.HasImage)
                {
                    Bitmap image = content.DetachImage();
                    string text = await _ocrProcessingService.ExtractTextAsync(image).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    return text ?? string.Empty;
                }

                return SttTextBoxLineEndingNormalizer.Normalize(content.Text);
            }
        }
    }

    internal static class ClipboardPlaceholderReader
    {
        private const int ClipboardReadAttempts = 3;

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        public static ClipboardPlaceholderContent Capture()
        {
            return RunOnSta(
                "read clipboard placeholder content",
                () =>
                {
                    ClipboardOperationException lastSequenceFailure = null;
                    for (int attempt = 0; attempt < ClipboardReadAttempts; attempt++)
                    {
                        uint sequenceBefore = GetRequiredSequenceNumber();
                        ClipboardPlaceholderContent content = MaterializeContent();
                        uint sequenceAfter = GetRequiredSequenceNumber();
                        if (sequenceBefore == sequenceAfter)
                        {
                            return content;
                        }

                        content.Dispose();
                        lastSequenceFailure = new ClipboardOperationException(
                            "The clipboard changed while LMReplacer was reading it for a prompt placeholder.");
                    }

                    throw lastSequenceFailure ?? new ClipboardOperationException(
                        "The clipboard could not be read in a stable state.");
                });
        }

        private static ClipboardPlaceholderContent MaterializeContent()
        {
            if (Clipboard.ContainsImage())
            {
                using (Image image = Clipboard.GetImage())
                {
                    if (image != null)
                    {
                        return ClipboardPlaceholderContent.FromImage(new Bitmap(image));
                    }
                }
            }

            if (Clipboard.ContainsText())
            {
                return ClipboardPlaceholderContent.FromText(Clipboard.GetText());
            }

            return ClipboardPlaceholderContent.Empty();
        }

        private static uint GetRequiredSequenceNumber()
        {
            uint sequenceNumber = GetClipboardSequenceNumber();
            if (sequenceNumber == 0)
            {
                throw new ClipboardOperationException(
                    "The clipboard sequence number is unavailable, so safe placeholder capture cannot be guaranteed.");
            }

            return sequenceNumber;
        }

        private static T RunOnSta<T>(string operationName, Func<T> action)
        {
            T result = default(T);
            Exception failure = null;
            var staThread = new Thread(() =>
            {
                try
                {
                    result = action();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });
            staThread.IsBackground = true;
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            staThread.Join();

            if (failure != null)
            {
                var clipboardFailure = failure as ClipboardOperationException;
                if (clipboardFailure != null)
                {
                    throw clipboardFailure;
                }

                throw new ClipboardOperationException(
                    $"Failed to {operationName}.",
                    failure);
            }

            return result;
        }
    }

    internal sealed class ClipboardPlaceholderContent : IDisposable
    {
        private Bitmap _image;

        private ClipboardPlaceholderContent(string text, Bitmap image)
        {
            Text = text ?? string.Empty;
            _image = image;
        }

        public string Text { get; private set; }

        public bool HasImage
        {
            get { return _image != null; }
        }

        public static ClipboardPlaceholderContent Empty()
        {
            return new ClipboardPlaceholderContent(string.Empty, null);
        }

        public static ClipboardPlaceholderContent FromText(string text)
        {
            return new ClipboardPlaceholderContent(text, null);
        }

        public static ClipboardPlaceholderContent FromImage(Bitmap image)
        {
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }

            return new ClipboardPlaceholderContent(string.Empty, image);
        }

        public Bitmap DetachImage()
        {
            Bitmap image = _image;
            _image = null;
            return image;
        }

        public void Dispose()
        {
            if (_image != null)
            {
                _image.Dispose();
                _image = null;
            }
        }
    }
}
