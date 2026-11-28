using System.Threading;
using System.Threading.Tasks;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// Sends TDLib requests. Injected instead of using the static <c>TgClientHelper.TgClient</c>.
    /// </summary>
    public interface ITelegramClient
    {
        /// <summary>
        /// Sends <paramref name="fn"/> and waits for a <typeparamref name="T"/> result (30 s timeout).
        /// </summary>
        /// <exception cref="WpfGram.Extensions.TdException">TDLib returned an error.</exception>
        /// <exception cref="System.TimeoutException">No answer in time.</exception>
        Task<T> SendAsync<T>(TdApi.Function fn, CancellationToken ct = default) where T : TdApi.BaseObject;

        /// <summary>
        /// Runs one of the few TDLib functions that work synchronously (e.g. ParseTextEntities) and
        /// returns its result, which is <see cref="TdApi.Error"/> on failure. Does not need a client.
        /// </summary>
        TdApi.BaseObject Execute(TdApi.Function fn);
    }
}
