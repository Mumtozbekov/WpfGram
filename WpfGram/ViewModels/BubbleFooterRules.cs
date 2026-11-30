namespace WpfGram.ViewModels;

/// <summary>What a bubble shows, as far as the footer (time, ✓✓) cares.</summary>
public enum BubbleKind
{
    /// <summary>A text message.</summary>
    Text,
    /// <summary>A photo, video or GIF: shown edge to edge inside the bubble.</summary>
    Media,
    /// <summary>A sticker, animated emoji or video note: no bubble.</summary>
    Sticker,
    /// <summary>A document, audio or voice note.</summary>
    File,
    /// <summary>A service message: no footer.</summary>
    Service,
}

/// <summary>Where the time and send state go.</summary>
public enum FooterPlacement
{
    /// <summary>At the end of the last line of text (a new line only if it does not fit there).</summary>
    AfterText,
    /// <summary>At the end of the last row of reactions.</summary>
    AfterReactions,
    /// <summary>Over the bottom right corner of a picture, on a dark pill.</summary>
    OnMedia,
    Hidden,
}

/// <summary>The Telegram layout of a bubble: where the footer goes and how media fills the bubble.</summary>
public static class BubbleFooterRules
{
    public static FooterPlacement Place(BubbleKind kind, bool hasCaption, bool hasReactions)
    {
        if (kind == BubbleKind.Service)
            return FooterPlacement.Hidden;
        if (hasReactions)
            return FooterPlacement.AfterReactions;
        if (kind == BubbleKind.Sticker || (kind == BubbleKind.Media && !hasCaption))
            return FooterPlacement.OnMedia;
        return FooterPlacement.AfterText;
    }

    /// <summary>A photo or video fills the bubble up to its rounded edges; the rest keeps the padding.</summary>
    public static bool IsEdgeToEdge(BubbleKind kind, bool hasBackground) => kind == BubbleKind.Media && hasBackground;

    /// <summary>The footer needs its own dark background when it is over a picture or on the chat wallpaper.</summary>
    public static bool UsesPill(FooterPlacement placement, bool hasBackground) =>
        placement == FooterPlacement.OnMedia || !hasBackground;
}
