using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;

namespace LMReplacer
{
    internal interface IMainPanelOcrCaptureHost
    {
        IEnumerable<MainPanelOverlayForm> GetOverlayFormsForOcrCapture();

        bool ShouldHideControlFormForOcrCapture(Rectangle captureBounds);

        void SetControlFormVisibleForOcrCapture(bool visible);

        void RestoreOverlayFormAfterOcrCapture(MainPanelOverlayForm overlayForm);

        void ReapplyWindowLayerAfterOcrCapture();
    }

    internal sealed class MainPanelOcrCaptureController
    {
        private const int FormVisibilityStabilizationDelayMilliseconds = 60;

        private readonly OcrProcessingService _ocrProcessingService;

        public MainPanelOcrCaptureController(OcrProcessingService ocrProcessingService)
        {
            _ocrProcessingService = ocrProcessingService ?? throw new ArgumentNullException(nameof(ocrProcessingService));
        }

        public async Task<string> CaptureAsync(
            Rectangle captureBounds,
            MainPanelOverlayForm highlightedOverlayForm,
            IMainPanelOcrCaptureHost host)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (captureBounds.Width <= 0 || captureBounds.Height <= 0) return string.Empty;

            bool controlFormHidden = false;
            List<MainPanelOverlayForm> hiddenOverlays = new List<MainPanelOverlayForm>();
            try
            {
                controlFormHidden = host.ShouldHideControlFormForOcrCapture(captureBounds);
                if (controlFormHidden)
                {
                    host.SetControlFormVisibleForOcrCapture(false);
                    await Task.Delay(FormVisibilityStabilizationDelayMilliseconds).ConfigureAwait(false);
                }

                foreach (MainPanelOverlayForm overlayForm in host.GetOverlayFormsForOcrCapture())
                {
                    if (overlayForm != null && !overlayForm.IsDisposed && overlayForm.Visible)
                    {
                        overlayForm.Hide();
                        hiddenOverlays.Add(overlayForm);
                    }
                }

                if (hiddenOverlays.Count > 0)
                {
                    await Task.Delay(FormVisibilityStabilizationDelayMilliseconds).ConfigureAwait(false);
                }

                Bitmap bitmap = new Bitmap(captureBounds.Width, captureBounds.Height);
                bool ownershipTransferred = false;
                try
                {
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    {
                        graphics.CopyFromScreen(captureBounds.Location, Point.Empty, captureBounds.Size);
                    }

                    ownershipTransferred = true;
                    return await _ocrProcessingService.ExtractTextAsync(bitmap).ConfigureAwait(false);
                }
                catch
                {
                    if (!ownershipTransferred) bitmap.Dispose();
                    throw;
                }
            }
            finally
            {
                foreach (MainPanelOverlayForm overlayForm in hiddenOverlays)
                {
                    host.RestoreOverlayFormAfterOcrCapture(overlayForm);
                }

                if (highlightedOverlayForm != null && !highlightedOverlayForm.IsDisposed)
                {
                    highlightedOverlayForm.FlashCaptureBorderInverted();
                }

                if (controlFormHidden) host.SetControlFormVisibleForOcrCapture(true);
                host.ReapplyWindowLayerAfterOcrCapture();
            }
        }
    }
}
