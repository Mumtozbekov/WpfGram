using WpfGram.Localization;
using WpfGram.Media;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Notifications
{
    /// <summary>One-line text of a message for a toast or the chat list (the caption when there is one).</summary>
    public static class MessageSummary
    {
        public static string Describe(TdApi.MessageContent? content) => content switch
        {
            TdApi.MessageText t => t.Text.Text,
            TdApi.MessagePhoto p => WithCaption("🖼 " + L.Tr("Kind_Photo"), p.Caption),
            TdApi.MessageVideo v => WithCaption("🎬 " + L.Tr("Kind_Video"), v.Caption),
            TdApi.MessageAnimation a => WithCaption(L.Tr("Kind_Gif"), a.Caption),
            TdApi.MessageDocument d => WithCaption("📄 " + FileSafety.SanitizeFileName(d.Document.FileName, L.Tr("Kind_File")), d.Caption),
            TdApi.MessageAudio au => WithCaption("🎵 " + (string.IsNullOrWhiteSpace(au.Audio.Title)
                ? FileSafety.SanitizeFileName(au.Audio.FileName, L.Tr("Kind_Music"))
                : au.Audio.Title), au.Caption),
            TdApi.MessageVoiceNote vn => $"🎤 {L.Tr("Kind_VoiceMessage")} ({MediaFiles.FormatDuration(vn.VoiceNote.Duration)})",
            TdApi.MessageVideoNote vnote => $"{L.Tr("Kind_VideoMessage")} ({MediaFiles.FormatDuration(vnote.VideoNote.Duration)})",
            TdApi.MessageSticker s => $"{s.Sticker.Emoji} {L.Tr("Kind_Sticker")}".Trim(),
            TdApi.MessageAnimatedEmoji e => e.Emoji,
            TdApi.MessageContact => "👤 " + L.Tr("Kind_Contact"),
            TdApi.MessageLocation => "📍 " + L.Tr("Kind_Location"),
            TdApi.MessageVenue => "📍 " + L.Tr("Kind_Venue"),
            TdApi.MessagePoll => "📊 " + L.Tr("Kind_Poll"),
            TdApi.MessageCall => "📞 " + L.Tr("Kind_Call"),
            _ => L.Tr("Kind_Message"),
        };

        /// <summary>Text of a push notification (TDLib could not load the message itself yet).</summary>
        public static string Describe(TdApi.PushMessageContent? content) => content switch
        {
            TdApi.PushMessageContentText t => t.Text,
            TdApi.PushMessageContentPhoto p => WithCaption("🖼 " + L.Tr("Kind_Photo"), p.Caption),
            TdApi.PushMessageContentVideo v => WithCaption("🎬 " + L.Tr("Kind_Video"), v.Caption),
            TdApi.PushMessageContentAnimation a => WithCaption(L.Tr("Kind_Gif"), a.Caption),
            TdApi.PushMessageContentDocument => "📄 " + L.Tr("Kind_File"),
            TdApi.PushMessageContentAudio => "🎵 " + L.Tr("Kind_Music"),
            TdApi.PushMessageContentVoiceNote => "🎤 " + L.Tr("Kind_VoiceMessage"),
            TdApi.PushMessageContentVideoNote => L.Tr("Kind_VideoMessage"),
            TdApi.PushMessageContentSticker s => $"{s.Emoji} {L.Tr("Kind_Sticker")}".Trim(),
            TdApi.PushMessageContentContact => "👤 " + L.Tr("Kind_Contact"),
            TdApi.PushMessageContentLocation => "📍 " + L.Tr("Kind_Location"),
            TdApi.PushMessageContentPoll => "📊 " + L.Tr("Kind_Poll"),
            _ => L.Tr("Kind_NewMessage"),
        };

        private static string WithCaption(string kind, TdApi.FormattedText? caption) =>
            WithCaption(kind, caption?.Text);

        private static string WithCaption(string kind, string? caption) =>
            string.IsNullOrWhiteSpace(caption) ? kind : $"{kind}, {caption}";
    }
}
