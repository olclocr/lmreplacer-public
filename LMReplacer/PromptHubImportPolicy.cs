using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace LMReplacer
{
    internal static class PromptHubImportPolicy
    {
        public static PromptHubImportApplyResult BuildImportState(
            PromptHubImportPreparation preparation,
            bool overwriteExisting,
            PromptHubImportDecision decision,
            IEnumerable<PromptItem> currentPrompts,
            IEnumerable<ToolItem> currentTools)
        {
            var allPrompts =
                (currentPrompts ?? Enumerable.Empty<PromptItem>()).ToList();
            var localTools =
                (currentTools ?? Enumerable.Empty<ToolItem>()).ToList();
            var noChange = new PromptHubImportApplyResult
            {
                Applied = false,
                Prompts = allPrompts,
                Tools = localTools
            };

            if (preparation?.ImportedPrompt == null ||
                decision?.Confirmed != true)
            {
                return noChange;
            }

            bool promptExists = allPrompts.Any(prompt =>
                prompt != null &&
                prompt.Id == preparation.ImportedPrompt.Id);
            if (promptExists && !overwriteExisting)
            {
                return noChange;
            }

            var reviews =
                preparation.ToolReviews ??
                new List<PromptHubImportedToolReview>();
            var approvableNames = new HashSet<string>(
                reviews
                    .Where(review =>
                        review != null &&
                        review.CanApproveDefinition &&
                        !string.IsNullOrWhiteSpace(review.Name))
                    .Select(review => review.Name.Trim()),
                StringComparer.OrdinalIgnoreCase);
            var approvedNames = new HashSet<string>(
                NormalizeNames(decision.ApprovedToolNames)
                    .Where(approvableNames.Contains),
                StringComparer.OrdinalIgnoreCase);
            var activatedNames = new HashSet<string>(
                NormalizeNames(decision.ActivatedImportedToolNames)
                    .Where(approvedNames.Contains),
                StringComparer.OrdinalIgnoreCase);

            foreach (PromptHubImportedToolReview review in reviews)
            {
                if (review?.RemoteDefinition == null ||
                    review.IsBuiltInCapability ||
                    localTools.Any(tool =>
                        tool != null &&
                        string.Equals(
                            tool.Name,
                            review.Name,
                            StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                ToolItem importedTool = CloneTool(review.RemoteDefinition);
                importedTool.IsActive =
                    review.CanActivateRemoteDefinition &&
                    activatedNames.Contains(review.Name);
                ToolDefinitionValidator.ApplyValidation(importedTool);
                localTools.Add(importedTool);
            }

            PromptItem importedPrompt = ClonePrompt(
                preparation.ImportedPrompt);
            importedPrompt.Tools = reviews
                .Where(review =>
                    review != null &&
                    approvedNames.Contains(review.Name))
                .Select(review => review.Name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            allPrompts = allPrompts
                .Where(prompt =>
                    prompt == null ||
                    prompt.Id != importedPrompt.Id)
                .ToList();
            allPrompts.Add(importedPrompt);
            return new PromptHubImportApplyResult
            {
                Applied = true,
                Prompts = allPrompts,
                Tools = localTools
            };
        }

        public static bool IsBuiltInCapability(string toolName)
        {
            return string.Equals(
                       toolName,
                       ToolScriptExecutor.CalculatorToolName,
                       StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(
                       toolName,
                       ToolScriptExecutor.WorkspaceFileToolName,
                       StringComparison.OrdinalIgnoreCase);
        }

        public static string GetBuiltInCapabilityDescription(
            string toolName)
        {
            if (string.Equals(
                toolName,
                ToolScriptExecutor.WorkspaceFileToolName,
                StringComparison.OrdinalIgnoreCase))
            {
                return
                    "로컬 ai_workspace 안의 .txt/.csv 파일 읽기, 쓰기, " +
                    "목록 조회 및 휴지통 이동";
            }

            if (string.Equals(
                toolName,
                ToolScriptExecutor.CalculatorToolName,
                StringComparison.OrdinalIgnoreCase))
            {
                return "제한된 산술식 계산";
            }

            return string.Empty;
        }

        private static IEnumerable<string> NormalizeNames(
            IEnumerable<string> names)
        {
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (string name in names ?? Enumerable.Empty<string>())
            {
                string trimmed = (name ?? string.Empty).Trim();
                if (trimmed.Length > 0 && seen.Add(trimmed))
                {
                    yield return trimmed;
                }
            }
        }

        private static PromptItem ClonePrompt(PromptItem prompt)
        {
            string json = JsonConvert.SerializeObject(prompt);
            return JsonConvert.DeserializeObject<PromptItem>(json);
        }

        private static ToolItem CloneTool(ToolItem tool)
        {
            return new ToolItem
            {
                Id = tool.Id,
                Name = tool.Name,
                Description = tool.Description,
                ParametersJson = tool.ParametersJson,
                ScriptBody = tool.ScriptBody,
                IsActive = tool.IsActive,
                ImportSourceHubUrl = tool.ImportSourceHubUrl,
                ImportSourceCreatorId = tool.ImportSourceCreatorId,
                ImportSourcePromptId = tool.ImportSourcePromptId,
                ImportedAtUtc = tool.ImportedAtUtc
            };
        }
    }
}
