using System;

namespace WpfGram.Shell
{
    /// <summary>The command line stored under HKCU\...\Run for "start with Windows".</summary>
    public static class AutoStartCommand
    {
        /// <summary>The Run value name.</summary>
        public const string ValueName = "WpfGram";

        /// <summary>Quoted exe path (it may contain spaces) followed by <see cref="LaunchOptions.MinimizedArgument"/>.</summary>
        public static string Build(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
                throw new ArgumentException("The executable path is empty.", nameof(exePath));
            if (exePath.Contains('"'))
                throw new ArgumentException("The executable path must not contain quotes.", nameof(exePath));
            return $"\"{exePath}\" {LaunchOptions.MinimizedArgument}";
        }

        /// <summary>
        /// Whether a stored command already starts <paramref name="exePath"/> minimized. False after the
        /// app was moved or reinstalled elsewhere, so the entry is rewritten instead of starting a stale path.
        /// </summary>
        public static bool Matches(string? stored, string exePath) =>
            stored != null && string.Equals(stored.Trim(), Build(exePath), StringComparison.OrdinalIgnoreCase);
    }
}
