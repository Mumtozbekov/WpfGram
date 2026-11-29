using System;

namespace WpfGram.Utils
{
    /// <summary>What grouping needs to know about one message (local time).</summary>
    public readonly record struct GroupFacts(long SenderId, bool IsOutgoing, bool IsService, DateTime Date);

    /// <summary>
    /// Where a message sits in a run of messages from one sender. <see cref="IsFirst"/>: the oldest of the
    /// run (shows the sender name); <see cref="IsLast"/>: the newest (shows the avatar);
    /// <see cref="StartsDay"/>: a date separator goes above it.
    /// </summary>
    public readonly record struct GroupPosition(bool IsFirst, bool IsLast, bool StartsDay)
    {
        public static readonly GroupPosition Single = new(true, true, false);
    }

    /// <summary>
    /// Consecutive messages of one sender form a group, like in Telegram Desktop: same sender and direction,
    /// same day, at most 15 minutes apart; service messages are never grouped. Pure, so it is unit tested.
    /// </summary>
    public static class MessageGrouping
    {
        public static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(15);

        public static bool SameGroup(GroupFacts older, GroupFacts newer) =>
            !older.IsService && !newer.IsService
            && older.IsOutgoing == newer.IsOutgoing
            && older.SenderId == newer.SenderId
            && older.Date.Date == newer.Date.Date
            && newer.Date - older.Date <= MaxGap
            && newer.Date >= older.Date;

        /// <param name="older">The message shown above (null: it is the oldest loaded one).</param>
        /// <param name="newer">The message shown below (null: it is the newest).</param>
        public static GroupPosition Compute(GroupFacts? older, GroupFacts current, GroupFacts? newer) => new(
            IsFirst: older is not { } o || !SameGroup(o, current),
            IsLast: newer is not { } n || !SameGroup(current, n),
            StartsDay: older is not { } p || p.Date.Date != current.Date.Date);
    }
}
