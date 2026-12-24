using System.Collections.Generic;

namespace LMReplacer
{
    public sealed class PromptHubImportedToolReview
    {
        public string Name { get; set; }
        public ToolItem RemoteDefinition { get; set; }
        public ToolItem ExistingLocalTool { get; set; }
        public bool IsBuiltInCapability { get; set; }
        public string BuiltInCapabilityDescription { get; set; }

        public bool HasRemoteDefinition => RemoteDefinition != null;
        public bool HasExistingLocalTool => ExistingLocalTool != null;
        public bool CanApproveDefinition
        {
            get
            {
                if (IsBuiltInCapability)
                {
                    return true;
                }

                ToolItem effectiveDefinition =
                    ExistingLocalTool ?? RemoteDefinition;
                return effectiveDefinition != null &&
                    ToolDefinitionValidator
                        .ValidateDefinition(effectiveDefinition)
                        .IsValid;
            }
        }

        public bool CanActivateRemoteDefinition =>
            HasRemoteDefinition &&
            !HasExistingLocalTool &&
            !IsBuiltInCapability &&
            ToolDefinitionValidator
                .ValidateDefinition(RemoteDefinition)
                .IsValid;
    }

    public sealed class PromptHubImportPreparation
    {
        public PromptItem ImportedPrompt { get; set; }
        public PromptItem ExistingPrompt { get; set; }
        public string SourceHubUrl { get; set; }
        public string SourceCreatorId { get; set; }
        public string SourcePromptId { get; set; }
        public List<PromptHubImportedToolReview> ToolReviews { get; set; } =
            new List<PromptHubImportedToolReview>();
    }

    public sealed class PromptHubImportDecision
    {
        public bool Confirmed { get; set; }
        public List<string> ApprovedToolNames { get; set; } = new List<string>();
        public List<string> ActivatedImportedToolNames { get; set; } = new List<string>();
    }

    public sealed class PromptHubImportApplyResult
    {
        public bool Applied { get; set; }
        public List<PromptItem> Prompts { get; set; } = new List<PromptItem>();
        public List<ToolItem> Tools { get; set; } = new List<ToolItem>();
    }
}
