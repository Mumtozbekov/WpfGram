using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using WpfGram.Helpers;
using WpfGram.Services.Telegram;

using Td = Telegram.Td;
using TdApi = Telegram.Td.Api;

namespace WpfGram.TgHandlers
{
    /// <summary>Receives every TDLib update (on the TDLib thread) and hands it to the <see cref="UpdateRouter"/>.</summary>
    public class UpdateHandler : Td.ClientResultHandler
    {
        private readonly UpdateRouter _router;

        public UpdateHandler(UpdateRouter router)
        {
            _router = router;
        }

        void Td.ClientResultHandler.OnResult(TdApi.BaseObject @object)
        {
            if (@object is TdApi.UpdateAuthorizationState)
            {
                TgClientHelper.OnAuthorizationStateUpdated((@object as TdApi.UpdateAuthorizationState).AuthorizationState);
            }
            else
            {
                _router.Publish(@object);
            }
        }
    }

    public class DefaultHandler : Td.ClientResultHandler
    {
        void Td.ClientResultHandler.OnResult(TdApi.BaseObject @object)
        {
           // Debug.WriteLine(@object.ToString());

            TgClientHelper.OnUpdateReceived(@object);
        }
    }
}
