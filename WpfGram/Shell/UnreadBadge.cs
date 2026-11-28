namespace WpfGram.Shell
{
    public static class UnreadBadge
    {
        /// <summary>Text of the taskbar overlay: null (no badge) for 0, "99+" above 99.</summary>
        public static string? Format(int count) => count switch
        {
            <= 0 => null,
            > 99 => "99+",
            _ => count.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        public static string ToolTip(int count) =>
            count > 0 ? $"WpfGram — {count} ta o'qilmagan xabar" : "WpfGram";
    }
}
