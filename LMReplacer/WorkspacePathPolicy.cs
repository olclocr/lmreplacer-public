using System;
using System.IO;
using System.Linq;

namespace LMReplacer
{
    internal static class WorkspacePathPolicy
    {
        internal static string NormalizeRelativePath(string relativePath)
        {
            relativePath = (relativePath ?? "").Trim().Replace('/', Path.DirectorySeparatorChar);
            if (string.IsNullOrEmpty(relativePath))
            {
                return "";
            }

            if (Path.IsPathRooted(relativePath) || relativePath.Contains(":"))
            {
                throw new ArgumentException("Absolute paths and drive-qualified paths are not allowed.");
            }

            string[] segments = relativePath
                .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

            if (segments.Any(segment => segment == "." || segment == ".."))
            {
                throw new ArgumentException("Path traversal segments are not allowed.");
            }

            foreach (string segment in segments)
            {
                if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    throw new ArgumentException("Path contains invalid characters.");
                }
            }

            return string.Join(Path.DirectorySeparatorChar.ToString(), segments);
        }

        internal static string EnsureInsideWorkspace(string root, string relativePath)
        {
            string fullPath = Path.GetFullPath(Path.Combine(root, relativePath ?? ""));
            string rootWithSeparator = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            if (!fullPath.Equals(root, StringComparison.OrdinalIgnoreCase) &&
                !fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Path escapes ai_workspace.");
            }

            return fullPath;
        }

        internal static void EnsureNoReparsePointInPath(string root, string fullPath)
        {
            if (Directory.Exists(root) && HasReparsePoint(File.GetAttributes(root)))
            {
                throw new UnauthorizedAccessException("ai_workspace must not be a symbolic link or junction.");
            }

            string rootWithSeparator = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string relativePart = fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase)
                ? fullPath.Substring(rootWithSeparator.Length)
                : "";
            string current = root;
            foreach (string segment in relativePart.Split(new[] { Path.DirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                if (Directory.Exists(current) || File.Exists(current))
                {
                    if (HasReparsePoint(File.GetAttributes(current)))
                    {
                        throw new UnauthorizedAccessException("Symbolic links and junctions are not allowed inside ai_workspace.");
                    }

                    continue;
                }

                break;
            }
        }

        private static bool HasReparsePoint(FileAttributes attributes)
        {
            return (attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;
        }
    }
}
