using System;
using System.Collections.Generic;

namespace LMReplacer
{
    internal sealed class PromptShareStateTransitionResult
    {
        public PromptShareStateTransitionResult(
            bool confirmationPageOpened,
            string confirmationPageError)
        {
            ConfirmationPageOpened = confirmationPageOpened;
            ConfirmationPageError = confirmationPageError ?? string.Empty;
        }

        public bool ConfirmationPageOpened { get; private set; }
        public string ConfirmationPageError { get; private set; }
    }

    internal sealed class PromptShareStateTransition
    {
        private readonly Action<List<PromptItem>> _persistPrompts;
        private readonly Action _refreshControls;
        private readonly Action<string> _openConfirmationPage;
        private readonly Action<string, string> _log;

        public PromptShareStateTransition(
            Action<List<PromptItem>> persistPrompts,
            Action refreshControls,
            Action<string> openConfirmationPage,
            Action<string, string> log)
        {
            _persistPrompts = persistPrompts ??
                throw new ArgumentNullException(nameof(persistPrompts));
            _refreshControls = refreshControls ??
                throw new ArgumentNullException(nameof(refreshControls));
            _openConfirmationPage = openConfirmationPage ??
                throw new ArgumentNullException(nameof(openConfirmationPage));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public PromptShareStateTransitionResult Commit(
            PromptItem prompt,
            List<PromptItem> prompts,
            bool isShared,
            string confirmationPageUrl)
        {
            if (prompt == null)
            {
                throw new ArgumentNullException(nameof(prompt));
            }

            if (prompts == null)
            {
                throw new ArgumentNullException(nameof(prompts));
            }

            prompt.IsShared = isShared;
            try
            {
                _persistPrompts(prompts);
            }
            finally
            {
                _refreshControls();
            }

            try
            {
                _openConfirmationPage(confirmationPageUrl);
                return new PromptShareStateTransitionResult(true, string.Empty);
            }
            catch (Exception ex)
            {
                _log("Prompt Share Confirmation Error", ex.Message);
                return new PromptShareStateTransitionResult(false, ex.Message);
            }
        }
    }
}
