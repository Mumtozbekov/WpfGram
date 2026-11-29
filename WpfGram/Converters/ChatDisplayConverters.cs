using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

using Telegram.Td.Api;

using WpfGram.Localization;

namespace WpfGram.Converters
{
    /// <summary>
    /// True for chats where messages show their sender (basic groups and supergroups, not channels):
    /// sender name and avatar in bubbles, "Siz:" in the chat list.
    /// </summary>
    public sealed class IsGroupChatConverter : MarkupExtension, IValueConverter
    {
        public static bool IsGroup(Chat? chat) => chat?.Type is ChatTypeBasicGroup or ChatTypeSupergroup { IsChannel: false };

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool group = IsGroup(value as Chat);
            return targetType == typeof(Visibility) ? (group ? Visibility.Visible : Visibility.Collapsed) : group;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();

        public override object ProvideValue(IServiceProvider serviceProvider) => this;
    }

    /// <summary>
    /// Status of a private chat's user. Bindings: [0] ChatViewModel.Status (from UpdateUser), [1] User.Status
    /// (when the chat was loaded), [2] LocalizationService.Version (language switch). ConverterParameter:
    /// "Text" → "onlayn" / "oxirgi marta ..." / empty; "Online" → bool or Visibility.
    /// </summary>
    public sealed class UserStatusConverter : MarkupExtension, IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var status = values.Length > 0 && values[0] is UserStatus s ? s
                : values.Length > 1 ? values[1] as UserStatus : null;

            if ("Online".Equals(parameter))
            {
                bool online = status is UserStatusOnline;
                return targetType == typeof(Visibility) ? (online ? Visibility.Visible : Visibility.Collapsed) : online;
            }
            return Text(status);
        }

        public static string Text(UserStatus? status)
        {
            var loc = LocalizationService.Instance;
            return status switch
            {
                UserStatusOnline => L.Tr("Status_Online"),
                UserStatusRecently => L.Tr("Status_Recently"),
                UserStatusOffline offline when offline.WasOnline > 0 => L.Format("Status_LastSeen",
                    RelativeDate.DayAndTime(DateTimeOffset.FromUnixTimeSeconds(offline.WasOnline).LocalDateTime,
                        DateTime.Now, loc.Culture, loc.DateLabels)),
                UserStatusLastWeek => L.Tr("Status_LastWeek"),
                UserStatusLastMonth => L.Tr("Status_LastMonth"),
                UserStatusOffline => L.Tr("Status_LongAgo"),
                _ => string.Empty, // bots, groups, channels: no status line
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();

        public override object ProvideValue(IServiceProvider serviceProvider) => this;
    }
}
