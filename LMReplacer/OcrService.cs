using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Newtonsoft.Json;
using System.Linq;

namespace LMReplacer
{
    public class OcrService
    {
        private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        private OcrEngine _ocrEngine;
        private readonly ServerSettings _settings;
        private readonly HttpClient _apiClient;

        public OcrService(ServerSettings settings)
            : this(settings, _httpClient)
        {
        }

        internal OcrService(ServerSettings settings, HttpClient apiClient)
        {
            _settings = settings;
            // The shared/default or injected client stays owned by its caller.
            _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        }

        public async Task PreInitializeAsync()
        {
            if (string.IsNullOrWhiteSpace(_settings.OcrApiUrl))
            {
                await EnsureEngineAsync();
            }
        }

        private async Task EnsureEngineAsync()
        {
            if (_ocrEngine != null) return;
            await Task.CompletedTask;

            try
            {
                _ocrEngine = OcrEngine.TryCreateFromUserProfileLanguages();
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("OcrService", "Init Error: " + ex.Message);
            }

            if (_ocrEngine == null)
            {
                var lang = new Windows.Globalization.Language("en-US");
                if (OcrEngine.IsLanguageSupported(lang))
                {
                    _ocrEngine = OcrEngine.TryCreateFromLanguage(lang);
                }
            }

            if (_ocrEngine == null)
            {
                var koLang = new Windows.Globalization.Language("ko-KR");
                if (OcrEngine.IsLanguageSupported(koLang))
                {
                    _ocrEngine = OcrEngine.TryCreateFromLanguage(koLang);
                }
            }

            if (_ocrEngine == null)
            {
                foreach (var l in OcrEngine.AvailableRecognizerLanguages)
                {
                    _ocrEngine = OcrEngine.TryCreateFromLanguage(l);
                    if (_ocrEngine != null) break;
                }
            }
        }

        public async Task<string> RecognizeAsync(Bitmap bmp)
        {
            if (bmp == null)
            {
                throw new ArgumentNullException(nameof(bmp));
            }

            // If main OCR settings are missing, use native OCR
            bool hasApiSettings = !string.IsNullOrWhiteSpace(_settings.OcrApiUrl) &&
                                 !string.IsNullOrWhiteSpace(_settings.OcrModelName);

            if (!hasApiSettings)
            {
                return await GetNativeOcrResultAsync(bmp);
            }

            // Otherwise, use Multimodal API
            return await GetApiOcrResultAsync(bmp);
        }

        private async Task<string> GetApiOcrResultAsync(Bitmap bmp)
        {
            try
            {
                string base64Image;
                using (var ms = new MemoryStream())
                {
                    // Using PNG for better quality in multimodal models
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    byte[] byteImage = ms.ToArray();
                    base64Image = Convert.ToBase64String(byteImage);
                }

                var payload = OpenAiRequestBuilder.CreateOcr(_settings, base64Image);

                string jsonPayload = JsonConvert.SerializeObject(payload);
                using (var request = new HttpRequestMessage(HttpMethod.Post, _settings.OcrApiUrl))
                {
                    request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                    if (!string.IsNullOrWhiteSpace(_settings.OcrApiKey))
                    {
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.OcrApiKey.Trim());
                    }

                    using (var response = await _apiClient.SendAsync(request))
                    {
                        string responseBody = await response.Content.ReadAsStringAsync();

                        if (!response.IsSuccessStatusCode)
                        {
                            throw new OcrRequestException($"OCR API request failed (Status: {response.StatusCode}).{Environment.NewLine}{responseBody}");
                        }

                        dynamic result = JsonConvert.DeserializeObject(responseBody);
                        string ocrText = result.choices[0].message.content;
                        return ocrText?.Trim();
                    }
                }
            }
            catch (OcrException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new OcrRequestException("OCR API request failed.", ex);
            }
        }

        private async Task<string> GetNativeOcrResultAsync(Bitmap bmp)
        {
            await EnsureEngineAsync();
            if (_ocrEngine == null)
            {
                throw new OcrUnavailableException("Windows native OCR is not available on this system.");
            }

            int maxDimension = checked((int)OcrEngine.MaxImageDimension);
            using (var preparedBitmap = PrepareNativeOcrBitmap(bmp, maxDimension))
            {
                using (var stream = new MemoryStream())
                {
                    // Bitmap to Stream
                    preparedBitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Bmp);
                    stream.Position = 0;

                    // Stream to SoftwareBitmap
                    BitmapDecoder decoder;
                    try
                    {
                        decoder = await BitmapDecoder.CreateAsync(stream.AsRandomAccessStream());
                    }
                    catch (Exception ex)
                    {
                        throw new OcrImageProcessingException("Failed to decode the captured image for OCR.", ex);
                    }

                    using (var softwareBitmap = await decoder.GetSoftwareBitmapAsync())
                    {
                        var ocrResult = await _ocrEngine.RecognizeAsync(softwareBitmap);
                        return ocrResult.Text;
                    }
                }
            }
        }

        internal static Size GetNativeOcrTargetSize(int width, int height, int maxDimension)
        {
            return OcrImagePreparation.GetTargetSize(width, height, maxDimension);
        }

        internal static Bitmap PrepareNativeOcrBitmap(Bitmap source, int maxDimension)
        {
            return OcrImagePreparation.Prepare(source, maxDimension);
        }

    }
}
