using System;

namespace LMReplacer
{
    internal class OcrException : InvalidOperationException
    {
        public OcrException(string message) : base(message)
        {
        }

        public OcrException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }

    internal sealed class OcrUnavailableException : OcrException
    {
        public OcrUnavailableException(string message) : base(message)
        {
        }
    }

    internal sealed class OcrRequestException : OcrException
    {
        public OcrRequestException(string message) : base(message)
        {
        }

        public OcrRequestException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }

    internal sealed class OcrImageProcessingException : OcrException
    {
        public OcrImageProcessingException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}
