using System;

using Microsoft.Win32;

namespace WpfGram.Shell
{
    /// <summary>"Start with Windows": a value under HKCU\Software\Microsoft\Windows\CurrentVersion\Run (no admin rights needed).</summary>
    public static class AutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        private static string ExePath =>
            Environment.ProcessPath ?? throw new InvalidOperationException("The executable path is unknown.");

        public static bool IsEnabled()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(AutoStartCommand.ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }

        /// <exception cref="UnauthorizedAccessException">Policy blocks writing the Run key.</exception>
        /// <exception cref="System.Security.SecurityException">Same.</exception>
        public static void SetEnabled(bool enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
                key.SetValue(AutoStartCommand.ValueName, AutoStartCommand.Build(ExePath), RegistryValueKind.String);
            else
                key.DeleteValue(AutoStartCommand.ValueName, throwOnMissingValue: false);
        }

        /// <summary>After the app was moved or updated to another folder, points an existing entry at this exe.</summary>
        public static void RepairPath()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (key?.GetValue(AutoStartCommand.ValueName) is string stored && !AutoStartCommand.Matches(stored, ExePath))
                    key.SetValue(AutoStartCommand.ValueName, AutoStartCommand.Build(ExePath), RegistryValueKind.String);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is InvalidOperationException)
            {
                System.Diagnostics.Debug.WriteLine($"[AutoStart.RepairPath] {ex.Message}");
            }
        }
    }
}
