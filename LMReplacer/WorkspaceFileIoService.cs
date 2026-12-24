using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    public static class WorkspaceFileIoService
    {
        private const int MaxFileBytes = 1_000_000;
        private const string WorkspaceFolderName = "ai_workspace";
        private const string TrashFolderName = "휴지통";
        private static readonly Encoding FileEncoding = new UTF8Encoding(false);

        private static readonly HashSet<string> AllowedExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".txt", ".csv" };

        public static string Execute(string requestJson)
        {
            try
            {
                var request = JObject.Parse(string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson);
                string operation = NormalizeOperation((string)(request["operation"] ?? request["action"]));
                if (string.IsNullOrEmpty(operation))
                {
                    throw new ArgumentException("operation is required.");
                }

                Directory.CreateDirectory(WorkspaceRoot);

                switch (operation)
                {
                    case "read":
                        return ReadFile(request);
                    case "create":
                    case "overwrite":
                    case "write":
                    case "update":
                        return WriteFile(request, operation);
                    case "append":
                        return AppendFile(request);
                    case "delete":
                        return MoveToTrash(request);
                    case "list":
                        return ListDirectory(request);
                    default:
                        throw new ArgumentException("Unsupported operation: " + operation);
                }
            }
            catch (Exception ex)
            {
                return JsonConvert.SerializeObject(new
                {
                    ok = false,
                    error = ex.Message
                });
            }
        }

        private static string WorkspaceRoot =>
            Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, WorkspaceFolderName));

        private static string ReadFile(JObject request)
        {
            var target = ResolveFilePath(request, requirePath: true);
            if (!File.Exists(target.FullPath))
            {
                throw new FileNotFoundException("File not found: " + target.RelativePath);
            }

            var info = new FileInfo(target.FullPath);
            if (info.Length > MaxFileBytes)
            {
                throw new InvalidOperationException($"File exceeds read limit ({MaxFileBytes} bytes): {target.RelativePath}");
            }

            string content = File.ReadAllText(target.FullPath, FileEncoding);
            return Success(new
            {
                operation = "read",
                path = target.RelativePath,
                extension = target.Extension,
                bytes = info.Length,
                content
            });
        }

        private static string WriteFile(JObject request, string operation)
        {
            var target = ResolveFilePath(request, requirePath: true);
            string content = GetContent(request);
            int contentBytes = GetUtf8ByteCount(content);
            EnsureWithinFileLimit(contentBytes, target.RelativePath);

            if (operation == "create" && File.Exists(target.FullPath))
            {
                throw new IOException("File already exists: " + target.RelativePath);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target.FullPath));
            File.WriteAllText(target.FullPath, content, FileEncoding);

            return Success(new
            {
                operation = operation == "create" ? "create" : "write",
                path = target.RelativePath,
                extension = target.Extension,
                chars = content.Length,
                bytes = contentBytes
            });
        }

        private static string AppendFile(JObject request)
        {
            var target = ResolveFilePath(request, requirePath: true);
            string content = GetContent(request);
            bool prependNewline = request["prepend_newline"]?.Type == JTokenType.Boolean &&
                                  request["prepend_newline"].Value<bool>();

            Directory.CreateDirectory(Path.GetDirectoryName(target.FullPath));

            string appendContent = content;
            if (prependNewline && File.Exists(target.FullPath) && new FileInfo(target.FullPath).Length > 0)
            {
                appendContent = Environment.NewLine + appendContent;
            }

            long existingBytes = File.Exists(target.FullPath) ? new FileInfo(target.FullPath).Length : 0;
            int appendBytes = GetUtf8ByteCount(appendContent);
            EnsureWithinFileLimit(existingBytes + appendBytes, target.RelativePath);

            File.AppendAllText(target.FullPath, appendContent, FileEncoding);

            return Success(new
            {
                operation = "append",
                path = target.RelativePath,
                extension = target.Extension,
                chars = content.Length,
                bytes = appendBytes
            });
        }

        private static string MoveToTrash(JObject request)
        {
            var target = ResolveFilePath(request, requirePath: true);
            if (!File.Exists(target.FullPath))
            {
                throw new FileNotFoundException("File not found: " + target.RelativePath);
            }

            string trashRoot = Path.Combine(WorkspaceRoot, TrashFolderName);
            Directory.CreateDirectory(trashRoot);

            string flattenedName = target.RelativePath
                .Replace(Path.DirectorySeparatorChar, '_')
                .Replace(Path.AltDirectorySeparatorChar, '_');
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            string trashName = Path.GetFileNameWithoutExtension(flattenedName) + "_" + timestamp + target.Extension;
            string trashPath = Path.Combine(trashRoot, trashName);

            File.Move(target.FullPath, trashPath);

            return Success(new
            {
                operation = "delete",
                path = target.RelativePath,
                moved_to = Path.Combine(TrashFolderName, trashName)
            });
        }

        private static string ListDirectory(JObject request)
        {
            var target = ResolveDirectoryPath(request);
            Directory.CreateDirectory(target.FullPath);

            var directories = Directory.GetDirectories(target.FullPath)
                .Select(Path.GetFileName)
                .Where(name => !string.Equals(name, TrashFolderName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var files = Directory.GetFiles(target.FullPath)
                .Select(path => new FileInfo(path))
                .Where(info => AllowedExtensions.Contains(info.Extension))
                .OrderBy(info => info.Name, StringComparer.OrdinalIgnoreCase)
                .Select(info => new
                {
                    name = info.Name,
                    extension = info.Extension,
                    bytes = info.Length,
                    modified_at = info.LastWriteTime.ToString("o")
                })
                .ToList();

            return Success(new
            {
                operation = "list",
                path = target.RelativePath,
                directories,
                files
            });
        }

        private static WorkspacePath ResolveFilePath(JObject request, bool requirePath)
        {
            string relativePath = BuildRelativePath(request);
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                if (requirePath) throw new ArgumentException("path or filename is required.");
                relativePath = "";
            }

            relativePath = WorkspacePathPolicy.NormalizeRelativePath(relativePath);
            string extension = Path.GetExtension(relativePath);
            if (!AllowedExtensions.Contains(extension))
            {
                throw new ArgumentException("Only .txt and .csv files are allowed.");
            }

            string fullPath = WorkspacePathPolicy.EnsureInsideWorkspace(WorkspaceRoot, relativePath);
            WorkspacePathPolicy.EnsureNoReparsePointInPath(WorkspaceRoot, fullPath);
            return new WorkspacePath(fullPath, relativePath, extension);
        }

        private static WorkspacePath ResolveDirectoryPath(JObject request)
        {
            string relativePath = (string)(request["path"] ?? request["folder"] ?? "");
            relativePath = WorkspacePathPolicy.NormalizeRelativePath(relativePath);
            string fullPath = WorkspacePathPolicy.EnsureInsideWorkspace(WorkspaceRoot, relativePath);
            WorkspacePathPolicy.EnsureNoReparsePointInPath(WorkspaceRoot, fullPath);
            return new WorkspacePath(fullPath, relativePath, "");
        }

        private static string BuildRelativePath(JObject request)
        {
            string path = (string)request["path"];
            if (!string.IsNullOrWhiteSpace(path))
            {
                return path;
            }

            string folder = (string)request["folder"];
            string filename = (string)(request["filename"] ?? request["file_name"]);
            return string.IsNullOrWhiteSpace(folder) ? filename : Path.Combine(folder, filename ?? "");
        }

        private static string GetContent(JObject request)
        {
            return (string)(request["content"] ?? request["text"] ?? "");
        }

        private static int GetUtf8ByteCount(string content)
        {
            return FileEncoding.GetByteCount(content ?? "");
        }

        private static void EnsureWithinFileLimit(long byteCount, string relativePath)
        {
            if (byteCount > MaxFileBytes)
            {
                throw new InvalidOperationException($"File exceeds size limit ({MaxFileBytes} bytes): {relativePath}");
            }
        }

        private static string NormalizeOperation(string operation)
        {
            switch ((operation ?? "").Trim().ToLowerInvariant())
            {
                case "read":
                case "get":
                    return "read";
                case "create":
                case "new":
                    return "create";
                case "write":
                case "overwrite":
                case "replace":
                case "update":
                    return "write";
                case "append":
                case "add":
                    return "append";
                case "delete":
                case "remove":
                case "trash":
                    return "delete";
                case "list":
                case "ls":
                    return "list";
                default:
                    return operation;
            }
        }

        private static string Success(object payload)
        {
            JObject obj = JObject.FromObject(payload);
            obj.AddFirst(new JProperty("ok", true));
            return obj.ToString(Formatting.None);
        }

        private sealed class WorkspacePath
        {
            public WorkspacePath(string fullPath, string relativePath, string extension)
            {
                FullPath = fullPath;
                RelativePath = relativePath;
                Extension = extension;
            }

            public string FullPath { get; }
            public string RelativePath { get; }
            public string Extension { get; }
        }
    }
}
