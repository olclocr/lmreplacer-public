using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LMReplacer
{
    internal sealed class GuideDocument
    {
        internal string Html { get; set; }
        internal bool HasContent { get; set; }
    }

    internal static class GuideDocumentService
    {
        internal static GuideDocument Load()
        {
            StringBuilder sb = new StringBuilder();

            // 1. Load Prompt Guide
            string promptPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PromptGuide.md");
            if (File.Exists(promptPath))
            {
                sb.AppendLine(File.ReadAllText(promptPath, Encoding.UTF8));
                sb.AppendLine("\n---\n"); // Separator
            }

            // 2. Load Tool Guide
            string toolPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ToolGuide.md");
            if (File.Exists(toolPath))
            {
                sb.AppendLine(File.ReadAllText(toolPath, Encoding.UTF8));
            }

            if (sb.Length == 0)
            {
                return new GuideDocument
                {
                    Html = "<html><body style='background-color:#1e1e1e;color:white;font-family:sans-serif;'><h3>Guide files not found.</h3></body></html>",
                    HasContent = false
                };
            }

            string markdown = sb.ToString();
            string html = ConvertMarkdownToHtml(markdown);

            string styledHtml = $@"
                <html>
                <head>
                    <title>LM Replacer 통합 가이드</title>
                    <style>
                        body {{
                            background-color: #1e1e1e;
                            color: #e0e0e0;
                            font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif;
                            line-height: 1.6;
                            padding: 20px;
                            margin: 0;
                        }}
                        h1 {{ color: #4fc3f7; border-bottom: 2px solid #4fc3f7; padding-bottom: 10px; }}
                        h2 {{ color: #81c784; border-bottom: 1px solid #444; margin-top: 30px; }}
                        h3 {{ color: #ffb74d; }}
                        h4 {{ color: #ba68c8; font-style: italic; }}
                        code {{
                            background-color: #333;
                            padding: 2px 5px;
                            border-radius: 4px;
                            font-family: 'Consolas', monospace;
                            color: #ff8a65;
                        }}
                        pre {{
                            background-color: #252526;
                            padding: 15px;
                            border-radius: 8px;
                            border-left: 5px solid #4fc3f7;
                            overflow-x: auto;
                            font-family: 'Consolas', monospace;
                        }}
                        blockquote {{
                            border-left: 4px solid #666;
                            padding-left: 15px;
                            color: #aaa;
                            font-style: italic;
                            background: #2a2a2a;
                            padding: 10px 15px;
                            border-radius: 0 8px 8px 0;
                        }}
                        hr {{ border: 0; border-top: 2px solid #444; margin: 40px 0; }}
                        ul {{ padding-left: 20px; }}
                        li {{ margin-bottom: 8px; }}
                        .btn-close {{
                            position: fixed;
                            top: 10px;
                            right: 10px;
                            background: #f44336;
                            color: white;
                            border: none;
                            padding: 5px 15px;
                            cursor: pointer;
                            border-radius: 4px;
                            font-weight: bold;
                        }}
                    </style>
                </head>
                <body>
                    {html}
                </body>
                </html>";
            return new GuideDocument { Html = styledHtml, HasContent = true };
        }

        internal static string ConvertMarkdownToHtml(string md)
        {
            // Simple Markdown to HTML conversion
            string html = md;

            // Block code
            html = Regex.Replace(html, "```text\\r?\\n(.*?)\\r?\\n```", "<pre>$1</pre>", RegexOptions.Singleline);
            html = Regex.Replace(html, "```\\r?\\n(.*?)\\r?\\n```", "<pre>$1</pre>", RegexOptions.Singleline);

            // Headers
            html = Regex.Replace(html, "^# (.*)$", "<h1>$1</h1>", RegexOptions.Multiline);
            html = Regex.Replace(html, "^## (.*)$", "<h2>$1</h1>", RegexOptions.Multiline);
            html = Regex.Replace(html, "^### (.*)$", "<h3>$1</h3>", RegexOptions.Multiline);
            html = Regex.Replace(html, "^#### (.*)$", "<h4>$1</h4>", RegexOptions.Multiline);

            // Bold
            html = Regex.Replace(html, "\\*\\*(.*?)\\*\\*", "<b>$1</b>");

            // Horizontal Rule
            html = Regex.Replace(html, "^---$", "<hr/>", RegexOptions.Multiline);

            // Blockquote
            html = Regex.Replace(html, "^> (.*)$", "<blockquote>$1</blockquote>", RegexOptions.Multiline);

            // Inline code
            html = Regex.Replace(html, "`(.*?)`", "<code>$1</code>");

            // List items (simple)
            html = Regex.Replace(html, "^- (.*)$", "<li>$1</li>", RegexOptions.Multiline);
            html = Regex.Replace(html, "^\\* (.*)$", "<li>$1</li>", RegexOptions.Multiline);

            // Remaining newlines to <br/> (except inside tags already containing block level content)
            // This is a bit naive but works for simple guides
            html = html.Replace("\r\n", "\n").Replace("\n", "<br/>");

            // Cleanup: remove extra <br/> around headers and pre
            html = html.Replace("</h1><br/>", "</h1>");
            html = html.Replace("</h2><br/>", "</h2>");
            html = html.Replace("</h3><br/>", "</h3>");
            html = html.Replace("</h4><br/>", "</h4>");
            html = html.Replace("</pre><br/>", "</pre>");
            html = html.Replace("<hr/><br/>", "<hr/>");

            return html;
        }

    }
}
