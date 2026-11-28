using WpfGram.Media;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Notifications
{
    /// <summary>One-line text of a message for a toast (the caption when there is one).</summary>
    public static class MessageSummary
    {
        public static string Describe(TdApi.MessageContent? content) => content switch
        {
            TdApi.MessageText t => t.Text.Text,
            TdApi.MessagePhoto p => WithCaption("🖼 Rasm", p.Caption),
            TdApi.MessageVideo v => WithCaption("🎬 Video", v.Caption),
            TdApi.MessageAnimation a => WithCaption("GIF", a.Caption),
            TdApi.MessageDocument d => WithCaption("📄 " + FileSafety.SanitizeFileName(d.Document.FileName, "Fayl"), d.Caption),
            TdApi.MessageAudio au => WithCaption("🎵 " + (string.IsNullOrWhiteSpace(au.Audio.Title)
                ? FileSafety.SanitizeFileName(au.Audio.FileName, "Musiqa")
                : au.Audio.Title), au.Caption),
            TdApi.MessageVoiceNote vn => $"🎤 Ovozli xabar ({MediaFiles.FormatDuration(vn.VoiceNote.Duration)})",
            TdApi.MessageVideoNote vnote => $"Video xabar ({MediaFiles.FormatDuration(vnote.VideoNote.Duration)})",
            TdApi.MessageSticker s => $"{s.Sticker.Emoji} Stiker".Trim(),
            TdApi.MessageAnimatedEmoji e => e.Emoji,
            TdApi.MessageContact => "👤 Kontakt",
            TdApi.MessageLocation => "📍 Joylashuv",
            TdApi.MessageVenue => "📍 Manzil",
            TdApi.MessagePoll => "📊 So'rovnoma",
            TdApi.MessageCall => "📞 Qo'ng'iroq",
            _ => "Xabar",
        };

        /// <summary>Text of a push notification (TDLib could not load the message itself yet).</summary>
        public static string Describe(TdApi.PushMessageContent? content) => content switch
        {
            TdApi.PushMessageContentText t => t.Text,
            TdApi.PushMessageContentPhoto p => WithCaption("🖼 Rasm", p.Caption),
            TdApi.PushMessageContentVideo v => WithCaption("🎬 Video", v.Caption),
            TdApi.PushMessageContentAnimation a => WithCaption("GIF", a.Caption),
            TdApi.PushMessageContentDocument => "📄 Fayl",
            TdApi.PushMessageContentAudio => "🎵 Musiqa",
            TdApi.PushMessageContentVoiceNote => "🎤 Ovozli xabar",
            TdApi.PushMessageContentVideoNote => "Video xabar",
            TdApi.PushMessageContentSticker s => $"{s.Emoji} Stiker".Trim(),
            TdApi.PushMessageContentContact => "👤 Kontakt",
            TdApi.PushMessageContentLocation => "📍 Joylashuv",
            TdApi.PushMessageContentPoll => "📊 So'rovnoma",
            _ => "Yangi xabar",
        };

        private static string WithCaption(string kind, TdApi.FormattedText? caption) =>
            WithCaption(kind, caption?.Text);

        private static string WithCaption(string kind, string? caption) =>
            string.IsNullOrWhiteSpace(caption) ? kind : $"{kind}, {caption}";
    }
}
