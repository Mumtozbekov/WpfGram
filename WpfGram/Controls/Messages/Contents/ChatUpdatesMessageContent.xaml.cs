using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

using Telegram.Td.Api;

using WpfGram.Helpers;
using WpfGram.Services.Telegram;
using WpfGram.ViewModels;

namespace WpfGram.Controls
{
    /// <summary>
    /// Логика взаимодействия для ChatUpdatesMessageContent.xaml
    /// </summary>
    public partial class ChatUpdatesMessageContent : UserControl
    {
        private MessageViewModel _viewModel;



        public string TextContent
        {
            get { return (string)GetValue(TextContentProperty); }
            set { SetValue(TextContentProperty, value); }
        }

        // Using a DependencyProperty as the backing store for TextContent.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty TextContentProperty =
            DependencyProperty.Register("TextContent", typeof(string), typeof(ChatUpdatesMessageContent), new PropertyMetadata(""));


        public ChatUpdatesMessageContent()
        {
            InitializeComponent();
        }
        public ChatUpdatesMessageContent(MessageViewModel messageViewModel) : this()
        {
            _viewModel = messageViewModel;
        }
        // Framework override, so it stays async void; failures are logged.
        public async override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            try
            {
                await ApplyContentAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatUpdatesMessageContent.OnApplyTemplate] {ex}");
            }
        }

        // Who did it; a deleted account has no name.
        private string Actor() =>
            _viewModel.SenderName.Length > 0 ? _viewModel.SenderName : WpfGram.Localization.L.Tr("Common_DeletedAccount");

        private async Task ApplyContentAsync()
        {
            var users = App.GetRequiredService<UserStore>();
            switch (_viewModel.Message.Content)
            {
                case MessageChatAddMembers addChatMember:
                    {
                        ContentTemplate = this.FindResource("AddChatMemberTemplate") as DataTemplate;
                        var member = await users.GetAsync(addChatMember.MemberUserIds[0]);
                        if (_viewModel.SenderId == member.Id)
                        {
                            TextContent = WpfGram.Localization.L.Format("Service_Joined", $"{member.FirstName} {member.LastName}".Trim());
                        }
                        else
                            TextContent = WpfGram.Localization.L.Format("Service_Added", Actor(), $"{member.FirstName} {member.LastName}".Trim());
                    }
                    break;
                case MessageChatDeleteMember chatDeleteMember:
                    {
                        ContentTemplate = this.FindResource("AddChatMemberTemplate") as DataTemplate;
                        var member = await users.GetAsync(chatDeleteMember.UserId);
                        if (_viewModel.SenderId == member.Id)
                        {
                            TextContent = WpfGram.Localization.L.Format("Service_Left", $"{member.FirstName} {member.LastName}".Trim());
                        }
                        else
                            TextContent = WpfGram.Localization.L.Format("Service_Removed", Actor(), $"{member.FirstName} {member.LastName}".Trim());
                    }
                    break;
                default:
                    ContentTemplate = this.FindResource("AddChatMemberTemplate") as DataTemplate;
                    TextContent = WpfGram.Localization.L.Tr("Service_Unsupported");
                    break;
            }
        }
    }
}
