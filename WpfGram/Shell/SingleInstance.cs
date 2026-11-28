using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WpfGram.Shell
{
    /// <summary>
    /// Makes sure only one WpfGram process per Windows user runs, so two processes never open the same
    /// TDLib database. The first process owns a named mutex and listens on a named pipe; a second one
    /// sends it <see cref="ShowCommand"/> over the pipe and exits.
    /// </summary>
    public sealed class SingleInstance : IDisposable
    {
        /// <summary>Asks the running instance to show and activate its window.</summary>
        public const string ShowCommand = "show";

        private readonly Mutex _mutex;
        private readonly CancellationTokenSource _cts = new();
        private bool _disposed;

        private SingleInstance(Mutex mutex) => _mutex = mutex;

        /// <summary>WpfGram-{user SID}: the same for every session of one user, different between users.</summary>
        public static string Key { get; } = "WpfGram-" + (WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);

        // Global\: also covers the same user signed in twice (RDP and console), who would share the database.
        private static string MutexName => @"Global\" + Key;

        private static string PipeName => Key;

        /// <summary>Takes the mutex, or returns null when another instance holds it.</summary>
        public static SingleInstance? TryAcquire()
        {
            var mutex = new Mutex(false, MutexName);
            bool owned;
            try
            {
                owned = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                owned = true; // the previous owner crashed; the mutex is ours now
            }

            if (owned)
                return new SingleInstance(mutex);

            mutex.Dispose();
            return null;
        }

        /// <summary>
        /// Sends <paramref name="command"/> to the running instance. Lets it take the foreground first,
        /// since Windows only lets the process the user just started bring a window to the front.
        /// </summary>
        public static bool SignalRunningInstance(string command, TimeSpan timeout)
        {
            AllowSetForegroundWindow(AsfwAny);
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect((int)timeout.TotalMilliseconds);
                var bytes = Encoding.UTF8.GetBytes(command + "\n");
                client.Write(bytes, 0, bytes.Length);
                client.Flush();
                return true;
            }
            catch (Exception ex) when (ex is TimeoutException || ex is IOException || ex is UnauthorizedAccessException)
            {
                // The first instance is still starting (no pipe yet) or is shutting down.
                Debug.WriteLine($"[SingleInstance] Could not reach the running instance: {ex.Message}");
                return false;
            }
        }

        /// <summary>Starts listening for commands from later instances. <paramref name="onCommand"/> runs on a pool thread.</summary>
        public void StartListening(Action<string> onCommand)
        {
            ArgumentNullException.ThrowIfNull(onCommand);
            _ = Task.Run(() => ListenAsync(onCommand, _cts.Token));
        }

        private static async Task ListenAsync(Action<string> onCommand, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // CurrentUserOnly: only processes of this user can connect.
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                    using var reader = new StreamReader(server, Encoding.UTF8);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(2)); // a client that never writes must not block the pipe
                    string? line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(line))
                        onCommand(line.Trim());
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is OperationCanceledException || ex is UnauthorizedAccessException)
                {
                    Debug.WriteLine($"[SingleInstance] Pipe: {ex.Message}");
                    await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _cts.Cancel();
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Released on another thread already, or never owned; disposing the handle is enough.
            }
            _mutex.Dispose();
            _cts.Dispose();
        }

        private const int AsfwAny = -1;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);
    }
}
