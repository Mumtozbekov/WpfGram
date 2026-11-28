using System;

namespace WpfGram.Utils
{
    /// <summary>
    /// Colour of a user or chat (avatar background and sender name), the same index for both.
    /// Pure (no WPF types), so it is unit tested.
    /// </summary>
    /// <remarks>
    /// Telegram picks the colour from the bare peer id: TDLib's default accent_color_id is
    /// <c>user_id % 7</c> (also chat_id / channel_id % 7), and Telegram Desktop does the same
    /// (<c>peerId.bare % 7</c>). TDLib chat ids are not bare: a basic group is <c>-chat_id</c> and a
    /// supergroup or channel <c>-1000000000000 - channel_id</c>, so they are converted first; for a user
    /// id this is exactly <c>Math.Abs(id % 7)</c>. The indexes are Telegram's accent colours:
    /// 0 red, 1 orange, 2 violet, 3 green, 4 cyan, 5 blue, 6 pink.
    /// </remarks>
    public static class PeerColor
    {
        public const int Count = 7;

        private const long ChannelOffset = 1_000_000_000_000;
        // TDLib: channel ids are below 10^12 - 2^31, so supergroup dialog ids end where secret chats begin.
        private const long MinChannelDialogId = -ChannelOffset - (ChannelOffset - (1L << 31));
        private const long SecretChatOffset = 2_000_000_000_000;

        /// <summary>
        /// Avatar backgrounds (white letter on top), the same in both themes, in accent-index order.
        /// Darker than the old light palette so the white letter stays readable.
        /// </summary>
        public static readonly string[] AvatarColors =
        {
            "#C73E45", // 0 red
            "#B87326", // 1 orange
            "#775CBC", // 2 violet
            "#2F8A3B", // 3 green
            "#2E8A8C", // 4 cyan
            "#3E7EBA", // 5 blue
            "#B04F85", // 6 pink
        };

        // WgSenderName1..7 of the design are amber, violet, blue, green, pink, cyan, red; this puts
        // them in accent-index order, so an avatar and its sender name have the same hue.
        private static readonly int[] SenderNameNumber = { 7, 1, 2, 4, 6, 3, 5 };

        /// <summary>The peer id Telegram computes colours from, for a TDLib user, sender or chat id.</summary>
        public static long BareId(long id)
        {
            if (id >= 0)
                return id;
            if (id > -ChannelOffset)
                return -id; // basic group
            if (id >= MinChannelDialogId)
                return -id - ChannelOffset; // supergroup or channel
            return Math.Abs(id + SecretChatOffset); // secret chat (no peer of its own)
        }

        /// <summary>0..6, Telegram's accent colour index.</summary>
        public static int Index(long id) => (int)(BareId(id) % Count);

        public static string AvatarColor(long id) => AvatarColors[Index(id)];

        /// <summary>Resource key of the sender-name brush (WgSenderName1..7; differs per theme).</summary>
        public static string SenderNameKey(long id) => "WgSenderName" + SenderNameNumber[Index(id)];
    }
}
