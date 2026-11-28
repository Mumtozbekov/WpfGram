using System;
using System.Threading;
using System.Threading.Tasks;

using WpfGram.TgHandlers;

using Td = Telegram.Td;
using TdApi = Telegram.Td.Api;

namespace WpfGram.Extensions
{
    /// <summary>
    /// Thrown when TDLib answers a request with <see cref="TdApi.Error"/>.
    /// </summary>
    public class TdException : Exception
    {
        public int Code { get; }

        public TdException(int code, string message)
            : base(message)
        {
            Code = code;
        }

        public override string ToString() => $"TDLib error {Code}: {Message}";
    }

    public static class TdClientExtensions
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Sends <paramref name="fn"/> and waits for a result of type <typeparamref name="T"/>
        /// with the default 30 second timeout.
        /// </summary>
        public static Task<T> SendAsync<T>(this Td.Client client, TdApi.Function fn, CancellationToken cancellationToken = default)
            where T : TdApi.BaseObject
        {
            return client.SendAsync<T>(fn, DefaultTimeout, cancellationToken);
        }

        /// <summary>
        /// Sends <paramref name="fn"/> and waits for a result of type <typeparamref name="T"/>.
        /// </summary>
        /// <exception cref="TdException">TDLib returned an error.</exception>
        /// <exception cref="InvalidCastException">TDLib returned an object of another type.</exception>
        /// <exception cref="TimeoutException">No answer arrived within <paramref name="timeout"/>.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
        public static async Task<T> SendAsync<T>(this Td.Client client, TdApi.Function fn, TimeSpan timeout, CancellationToken cancellationToken = default)
            where T : TdApi.BaseObject
        {
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(fn);
            cancellationToken.ThrowIfCancellationRequested();

            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (timeout != Timeout.InfiniteTimeSpan)
                timeoutCts.CancelAfter(timeout);

            using var registration = timeoutCts.Token.Register(() =>
            {
                if (cancellationToken.IsCancellationRequested)
                    tcs.TrySetCanceled(cancellationToken);
                else
                    tcs.TrySetException(new TimeoutException($"TDLib did not answer {fn.GetType().Name} within {timeout.TotalSeconds:0.#} s."));
            });

            client.Send(fn, new CustomUpdateHandler(result =>
            {
                switch (result)
                {
                    case T value:
                        tcs.TrySetResult(value);
                        break;
                    case TdApi.Error error:
                        tcs.TrySetException(new TdException(error.Code, error.Message));
                        break;
                    default:
                        tcs.TrySetException(new InvalidCastException(
                            $"{fn.GetType().Name}: expected {typeof(T).Name}, got {result?.GetType().Name ?? "null"}."));
                        break;
                }
            }));

            return await tcs.Task.ConfigureAwait(false);
        }
    }
}
