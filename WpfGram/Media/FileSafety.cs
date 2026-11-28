using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace WpfGram.Media
{
    /// <summary>
    /// Checks before showing or opening a received file. Pure (no WPF or TDLib types), unit tested.
    /// </summary>
    public static class FileSafety
    {
        // Files Windows runs (or that run something) when opened with the shell.
        private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".com", ".scr", ".pif", ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".ps1xml", ".psc1",
            ".vbs", ".vbe", ".vb", ".js", ".jse", ".wsf", ".wsh", ".ws", ".hta", ".msi", ".msp", ".mst",
            ".lnk", ".url", ".scf", ".reg", ".cpl", ".msc", ".inf", ".jar", ".dll", ".sys", ".ocx",
            ".application", ".appref-ms", ".gadget", ".chm", ".appx", ".appxbundle", ".msix", ".msixbundle",
            ".settingcontent-ms", ".library-ms", ".search-ms", ".diagcab", ".xll", ".iso", ".img", ".vhd", ".vhdx",
        };

        // Bidirectional overrides/isolates and marks: "invoice‮fdp.exe" displays as "invoiceexe.pdf".
        private static bool IsBidiControl(char c) =>
            c is '‎' or '‏' or '؜' || (c >= '‪' && c <= '‮') || (c >= '⁦' && c <= '⁩');

        private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        /// <summary>
        /// True if opening the file may run code. Uses the extension Windows will actually use: trailing
        /// dots and spaces are ignored by Windows, and bidi control characters are removed first.
        /// </summary>
        public static bool IsDangerous(string? fileNameOrPath)
        {
            if (string.IsNullOrWhiteSpace(fileNameOrPath))
                return false;
            string name = RemoveBidi(fileNameOrPath).TrimEnd(' ', '.');
            int slash = name.LastIndexOfAny(new[] { '\\', '/' });
            if (slash >= 0)
                name = name[(slash + 1)..];
            // Alternate data streams: "file.txt:evil.exe".
            int colon = name.IndexOf(':');
            if (colon >= 0 && (IsDangerous(name[(colon + 1)..]) || IsDangerous(name[..colon])))
                return true;
            return DangerousExtensions.Contains(Path.GetExtension(name));
        }

        /// <summary>
        /// A file name that is safe to show and to use as one path component: no bidi tricks, control
        /// characters, path separators or characters Windows rejects; no trailing dots or spaces; not a
        /// reserved device name; at most <paramref name="maxLength"/> characters (the extension is kept).
        /// </summary>
        public static string SanitizeFileName(string? name, string fallback = "file", int maxLength = 200)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name?.Length ?? 0);
            foreach (char c in name ?? string.Empty)
            {
                if (IsBidiControl(c) || char.IsControl(c))
                    continue;
                sb.Append(Array.IndexOf(invalid, c) >= 0 || c is '/' or '\\' or ':' ? '_' : c);
            }

            string result = sb.ToString().Trim().TrimEnd('.', ' ');
            if (result.Length == 0 || result.All(c => c == '.' || c == '_'))
                result = fallback;

            string stem = Path.GetFileNameWithoutExtension(result);
            if (ReservedNames.Contains(stem))
                result = "_" + result;

            if (result.Length > maxLength)
            {
                string ext = Path.GetExtension(result);
                if (ext.Length > 20)
                    ext = string.Empty;
                result = result[..(maxLength - ext.Length)].TrimEnd('.', ' ') + ext;
            }
            return result;
        }

        private static string RemoveBidi(string s) => s.Any(IsBidiControl) ? new string(s.Where(c => !IsBidiControl(c)).ToArray()) : s;
    }
}
