using System;
using System.Collections.Generic;
using System.Linq;

namespace LMReplacer
{
    public sealed class SystemPromptPreset
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public override string ToString() => Name;
    }

    internal static class SystemPromptCatalog
    {
        internal static List<SystemPromptPreset> Save(IEnumerable<SystemPromptPreset> presets, Guid? id, string name, string content)
        {
            var result = (presets ?? Enumerable.Empty<SystemPromptPreset>()).ToList();
            Validate(result);
            int index = result.FindIndex(p => p.Id == id);
            if (id.HasValue && index < 0)
                throw new InvalidOperationException("수정할 시스템 프롬프트를 찾을 수 없습니다.");
            var updated = new SystemPromptPreset { Id = id ?? Guid.NewGuid(), Name = (name ?? string.Empty).Trim(), Content = content };
            if (index >= 0) result[index] = updated;
            else result.Add(updated);
            Validate(result);
            return result;
        }

        internal static List<SystemPromptPreset> Delete(IEnumerable<SystemPromptPreset> presets, Guid id, IEnumerable<PromptItem> prompts)
        {
            var linked = prompts.Where(p => p.SystemPromptId == id).Select(p => p.Title).ToList();
            if (linked.Count > 0)
                throw new InvalidOperationException("다음 작업에서 사용 중입니다. 다른 시스템 프롬프트로 변경 후 삭제해 주세요.\n" + string.Join(", ", linked));
            var result = presets.ToList();
            if (result.RemoveAll(p => p.Id == id) == 0)
                throw new InvalidOperationException("삭제할 시스템 프롬프트를 찾을 수 없습니다.");
            return result;
        }

        internal static void Validate(IEnumerable<SystemPromptPreset> presets)
        {
            var ids = new HashSet<Guid>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var preset in presets ?? Enumerable.Empty<SystemPromptPreset>())
            {
                if (preset == null || preset.Id == Guid.Empty || !ids.Add(preset.Id))
                    throw new ArgumentException("시스템 프롬프트 ID가 없거나 중복됩니다.");
                if (string.IsNullOrWhiteSpace(preset.Name) || !names.Add(preset.Name.Trim()))
                    throw new ArgumentException("시스템 프롬프트 이름이 없거나 중복됩니다.");
                if (string.IsNullOrWhiteSpace(preset.Content))
                    throw new ArgumentException("시스템 프롬프트 내용을 입력해 주세요.");
            }
        }

        internal static string Resolve(PromptItem prompt, ServerSettings settings)
        {
            if (prompt?.SystemPromptId != null)
            {
                var preset = settings?.SystemPrompts?.SingleOrDefault(p => p != null && p.Id == prompt.SystemPromptId.Value);
                if (preset == null || string.IsNullOrWhiteSpace(preset.Content))
                    throw new InvalidOperationException("연결된 시스템 프롬프트를 찾을 수 없습니다. 설정에서 다시 선택해 주세요.");
                return preset.Content;
            }
            return !string.IsNullOrWhiteSpace(prompt?.SystemPrompt)
                ? prompt.SystemPrompt : settings?.BaseSystemPrompt;
        }
    }
}
