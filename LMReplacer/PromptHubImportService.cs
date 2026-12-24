using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    public sealed class PromptHubImportService
    {
        private readonly SettingsService _settingsService;

        public PromptHubImportService(SettingsService settingsService)
        {
            _settingsService = settingsService;
        }

        public async Task<PromptHubResult<PromptHubImportPreparation>> PrepareImportAsync(
            string hubUrl,
            string creatorId,
            string promptId,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var hub = new ManagementHubClient(hubUrl);
            PromptHubResult<JObject> hubItem = await hub.FetchPromptByIdAsync(
                creatorId,
                promptId,
                cancellationToken).ConfigureAwait(false);
            if (!hubItem.Success)
            {
                return PromptHubResults.CopyFailure<PromptHubImportPreparation>(hubItem);
            }

            List<PromptItem> prompts;
            List<ToolItem> tools;
            try
            {
                prompts = _settingsService.LoadPrompts();
                tools = _settingsService.LoadTools();
            }
            catch (Exception ex)
            {
                return PromptHubResults.Failure<PromptHubImportPreparation>(
                    PromptHubFailureKind.Unexpected,
                    "Unable to load local prompt data before import: " + ex.Message,
                    null,
                    ex);
            }

            try
            {
                PromptHubImportPreparation preparation = BuildPreparation(
                    hubItem.Value,
                    hubUrl,
                    creatorId,
                    promptId,
                    prompts,
                    tools);
                if (preparation?.ImportedPrompt == null)
                {
                    return PromptHubResults.Failure<PromptHubImportPreparation>(
                        PromptHubFailureKind.InvalidPayload,
                        "Prompt Hub response did not contain an importable prompt.");
                }

                return PromptHubResults.Success(preparation);
            }
            catch (Exception ex)
            {
                return PromptHubResults.Failure<PromptHubImportPreparation>(
                    PromptHubFailureKind.InvalidPayload,
                    "Prompt Hub response could not be prepared for import: " + ex.Message,
                    null,
                    ex);
            }
        }

        public PromptHubImportApplyResult ApplyImport(
            PromptHubImportPreparation preparation,
            bool overwriteExisting,
            PromptHubImportDecision decision)
        {
            var currentPrompts = _settingsService.LoadPrompts().ToList();
            var currentTools = _settingsService.LoadTools().ToList();
            PromptHubImportApplyResult result = BuildImportState(
                preparation,
                overwriteExisting,
                decision,
                currentPrompts,
                currentTools);
            if (!result.Applied)
            {
                return result;
            }

            _settingsService.SaveTools(result.Tools);
            _settingsService.SavePrompts(result.Prompts);
            return result;
        }

        internal static PromptHubImportPreparation BuildPreparation(
            JObject hubItem,
            string hubUrl,
            string creatorId,
            string promptId,
            IEnumerable<PromptItem> allPrompts,
            IEnumerable<ToolItem> localTools)
        {
            return PromptHubImportPayloadParser.BuildPreparation(
                hubItem,
                hubUrl,
                creatorId,
                promptId,
                allPrompts,
                localTools);
        }

        internal static PromptHubImportApplyResult BuildImportState(
            PromptHubImportPreparation preparation,
            bool overwriteExisting,
            PromptHubImportDecision decision,
            IEnumerable<PromptItem> currentPrompts,
            IEnumerable<ToolItem> currentTools)
        {
            return PromptHubImportPolicy.BuildImportState(
                preparation,
                overwriteExisting,
                decision,
                currentPrompts,
                currentTools);
        }
    }
}
