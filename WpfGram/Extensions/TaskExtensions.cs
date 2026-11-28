using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace WpfGram.Extensions
{
    public static class TaskExtensions
    {
        /// <summary>
        /// Starts a task without awaiting it (e.g. from a constructor or a TDLib callback) and logs
        /// any exception instead of losing it or crashing the app.
        /// </summary>
        public static async void Forget(this Task task,
            [CallerMemberName] string caller = "",
            [CallerFilePath] string file = "")
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[{Path.GetFileNameWithoutExtension(file)}.{caller}] Background task failed: {ex}");
            }
        }
    }
}
