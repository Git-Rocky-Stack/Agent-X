using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using AgentX.App.ViewModels.Coordinators;
using AgentX.Core.Services.Chat.Models;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Shortcuts;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Serilog;
using Windows.System;
using Windows.UI.Core;

namespace AgentX.App.Views;

/// <summary>
/// The AI Chat page: the conversations at the left, the open one in the middle, and what an answer
/// was built from at the right when asked for.
/// </summary>
public sealed partial class ChatPage : Page
{
    // The frame caches this page (NavigationCacheMode="Enabled") and only builds a new instance
    // after it has evicted the previous one. The evicted page's view model is still subscribed
    // to the singleton chat coordinators, so it keeps reacting to every generation (duplicate
    // toasts, duplicate learning) until it is released here.
    private static ChatViewModel? s_liveViewModel;

    private readonly IShortcutRegistry _shortcutRegistry;
    private IDisposable? _shortcutScope;

    private const double ThreePlateWidth = 1160;

    // The sidebar row whose context menu is open.
    private ConversationListItem? _contextConversation;

    public ChatViewModel ViewModel { get; }

    public ChatPage()
    {
        ViewModel = PageViewModelFactory.Create<ChatViewModel>();
        Interlocked.Exchange(ref s_liveViewModel, ViewModel)?.Dispose();
        ViewModel.ConfirmClearMemoriesAsync = ConfirmClearMemoriesAsync;
        ViewModel.ConfirmBranchActionAsync = request => ConfirmationDialog.ShowAsync(XamlRoot, request);
        _shortcutRegistry = App.GetService<IShortcutRegistry>();
        InitializeComponent();
        _ = new TranscriptFollower(MessagesScrollViewer, Transcript, ViewModel.Messages);

        Loaded += OnPageLoaded;
        Unloaded += OnPageUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // The open conversation counts as read again while this page is shown.
        ViewModel.ResumeConversationEngagement();

        // Honour the item the caller picked (Jump-To, command palette) rather than
        // dropping it and opening this page on whatever was last active.
        _ = ViewModel.ApplyNavigationParameterAsync(e.Parameter);

        var localization = App.GetService<ILocalizationService>();
        var category = localization.GetString("Chat_ShortcutCategory");
        _shortcutScope = _shortcutRegistry.RegisterShortcuts(
            new AgentX.Core.Services.Shortcuts.ShortcutDescriptor(
                "chat.new",
                localization.GetString("Chat_ShortcutNewConversation"),
                new ShortcutScope(nameof(ChatPage)),
                new[] { new KeyChord(KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKeyCode.N) },
                _ => ViewModel.NewConversationCommand.ExecuteAsync(null),
                category),
            new AgentX.Core.Services.Shortcuts.ShortcutDescriptor(
                "chat.toggle-pane",
                localization.GetString("Chat_ShortcutToggleConversationPane"),
                new ShortcutScope(nameof(ChatPage)),
                new[] { new KeyChord(KeyModifiers.Ctrl, VirtualKeyCode.B) },
                _ =>
                {
                    ViewModel.ToggleConversationPaneCommand.Execute(null);
                    return Task.CompletedTask;
                },
                category));
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _shortcutScope?.Dispose();
        _shortcutScope = null;

        // Leaving Chat closes the conversation viewer: record the time it was read.
        _ = ViewModel.PauseConversationEngagementAsync();
    }

    // ===============================================================
    // LIFECYCLE
    // ===============================================================

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        Log.Debug("ChatPage loaded");

