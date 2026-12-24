
namespace LMReplacer
{
    internal sealed class MainPanelPromptSelectionItem
    {
        public MainPanelPromptSelectionItem(string id, string label, PromptItem prompt)
        {
            Id = string.IsNullOrWhiteSpace(id) ? string.Empty : id;
            Label = string.IsNullOrWhiteSpace(label) ? string.Empty : label;
            Prompt = prompt;
        }

        public string Id { get; private set; }
        public string Label { get; private set; }
        public PromptItem Prompt { get; private set; }

        public override string ToString()
        {
            return Label;
        }
    }
}
