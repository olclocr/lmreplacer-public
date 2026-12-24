using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LMReplacer
{
    // Shared local renderer: model output never becomes active HTML or script.
    internal sealed class MarkdownTextRenderer : IDisposable
    {
        private readonly Font _entryBodyFont;
        private readonly Font _entryBoldFont;
        private readonly Font _entryItalicFont;
        private readonly Font _entryCodeFont;
        private readonly Font _entryHeadingFont;
        private static readonly Regex DisplayMath = new Regex(
            @"(?<code>(?m:^[ \t]*```[^\r\n]*(?:\r?\n|$))[\s\S]*?(?m:^[ \t]*```[^\r\n]*(?:\r?\n|$)|\z))|(?<code>`[^`\r\n]*`)|(?<math>(?<!\\)\$\$[\s\S]*?(?<!\\)\$\$|(?<!\\)\\\[[\s\S]*?(?<!\\)\\\])");
        private static readonly Regex InlineMarkdown = new Regex(
            @"(?<code>`[^`\r\n]+`)|(?<math>(?<![\\$])\$(?![$\s])(?:\\\$|[^$\r\n])+?(?<![\\\s])\$(?![$\d])|(?<!\\)\\\([^\r\n]*?\\\))|(\*\*[^*]+\*\*)|(__[^_]+__)|(\*[^*]+\*)|(_[^_]+_)");

        private MarkdownTextRenderer(Font font)
        {
            _entryBodyFont = new Font(font, FontStyle.Regular);
            _entryBoldFont = new Font(font, FontStyle.Bold);
            _entryItalicFont = new Font(font, FontStyle.Italic);
            _entryCodeFont = new Font(FontFamily.GenericMonospace, font.Size);
            _entryHeadingFont = new Font(font.FontFamily, font.Size + 1.5f, FontStyle.Bold);
        }

        internal static void RenderInto(RichTextBox target, string content)
        {
            target.Clear();
            target.SelectionAlignment = HorizontalAlignment.Left;
            using (var renderer = new MarkdownTextRenderer(target.Font))
            {
                renderer.Render(target, content);
            }
            target.Select(0, 0);
        }

        private void Render(RichTextBox target, string content)
        {
            string text = content ?? string.Empty;
            int start = 0;
            foreach (Match match in DisplayMath.Matches(text))
            {
                if (!match.Groups["math"].Success) continue;
                RenderMarkdownBlock(target, text.Substring(start, match.Index - start));
                AppendMath(target, match.Value, _entryBodyFont, Color.FromArgb(30, 30, 30), true);
                start = match.Index + match.Length;
            }
            RenderMarkdownBlock(target, text.Substring(start));
        }

        private void RenderMarkdownBlock(RichTextBox target, string content)
        {
            string text = (content ?? string.Empty);
            string[] lines = Regex.Split(text, "\r\n|\n|\r");
            bool inCodeBlock = false;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    inCodeBlock = !inCodeBlock;
                    continue;
                }

                if (inCodeBlock)
                {
                    AppendStyledText(target, line, _entryCodeFont, Color.FromArgb(55, 65, 81));
                }
                else
                {
                    RenderMarkdownLine(target, line);
                }

                if (i < lines.Length - 1)
                {
                    AppendStyledText(target, Environment.NewLine, _entryBodyFont, Color.FromArgb(30, 30, 30));
                }
            }
        }

        private void RenderMarkdownLine(RichTextBox target, string line)
        {
            Match heading = Regex.Match(line, @"^\s{0,3}(#{1,6})\s+(.+)$");
            if (heading.Success)
            {
                AppendInlineMarkdown(target, heading.Groups[2].Value, _entryHeadingFont, Color.FromArgb(20, 45, 75));
                return;
            }

            if (Regex.IsMatch(line, @"^\s{0,3}---+\s*$"))
            {
                AppendStyledText(target, new string('-', 32), _entryBodyFont, Color.Silver);
                return;
            }

            Match blockquote = Regex.Match(line, @"^\s{0,3}>\s?(.+)$");
            if (blockquote.Success)
            {
                AppendStyledText(target, "| ", _entryBoldFont, Color.Gray);
                AppendInlineMarkdown(target, blockquote.Groups[1].Value, _entryItalicFont, Color.DimGray);
                return;
            }

            Match bullet = Regex.Match(line, @"^(\s*)([-*+])\s+(.+)$");
            if (bullet.Success)
            {
                AppendStyledText(target, bullet.Groups[1].Value + "- ", _entryBodyFont, Color.FromArgb(30, 30, 30));
                AppendInlineMarkdown(target, bullet.Groups[3].Value, _entryBodyFont, Color.FromArgb(30, 30, 30));
                return;
            }

            Match numbered = Regex.Match(line, @"^(\s*)(\d+)\.\s+(.+)$");
            if (numbered.Success)
            {
                AppendStyledText(target, numbered.Groups[1].Value + numbered.Groups[2].Value + ". ", _entryBodyFont, Color.FromArgb(30, 30, 30));
                AppendInlineMarkdown(target, numbered.Groups[3].Value, _entryBodyFont, Color.FromArgb(30, 30, 30));
                return;
            }

            AppendInlineMarkdown(target, line, _entryBodyFont, Color.FromArgb(30, 30, 30));
        }

        private void AppendInlineMarkdown(RichTextBox target, string text, Font baseFont, Color color)
        {
            int index = 0;
            foreach (Match match in InlineMarkdown.Matches(text))
            {
                if (match.Index > index)
                {
                    AppendStyledText(target, text.Substring(index, match.Index - index), baseFont, color);
                }

                string value = match.Value;
                if (match.Groups["code"].Success)
                {
                    AppendStyledText(target, value.Substring(1, value.Length - 2), _entryCodeFont, Color.FromArgb(80, 70, 45));
                }
                else if (match.Groups["math"].Success)
                {
                    AppendMath(target, value, baseFont, color, false);
                }
                else if (value.StartsWith("**", StringComparison.Ordinal) || value.StartsWith("__", StringComparison.Ordinal))
                {
                    AppendInlineMarkdown(target, value.Substring(2, value.Length - 4), _entryBoldFont, color);
                }
                else
                {
                    AppendInlineMarkdown(target, value.Substring(1, value.Length - 2), _entryItalicFont, color);
                }

                index = match.Index + match.Length;
            }

            if (index < text.Length)
            {
                AppendStyledText(target, text.Substring(index), baseFont, color);
            }
        }

        private static void AppendMath(RichTextBox target, string source, Font font, Color color, bool display)
        {
            int delimiterLength = source.StartsWith("$$", StringComparison.Ordinal) || source.StartsWith("\\", StringComparison.Ordinal) ? 2 : 1;
            string latex = source.Substring(delimiterLength, source.Length - 2 * delimiterLength);
            if (display && target.TextLength > 0 && !target.Text.EndsWith("\n", StringComparison.Ordinal))
                AppendStyledText(target, Environment.NewLine, font, color);
            target.Select(target.TextLength, 0);
            if (display) target.SelectionAlignment = HorizontalAlignment.Center;
            if (!LatexMathRenderer.TryAppend(target, latex, font, color, display))
                AppendStyledText(target, source, font, Color.Firebrick);
            if (display)
            {
                AppendStyledText(target, Environment.NewLine, font, color);
                target.Select(target.TextLength, 0);
                target.SelectionAlignment = HorizontalAlignment.Left;
            }
        }

        private static void AppendStyledText(RichTextBox target, string text, Font font, Color color)
        {
            target.SelectionStart = target.TextLength;
            target.SelectionLength = 0;
            target.SelectionFont = font;
            target.SelectionColor = color;
            target.AppendText(text);
        }

        public void Dispose()
        {
            _entryBodyFont.Dispose();
            _entryBoldFont.Dispose();
            _entryItalicFont.Dispose();
            _entryCodeFont.Dispose();
            _entryHeadingFont.Dispose();
        }
    }
}