        // Initialize the ViewModel
        await ViewModel.InitializeAsync();

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // Focus the input box for immediate typing
        ChatInputBox.Focus(FocusState.Programmatic);
    }

    private void OnPageUnloaded(object sender, RoutedEventArgs e)
    {
        Log.Debug("ChatPage unloaded");

        // Stop any active voice recording when navigating away
        if (ViewModel.IsRecording)
        {
            ViewModel.ToggleVoiceRecordingCommand.Execute(null);
        }

        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChatViewModel.OpenConversationRow) &&
            ViewModel.OpenConversationRow is { } row)
        {
            // A new conversation goes on top of the list, which may be scrolled down
            ConversationListView.ScrollIntoView(row);
        }
        else if (e.PropertyName == nameof(ChatViewModel.IsContextInspectorOpen) &&
                 ViewModel.IsContextInspectorOpen && ActualWidth < ThreePlateWidth)
        {
            // No room for three plates: the list makes way, and its key brings it back
            ViewModel.IsConversationPaneOpen = false;
        }
    }

    /// <summary>What a folder is called in the user's language; empty for no folder.</summary>
    public static string FolderText(string? folder) =>
        string.IsNullOrEmpty(folder) ? string.Empty : ConversationFolders.NameOf(folder, App.GetService<ILocalizationService>());

    /// <summary>The folder the open conversation is in, or the word for the choice while it is in none.</summary>
    private string FolderKeyText(string? folder) =>
        string.IsNullOrEmpty(folder) ? App.GetService<ILocalizationService>().GetString("Chat_FolderKey") : FolderText(folder);

    /// <summary>Amber while there is no model to talk to, the same as the model lamp on the status strip.</summary>
    private string ConnectionToken(ChatConnectionState state) =>
        state == ChatConnectionState.Connected ? "connected" : "pending";

    /// <summary>Reconnecting is offered while there is no connection.</summary>
    private Visibility ReconnectVisibility(ChatConnectionState state) =>
        state == ChatConnectionState.Connected ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The lamp for the conversation's stored summary. Having none is no fault, so it is dark.</summary>
    private string SummaryToken(bool isCurrent, bool isStale) =>
        isCurrent ? "current" : isStale ? "stale" : "off";

    /// <summary>The system prompt in use, or the word for the choice while there is none.</summary>
    private string PromptKeyText(string? prompt) =>
        string.IsNullOrEmpty(prompt) ? App.GetService<ILocalizationService>().GetString("Chat_PromptKey") : prompt;

    // ===============================================================
    // KEYBOARD INPUT HANDLING
    // ===============================================================

    /// <summary>Enter sends the message; Shift+Enter begins a new line.</summary>
    private void ChatInputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (IsSendKey(e))
        {
            e.Handled = true;
            if (ViewModel.SendMessageCommand.CanExecute(null))
            {
                ViewModel.SendMessageCommand.Execute(null);
            }
        }
    }

    private static bool IsSendKey(KeyRoutedEventArgs e) =>
        e.Key == VirtualKey.Enter
        && (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down) == 0;

    /// <summary>
    /// Send and Stop replace each other, and a key that disappears takes the keyboard with it.
    /// Clicking either one leaves it in the message field, ready for the next message.
    /// </summary>
    private void OnGenerationKeyClick(object sender, RoutedEventArgs e) =>
        ChatInputBox.Focus(FocusState.Programmatic);

    // ===============================================================
    // SUGGESTED QUESTIONS
    // ===============================================================

    /// <summary>
    /// Handles click events on suggested follow-up question buttons,
    /// populating the input box with the selected question text.
    /// </summary>
    private void OnSuggestedQuestionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string question })
        {
            ViewModel.UseSuggestedQuestionCommand.Execute(question);
            ChatInputBox.Focus(FocusState.Programmatic);
            ChatInputBox.SelectionStart = ChatInputBox.Text.Length;
        }
    }

    // ===============================================================
    // PER-MESSAGE ACTION HANDLERS (#18, #19)
    // ===============================================================

    private void OnCopyMessageClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ChatMessageItem message)
        {
            ViewModel.CopyMessageCommand.Execute(message.Content);
        }
    }

    private void OnDeleteMessageClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ChatMessageItem message)
        {
            ViewModel.DeleteMessageCommand.Execute(message);
        }
    }

    private void OnDeleteMemoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ChatMemoryItem memory)
        {
            ViewModel.DeleteMemoryCommand.Execute(memory);
        }
    }

    /// <summary>
    /// Asks before every memory is deleted. Deleting cannot be undone; conversations are kept.
    /// </summary>
    private async Task<bool> ConfirmClearMemoriesAsync()
    {
        var localization = App.GetService<ILocalizationService>();
        return await ConfirmationDialog.ShowAsync(XamlRoot, new ConfirmationRequest(
            localization.GetString("Chat_ClearMemoriesTitle"),
            localization.GetString("Chat_ClearMemoriesBody"),
            localization.GetString("Chat_ClearMemoriesConfirm"),
            localization.GetString("Chat_ClearMemoriesCancel")));
    }

    private void OnOpenWebCitationClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is WebCitationChip chip)
        {
            ViewModel.OpenWebCitationCommand.Execute(chip);
        }
    }

    private void OnInspectInlineContextClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ChatMessageItem message)
        {
            ViewModel.InspectInlineContextCommand.Execute(message);
        }
    }

    private void OnRegenerateMessageClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ChatMessageItem message)
        {
            ViewModel.RegenerateMessageCommand.Execute(message);
        }
    }

    private void OnThumbsUpClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: ChatMessageItem message } key)
        {
            ViewModel.ThumbsUpCommand.Execute(message);
            key.IsChecked = message.IsThumbsUp;
        }
    }

    private void OnThumbsDownClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: ChatMessageItem message } key)
        {
            ViewModel.ThumbsDownCommand.Execute(message);
            key.IsChecked = message.IsThumbsDown;
        }
    }

    private void OnEditMessageClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ChatMessageItem message)
        {
            ViewModel.StartEditMessageCommand.Execute(message);
        }
    }

    /// <summary>The field appears because the message is to be edited, so typing goes on at its end.</summary>
    private void OnMessageEditorLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox editor)
        {
            editor.Focus(FocusState.Programmatic);
            editor.SelectionStart = editor.Text.Length;
        }
    }

    /// <summary>Enter sends the edited message like a new one, and Esc gives the edit up.</summary>
    private void OnMessageEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var message = (sender as FrameworkElement)?.Tag as ChatMessageItem;
        if (IsSendKey(e))
        {
            e.Handled = true;
            ResendEdited(message);
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            StopEditing(message);
        }
    }

    private void OnCancelEditClick(object sender, RoutedEventArgs e) =>
        StopEditing((sender as FrameworkElement)?.Tag as ChatMessageItem);

    private void OnSaveEditClick(object sender, RoutedEventArgs e) =>
        ResendEdited((sender as FrameworkElement)?.Tag as ChatMessageItem);

    // The editor takes the keyboard with it when it goes, so the message field gets it first.

    private void StopEditing(ChatMessageItem? message)
    {
        ChatInputBox.Focus(FocusState.Programmatic);
        ViewModel.CancelEditMessageCommand.Execute(message);
    }

    private void ResendEdited(ChatMessageItem? message)
    {
        if (!string.IsNullOrWhiteSpace(message?.EditContent))
        {
            ChatInputBox.Focus(FocusState.Programmatic);
            ViewModel.SaveEditMessageCommand.Execute(message);
        }
    }

    // ===============================================================
    // VOICE INPUT
    // ===============================================================

    /// <summary>
    /// Right-click on mic button opens the audio file picker for transcribing
    /// an existing audio file (alternative to live recording).
    /// </summary>
    private void OnMicRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        ViewModel.PickAudioFileCommand.Execute(null);
    }

    // ===============================================================
    // FOLDER ORGANIZATION
    // ===============================================================

    private void OnFolderChosen(object sender, RoutedEventArgs e) =>
        MoveToFolder((sender as RadioButton)?.Tag as string);

    private void OnNewFolderClick(object sender, RoutedEventArgs e) => MoveToNewFolder();

    private void OnNewFolderKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            MoveToNewFolder();
        }
    }

    private void MoveToNewFolder()
    {
        if (string.IsNullOrWhiteSpace(NewFolderBox.Text))
        {
            NewFolderBox.Focus(FocusState.Programmatic);
            return;
        }

        MoveToFolder(NewFolderBox.Text);
        NewFolderBox.Text = string.Empty;
    }

    private void MoveToFolder(string? folder)
    {
        FolderFlyout.Hide();
        ViewModel.MoveToFolderCommand.Execute(folder);
    }

    // ===============================================================
    // CONVERSATION BRANCHING
    // ===============================================================

    private async void BranchFromMessage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ChatMessageItem msg)
        {
            var localization = App.GetService<ILocalizationService>();
            var name = await TextPromptDialog.ShowAsync(XamlRoot, new TextPrompt(
                localization.GetString("Chat_CreateBranchTitle"),
                localization.GetString("Chat_CreateBranchName"),
                localization.GetString("Chat_CreateBranchConfirm"),
                localization.GetString("Chat_DeleteConversationCancel"))
            {
                Message = localization.GetString("Chat_CreateBranchPrompt"),
                Placeholder = localization.GetString("Chat_CreateBranchPlaceholder")
            });
            if (name is not null)
            {
                ViewModel.PendingBranchLabel = name.Length > 0 ? name : null;
                await ViewModel.BranchFromMessageCommand.ExecuteAsync(msg.MessageId);
            }
        }
    }

    private async void OnBranchClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BranchRow row)
        {
            await ViewModel.SwitchToBranchCommand.ExecuteAsync(row.ConversationId);
        }
    }

    // ===============================================================
    // EXPORT
    // ===============================================================

    /// <summary>
    /// Opens the ExportDialog for the active conversation.
    /// Replaces the previous MenuFlyout approach with a full-featured
    /// dialog that supports all 8 export formats and 3 built-in templates.
    /// </summary>
    /// <summary>
    /// Exports every listed conversation in one pass. The export dialog is scoped to the
    /// open thread, so a whole-history export had no route before this.
    /// </summary>
    private async void OnExportAllConversationsClick(object sender, RoutedEventArgs e)
    {
        var conversationIds = ViewModel.Conversations.Select(conversation => conversation.Id).ToList();
        if (conversationIds.Count == 0)
        {
            return;
        }

        var exportViewModel = App.GetService<ExportViewModel>();
        var savedPath = await exportViewModel.ExportConversationsAsync(conversationIds);

        var notifications = App.GetService<AgentX.App.Services.INotificationService>();
        var localization = App.GetService<ILocalizationService>();
        if (savedPath is not null)
        {
            notifications.ShowSuccess(
                localization.GetString("Export_CompleteTitle"),
                localization.GetString("Export_ConversationsSaved", conversationIds.Count, savedPath),
                durationMs: 8000);
        }
        else
        {
            notifications.ShowError(localization.GetString("Export_FailedTitle"), exportViewModel.ErrorMessage);
        }
    }

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.ActiveConversationId is null) return;

        var localization = App.GetService<ILocalizationService>();
        var dialog = new ExportDialog(
            App.GetService<ExportViewModel>(),
            localization,
            ViewModel.ActiveConversationId.Value,
            ViewModel.ActiveConversationTitle ?? localization.GetString("Chat_ExportUntitledConversation"));
        await dialog.ShowOverAsync(XamlRoot);
    }

    /// <summary>Has the conversation follow the prompt pushed.</summary>
    private void OnPromptChosen(object sender, RoutedEventArgs e)
    {
        SystemPromptFlyout.Hide();
        ViewModel.SelectSystemPromptCommand.Execute((sender as RadioButton)?.Tag as SystemPromptItem);
    }

    // ===============================================================
    // CONVERSATION LIST SELECTION
    // ===============================================================

    /// <summary>
    /// Opens the conversation clicked (or invoked with Enter) in the sidebar.
    /// </summary>
    private void OnConversationItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ConversationListItem item &&
            item.Id != ViewModel.ActiveConversationId &&
            ViewModel.SelectConversationCommand.CanExecute(item.Id))
        {
            ViewModel.SelectConversationCommand.Execute(item.Id);
        }
    }

    /// <summary>
    /// Resolves the row the menu was opened on and offers Pin or Unpin to match it.
    /// </summary>
    private void OnConversationRowFlyoutOpening(object sender, object e)
    {
        if (sender is not MenuFlyout flyout)
        {
            return;
        }

        _contextConversation = flyout.Target is ListViewItem container
            ? ConversationListView.ItemFromContainer(container) as ConversationListItem
            : null;

        if (_contextConversation is null)
        {
            return;
        }

        foreach (var item in flyout.Items.OfType<MenuFlyoutItem>())
        {
            item.Visibility = (item.Tag as string) switch
            {
                "Pin" => _contextConversation.IsPinned ? Visibility.Collapsed : Visibility.Visible,
                "Unpin" => _contextConversation.IsPinned ? Visibility.Visible : Visibility.Collapsed,
                _ => Visibility.Visible
            };
        }
    }

    private void OnTogglePinConversationClick(object sender, RoutedEventArgs e)
    {
        if (_contextConversation is { } conversation)
        {
            ViewModel.TogglePinCommand.Execute(conversation.Id);
        }
    }

    /// <summary>
    /// Deletes the row's conversation after confirmation. Deleting cannot be undone; branches
    /// made from the conversation are kept as conversations of their own.
    /// </summary>
    private async void OnDeleteConversationClick(object sender, RoutedEventArgs e)
    {
        if (_contextConversation is not { } conversation)
        {
            return;
        }

        var localization = App.GetService<ILocalizationService>();
        var request = new ConfirmationRequest(
            localization.GetString("Chat_DeleteConversationTitle"),
            localization.GetString("Chat_DeleteConversationBody", conversation.Title),
            localization.GetString("Chat_DeleteConversationConfirm"),
            localization.GetString("Chat_DeleteConversationCancel"));
        if (await ConfirmationDialog.ShowAsync(XamlRoot, request))
        {
            await ViewModel.DeleteConversationCommand.ExecuteAsync(conversation.Id);
        }
    }
}
