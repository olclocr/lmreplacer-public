using System;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LMReplacer
{
    public static class WebHubBannerService
    {
        private const string BannerFileName = "webhub_banner.png";
        private const string AssetFolderName = "Assets";
        private const string CacheFolderName = "Cache";
        private static readonly HttpClient _client = new HttpClient();

        public static event EventHandler BannerUpdated;

        public static string GetBundledBannerPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, AssetFolderName, BannerFileName);
        }

        public static string GetCachedBannerPath()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "ReplacerLM", CacheFolderName, BannerFileName);
        }

        public static async Task RefreshBannerCacheAsync(string promptHubUrl)
        {
            if (string.IsNullOrWhiteSpace(promptHubUrl))
            {
                return;
            }

            string bannerUrl = promptHubUrl.TrimEnd('/') + "/static/banner.png";
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                using (var response = await _client.GetAsync(bannerUrl, cts.Token))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        LoggingService.AppendToLog("WebHub Banner Refresh", $"Banner request failed: {(int)response.StatusCode} {response.ReasonPhrase}");
                        return;
                    }

                    byte[] data = await response.Content.ReadAsByteArrayAsync();
                    ValidateImageBytes(data);
                    SaveBannerImage(data);
                    BannerUpdated?.Invoke(null, EventArgs.Empty);
                }
            }
            catch (OperationCanceledException)
            {
                LoggingService.AppendToLog("WebHub Banner Refresh", "Banner request timed out.");
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("WebHub Banner Refresh Error", ex.Message);
            }
        }

        internal static bool TryLoadImage(string bannerPath, Action<Image> presentImage)
        {
            if (string.IsNullOrEmpty(bannerPath) || !File.Exists(bannerPath))
            {
                return false;
            }

            try
            {
                using (var fs = new FileStream(bannerPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var image = Image.FromStream(fs))
                {
                    presentImage(new Bitmap(image));
                    return true;
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("WebHub Banner Load Error", $"{bannerPath}\n{ex.Message}");
                return false;
            }
        }

        private static void ValidateImageBytes(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                throw new InvalidDataException("Banner response was empty.");
            }

            using (var ms = new MemoryStream(data))
            using (var image = Image.FromStream(ms, true, true))
            using (var bitmap = new Bitmap(image))
            {
            }
        }

        private static void SaveBannerImage(byte[] data)
        {
            string bannerPath = GetCachedBannerPath();
            string bannerDirectory = Path.GetDirectoryName(bannerPath);
            if (string.IsNullOrEmpty(bannerDirectory))
            {
                throw new InvalidOperationException("Banner cache directory could not be determined.");
            }

            Directory.CreateDirectory(bannerDirectory);

            string tempPath = bannerPath + ".tmp";
            File.WriteAllBytes(tempPath, data);

            if (File.Exists(bannerPath))
            {
                File.Replace(tempPath, bannerPath, null, true);
            }
            else
            {
                File.Move(tempPath, bannerPath);
            }
        }
    }
}
