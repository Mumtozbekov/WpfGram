using System;
using System.Threading;
using System.Threading.Tasks;

using WpfGram.Extensions;
using WpfGram.Helpers;

using Td = Telegram.Td;
using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// <see cref="ITelegramClient"/> over the single TDLib client created at startup.
    /// </summary>
    public sealed class TelegramClient : ITelegramClient
    {
        public Task<T> SendAsync<T>(TdApi.Function fn, CancellationToken ct = default) where T : TdApi.BaseObject
        {
            Td.Client client = TgClientHelper.TgClient
                ?? throw new InvalidOperationException("TDLib client has not been created yet.");
            return client.SendAsync<T>(fn, ct);
        }

        public TdApi.BaseObject Execute(TdApi.Function fn) => Td.Client.Execute(fn);
    }
}
