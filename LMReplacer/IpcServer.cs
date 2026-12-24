using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;

namespace LMReplacer
{
    public class IpcServer : IDisposable
    {
        public const string ShowMainPanelMessage = "__show_main_panel__";
        public event Action<string> MessageReceived;
        private bool _isRunning;
        private const string PipeName = "LMReplacer_IPC_Pipe";

        public void Start()
        {
            if (_isRunning) return;
            _isRunning = true;
            Task.Run(ListenAsync);
        }

        private async Task ListenAsync()
        {
            while (_isRunning)
            {
                try
                {
                    using (var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                    {
                        await server.WaitForConnectionAsync();
                        
                        using (var reader = new StreamReader(server, Encoding.UTF8))
                        {
                            string message = await reader.ReadToEndAsync();
                            if (!string.IsNullOrEmpty(message))
                            {
                                MessageReceived?.Invoke(message);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Log error if needed, but keep running
                    LoggingService.AppendToLog("IpcServer Error", ex.Message);
                    await Task.Delay(1000); // Back off on error
                }
            }
        }

        public void Stop()
        {
            _isRunning = false;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
