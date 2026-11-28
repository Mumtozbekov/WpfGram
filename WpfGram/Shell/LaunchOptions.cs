using System;

namespace WpfGram.Shell
{
    /// <summary>Command-line switches the app understands.</summary>
    public sealed record LaunchOptions(bool StartMinimized, bool ToastActivated)
    {
        /// <summary>Passed by the "start with Windows" registry entry: start in the tray, without a window.</summary>
        public const string MinimizedArgument = "--minimized";

        /// <summary>Added by Windows when it starts the app because a toast was clicked.</summary>
        public const string ToastActivatedArgument = "-ToastActivated";

        public static LaunchOptions Default { get; } = new(false, false);

        /// <summary>
        /// Whether to start without showing the window. A toast-activated start decides later, in the
        /// activation handler: a reply from the toast must not pop the window up.
        /// </summary>
        public bool StartHidden => StartMinimized || ToastActivated;

        public static LaunchOptions Parse(string[]? args)
        {
            bool minimized = false, toast = false;
            foreach (var arg in args ?? Array.Empty<string>())
            {
                if (string.Equals(arg, MinimizedArgument, StringComparison.OrdinalIgnoreCase))
                    minimized = true;
                else if (string.Equals(arg, ToastActivatedArgument, StringComparison.OrdinalIgnoreCase))
                    toast = true;
            }
            return new LaunchOptions(minimized, toast);
        }
    }
}
