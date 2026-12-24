using System;
using NAudio.Wave;

namespace LMReplacer
{
    public sealed class SttCaptureService : IDisposable
    {
        private readonly object _sync = new object();
        private WaveInEvent _waveIn;

        public event EventHandler<SttAudioChunkEventArgs> AudioChunkCaptured;
        public event EventHandler<SttCaptureStoppedEventArgs> CaptureStopped;

        public void Start(int sampleRate, int channels, int chunkMilliseconds)
        {
            lock (_sync)
            {
                StopInternal();

                _waveIn = new WaveInEvent
                {
                    DeviceNumber = 0,
                    BufferMilliseconds = Math.Max(20, chunkMilliseconds),
                    NumberOfBuffers = 3,
                    WaveFormat = new WaveFormat(sampleRate, 16, channels)
                };

                _waveIn.DataAvailable += waveIn_DataAvailable;
                _waveIn.RecordingStopped += waveIn_RecordingStopped;
                _waveIn.StartRecording();
            }
        }

        public void Stop()
        {
            lock (_sync)
            {
                StopInternal();
            }
        }

        private void StopInternal()
        {
            if (_waveIn == null)
            {
                return;
            }

            WaveInEvent waveIn = _waveIn;
            _waveIn = null;
            Exception stopException = null;

            try
            {
                waveIn.DataAvailable -= waveIn_DataAvailable;
                waveIn.RecordingStopped -= waveIn_RecordingStopped;
                waveIn.StopRecording();
            }
            catch (Exception ex)
            {
                stopException = ex;
            }
            finally
            {
                waveIn.Dispose();
            }

            if (stopException != null)
            {
                throw new InvalidOperationException("Unable to stop audio capture.", stopException);
            }
        }

        private void waveIn_DataAvailable(object sender, WaveInEventArgs e)
        {
            if (e.BytesRecorded <= 0)
            {
                return;
            }

            byte[] copy = new byte[e.BytesRecorded];
            Buffer.BlockCopy(e.Buffer, 0, copy, 0, e.BytesRecorded);
            AudioChunkCaptured?.Invoke(this, new SttAudioChunkEventArgs(copy, e.BytesRecorded));
        }

        private void waveIn_RecordingStopped(object sender, StoppedEventArgs e)
        {
            WaveInEvent waveIn = sender as WaveInEvent;
            if (waveIn == null)
            {
                return;
            }

            lock (_sync)
            {
                if (!ReferenceEquals(_waveIn, waveIn))
                {
                    return;
                }

                _waveIn = null;
                waveIn.DataAvailable -= waveIn_DataAvailable;
                waveIn.RecordingStopped -= waveIn_RecordingStopped;
            }

            waveIn.Dispose();
            CaptureStopped?.Invoke(this, new SttCaptureStoppedEventArgs(e.Exception));
        }

        public void Dispose()
        {
            Stop();
        }
    }

    public sealed class SttAudioChunkEventArgs : EventArgs
    {
        public SttAudioChunkEventArgs(byte[] buffer, int bytesRecorded)
        {
            Buffer = buffer;
            BytesRecorded = bytesRecorded;
        }

        public byte[] Buffer { get; }
        public int BytesRecorded { get; }
    }

    public sealed class SttCaptureStoppedEventArgs : EventArgs
    {
        public SttCaptureStoppedEventArgs(Exception exception)
        {
            Exception = exception;
        }

        public Exception Exception { get; }
    }
}
