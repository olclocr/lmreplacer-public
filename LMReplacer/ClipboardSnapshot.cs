using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace LMReplacer
{
    internal enum ClipboardRestoreResult
    {
        Restored,
        SkippedBecauseClipboardChanged
    }

    internal sealed class ClipboardOperationException : InvalidOperationException
    {
        public string UnavailableFormat { get; }

        public ClipboardOperationException(string message, string unavailableFormat)
            : base(message)
        {
            UnavailableFormat = unavailableFormat;
        }

        public ClipboardOperationException(string message)
            : base(message)
        {
        }

        public ClipboardOperationException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    internal sealed class ClipboardTextState
    {
        public ClipboardTextState(string text, uint sequenceNumber)
        {
            Text = text ?? string.Empty;
            SequenceNumber = sequenceNumber;
        }

        public string Text { get; private set; }
        public uint SequenceNumber { get; private set; }
    }

    internal sealed class ClipboardSnapshot : IDisposable
    {
        private readonly List<IDisposable> _ownedResources;
        private DataObject _dataObject;
        private bool _disposed;

        public ClipboardSnapshot(
            DataObject dataObject,
            IEnumerable<string> formats,
            uint sequenceNumber,
            IEnumerable<IDisposable> ownedResources)
        {
            _dataObject = dataObject;
            Formats = formats == null ? new string[0] : new List<string>(formats).ToArray();
            SequenceNumber = sequenceNumber;
            _ownedResources = ownedResources == null
                ? new List<IDisposable>()
                : new List<IDisposable>(ownedResources);
        }

        public bool IsEmpty
        {
            get { return _dataObject == null || Formats.Length == 0; }
        }

        public string[] Formats { get; private set; }
        public uint SequenceNumber { get; private set; }

        internal DataObject GetDataObject()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ClipboardSnapshot));
            }

            return _dataObject;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (int i = _ownedResources.Count - 1; i >= 0; i--)
            {
                try
                {
                    _ownedResources[i].Dispose();
                }
                catch (Exception ex)
                {
                    LoggingService.AppendToLog("Clipboard Snapshot Cleanup Error", ex.Message);
                }
            }

            _ownedResources.Clear();
            _dataObject = null;
        }
    }
}
