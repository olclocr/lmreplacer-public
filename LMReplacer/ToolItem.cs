using System;
using Newtonsoft.Json;

namespace LMReplacer
{
    public class ToolItem
    {
        public ToolItem()
        {
            Id = Guid.NewGuid();
            IsActive = true;
        }

        [JsonProperty("id")]
        public Guid Id { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("parameters_json")]
        public string ParametersJson { get; set; }

        [JsonProperty("script_body")]
        public string ScriptBody { get; set; }

        [JsonProperty("is_active")]
        public bool IsActive { get; set; }

        [JsonProperty("import_source_hub_url", NullValueHandling = NullValueHandling.Ignore)]
        public string ImportSourceHubUrl { get; set; }

        [JsonProperty("import_source_creator_id", NullValueHandling = NullValueHandling.Ignore)]
        public string ImportSourceCreatorId { get; set; }

        [JsonProperty("import_source_prompt_id", NullValueHandling = NullValueHandling.Ignore)]
        public string ImportSourcePromptId { get; set; }

        [JsonProperty("imported_at_utc", NullValueHandling = NullValueHandling.Ignore)]
        public DateTime? ImportedAtUtc { get; set; }

        [JsonProperty("validation_error", NullValueHandling = NullValueHandling.Ignore)]
        public string ValidationError { get; set; }

        [JsonIgnore]
        public bool IsDefinitionValid =>
            string.IsNullOrWhiteSpace(ValidationError);
    }
}
