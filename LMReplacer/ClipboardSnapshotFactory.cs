using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace LMReplacer
{
    internal static class ClipboardSnapshotFactory
    {
        private const string RichTextWithoutObjectsFormat = "Rich Text Format Without Objects";

        public static ClipboardSnapshot Create(IDataObject source, uint sequenceNumber)
        {
            if (source == null)
            {
                return new ClipboardSnapshot(null, new string[0], sequenceNumber, null);
            }

            string[] formats = source.GetFormats(false)
                .Where(format => !string.IsNullOrWhiteSpace(format))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (formats.Length == 0)
            {
                return new ClipboardSnapshot(null, formats, sequenceNumber, null);
            }

            var dataObject = new DataObject();
            var capturedFormats = new List<string>();
            var ownedResources = new List<IDisposable>();
            string unavailableRichTextFormat = null;
            bool hasCapturedText = false;
            try
            {
                foreach (string format in formats)
                {
                    object sourceValue = source.GetData(format, false);
                    if (sourceValue == null)
                    {
                        if (ShouldSkipClipboardFormat(format))
                        {
                            LogSkippedClipboardFormat(format, "returned no data");
                            continue;
                        }

                        if (string.Equals(format, RichTextWithoutObjectsFormat, StringComparison.OrdinalIgnoreCase))
                        {
                            unavailableRichTextFormat = format;
                            continue;
                        }

                        throw new ClipboardOperationException(
                            $"Clipboard format '{format}' returned no data.", format);
                    }

                    object clonedValue = CloneClipboardValue(format, sourceValue, ownedResources);
                    dataObject.SetData(format, false, clonedValue);
                    capturedFormats.Add(format);
                    hasCapturedText = hasCapturedText ||
                        (clonedValue is string text && text.Length > 0 && IsStandardTextFormat(format));
                }

                if (unavailableRichTextFormat != null)
                {
                    if (!hasCapturedText)
                    {
                        throw new ClipboardOperationException(
                            $"Clipboard format '{unavailableRichTextFormat}' returned no data and no readable text format was captured.");
                    }

                    LogSkippedClipboardFormat(unavailableRichTextFormat, "returned no data and another text format was captured");
                }

                return new ClipboardSnapshot(
                    capturedFormats.Count == 0 ? null : dataObject,
                    capturedFormats,
                    sequenceNumber,
                    ownedResources);
            }
            catch
            {
                foreach (IDisposable resource in ownedResources)
                {
                    resource.Dispose();
                }

                throw;
            }
        }

        private static object CloneClipboardValue(
            string format,
            object sourceValue,
            ICollection<IDisposable> ownedResources)
        {
            if (sourceValue is string || sourceValue is Uri || sourceValue.GetType().IsValueType)
            {
                return sourceValue;
            }

            var image = sourceValue as Image;
            if (image != null)
            {
                var imageClone = (Image)image.Clone();
                ownedResources.Add(imageClone);
                return imageClone;
            }

            var stream = sourceValue as Stream;
            if (stream != null)
            {
                var streamClone = CloneStream(stream);
                ownedResources.Add(streamClone);
                return streamClone;
            }

            var stringCollection = sourceValue as StringCollection;
            if (stringCollection != null)
            {
                var clone = new StringCollection();
                clone.AddRange(stringCollection.Cast<string>().ToArray());
                return clone;
            }

            var array = sourceValue as Array;
            if (array != null)
            {
                Type elementType = sourceValue.GetType().GetElementType();
                if (elementType != null && (elementType.IsValueType || elementType == typeof(string)))
                {
                    return array.Clone();
                }
            }

            throw new ClipboardOperationException(
                $"Clipboard format '{format}' uses unsupported data type '{sourceValue.GetType().FullName}'.");
        }

        private static bool IsStandardTextFormat(string format)
        {
            return string.Equals(format, DataFormats.UnicodeText, StringComparison.OrdinalIgnoreCase)
                || string.Equals(format, DataFormats.Text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(format, DataFormats.Rtf, StringComparison.OrdinalIgnoreCase);
        }

        private static bool ShouldSkipClipboardFormat(string format)
        {
            return string.Equals(format, "EnterpriseDataProtectionId", StringComparison.OrdinalIgnoreCase);
        }

        private static void LogSkippedClipboardFormat(string format, string reason)
        {
            LoggingService.AppendToLog(
                "Clipboard Snapshot Format Skipped",
                $"Format: {format}{Environment.NewLine}Reason: {reason}");
        }

        private static MemoryStream CloneStream(Stream source)
        {
            long originalPosition = 0;
            if (source.CanSeek)
            {
                originalPosition = source.Position;
                source.Position = 0;
            }

            try
            {
                var clone = new MemoryStream();
                source.CopyTo(clone);
                clone.Position = 0;
                return clone;
            }
            finally
            {
                if (source.CanSeek)
                {
                    source.Position = originalPosition;
                }
            }
        }
    }
}
