namespace WpfGram.Media
{
    /// <summary>StickerFormat without the TDLib type (so the rules below are unit tested).</summary>
    public enum StickerKind
    {
        Webp,
        Tgs,
        Webm,
    }

    /// <summary>ThumbnailFormat without the TDLib type; None when the sticker has no thumbnail.</summary>
    public enum ThumbnailKind
    {
        None,
        Webp,
        Jpeg,
        Png,
        Tgs,
        Webm,
        Other,
    }

    /// <summary>Which file gives a still picture of a sticker.</summary>
    public enum StillSource
    {
        /// <summary>Nothing WPF can show: the emoji of the sticker is shown instead.</summary>
        None,
        Thumbnail,
        StickerFile,
    }

    public static class StickerVisual
    {
        /// <summary>
        /// The still picture of a sticker in a grid (sticker panel, suggestions): a WEBP/JPEG/PNG thumbnail
        /// (small, quick to download), else the sticker itself when it is WEBP. TGS and WEBM stickers have
        /// no still picture of their own: WPF cannot draw Lottie as an image or decode VP9.
        /// </summary>
        public static StillSource StillFor(StickerKind sticker, ThumbnailKind thumbnail) => thumbnail switch
        {
            ThumbnailKind.Webp or ThumbnailKind.Jpeg or ThumbnailKind.Png => StillSource.Thumbnail,
            _ when sticker == StickerKind.Webp => StillSource.StickerFile,
            _ => StillSource.None,
        };

        /// <summary>TGS stickers animate in the panel, and only while the mouse is over them.</summary>
        public static bool AnimatesOnHover(StickerKind sticker) => sticker == StickerKind.Tgs;
    }
}
