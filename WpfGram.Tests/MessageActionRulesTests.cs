using WpfGram.ViewModels;

namespace WpfGram.Tests;

public class MessageActionRulesTests
{
    // A sent text message in a private chat that TDLib allows everything for.
    private static readonly MessageFacts SentText = new(
        SendState: MessageSendState.Sent,
        CanRetry: false,
        IsTextMessage: true,
        HasText: true,
        IsServiceMessage: false,
        CanBeEdited: true,
        CanBeForwarded: true,
        CanBeDeletedOnlyForSelf: true,
        CanBeDeletedForAllUsers: true,
        IsSupergroupOrChannel: false,
        CanWriteToChat: true);

    [Fact]
    public void Sent_text_message_in_private_chat()
    {
        var actions = MessageActionRules.For(SentText);

        Assert.Equal(
            MessageActions.Reply | MessageActions.Edit | MessageActions.CopyText | MessageActions.Forward | MessageActions.Delete,
            actions);
    }

    [Fact]
    public void Copy_link_only_in_supergroups_and_channels()
    {
        Assert.False(MessageActionRules.For(SentText).HasFlag(MessageActions.CopyLink));
        Assert.True(MessageActionRules.For(SentText with { IsSupergroupOrChannel = true }).HasFlag(MessageActions.CopyLink));
    }

    [Fact]
    public void Edit_needs_CanBeEdited_and_a_text_message()
    {
        Assert.False(MessageActionRules.For(SentText with { CanBeEdited = false }).HasFlag(MessageActions.Edit));
        // A photo with a caption: TDLib may allow editing, but only text messages are edited here.
        Assert.False(MessageActionRules.For(SentText with { IsTextMessage = false }).HasFlag(MessageActions.Edit));
    }

    [Fact]
    public void Copy_text_needs_text()
    {
        Assert.False(MessageActionRules.For(SentText with { IsTextMessage = false, HasText = false }).HasFlag(MessageActions.CopyText));
        Assert.True(MessageActionRules.For(SentText with { IsTextMessage = false, HasText = true }).HasFlag(MessageActions.CopyText));
    }

    [Fact]
    public void Pending_message_can_only_be_copied_or_deleted()
    {
        var pending = SentText with { SendState = MessageSendState.Pending, IsSupergroupOrChannel = true };

        Assert.Equal(MessageActions.CopyText | MessageActions.Delete, MessageActionRules.For(pending));
    }

    [Fact]
    public void Failed_message_offers_resend_only_when_TDLib_can_retry()
    {
        var failed = SentText with { SendState = MessageSendState.Failed, CanRetry = true };
        Assert.True(MessageActionRules.For(failed).HasFlag(MessageActions.Resend));
        Assert.False(MessageActionRules.For(failed).HasFlag(MessageActions.Reply));
        Assert.False(MessageActionRules.For(failed).HasFlag(MessageActions.Edit));

        Assert.False(MessageActionRules.For(failed with { CanRetry = false }).HasFlag(MessageActions.Resend));
        Assert.False(MessageActionRules.For(SentText with { CanRetry = true }).HasFlag(MessageActions.Resend));
    }

    [Fact]
    public void No_reply_where_one_cannot_write_or_to_service_messages()
    {
        Assert.False(MessageActionRules.For(SentText with { CanWriteToChat = false }).HasFlag(MessageActions.Reply));
        Assert.False(MessageActionRules.For(SentText with { IsServiceMessage = true }).HasFlag(MessageActions.Reply));
    }

    [Fact]
    public void Forward_and_delete_follow_TDLib_flags()
    {
        var none = SentText with { CanBeForwarded = false, CanBeDeletedOnlyForSelf = false, CanBeDeletedForAllUsers = false };
        var actions = MessageActionRules.For(none);

        Assert.False(actions.HasFlag(MessageActions.Forward));
        Assert.False(actions.HasFlag(MessageActions.Delete));
    }

    [Fact]
    public void Delete_scopes_follow_TDLib_flags_for_me_first()
    {
        Assert.Equal(new[] { DeleteScope.ForMe, DeleteScope.ForEveryone }, MessageActionRules.DeleteScopes(SentText));
        Assert.Equal(new[] { DeleteScope.ForMe }, MessageActionRules.DeleteScopes(SentText with { CanBeDeletedForAllUsers = false }));
        // Supergroup messages can only be deleted for everyone.
        Assert.Equal(new[] { DeleteScope.ForEveryone }, MessageActionRules.DeleteScopes(SentText with { CanBeDeletedOnlyForSelf = false }));
        Assert.Empty(MessageActionRules.DeleteScopes(SentText with { CanBeDeletedOnlyForSelf = false, CanBeDeletedForAllUsers = false }));
    }
}
