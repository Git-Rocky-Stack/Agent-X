using System.Text;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Screen;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// The Quick Chat window: one question to the active AI model and its answer, which arrives as it
/// is written. With screen awareness switched on, the text of the window that was in front goes
/// along with the question, and the window says so.
/// </summary>
public partial class QuickChatViewModel : ObservableObject
{
    private readonly IAiService _aiService;
    private readonly IScreenCaptureService? _screenCaptureService;
    private readonly ILocalizationService _localization;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitQueryCommand))]
    private string _queryText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResponseSegments))]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private string _responseText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private bool _isProcessing;

    /// <summary>What the model is doing, or why the answer ends where it does. Empty for a complete answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private string _statusMessage = string.Empty;

    /// <summary>What to check when there is no answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private string _errorMessage = string.Empty;

    /// <summary>Which window's text went to the model with the question. Empty when none did.</summary>
    [ObservableProperty]
    private string _screenNote = string.Empty;

    /// <summary>
    /// The window that was in front when Quick Chat was summoned; screen context is read from
    /// it. It has to be recorded then: by the time a query runs, the foreground window is
    /// Quick Chat itself. Zero when none was recorded.
    /// </summary>
    public IntPtr TargetWindowHandle { get; set; }

    /// <summary>The answer's text as headings, lists, code and paragraphs.</summary>
    public List<MarkdownSegment> ResponseSegments => MarkdownParser.Parse(ResponseText);

    /// <summary>There is something to clear.</summary>
    public bool HasResult =>
        !IsProcessing && (ResponseText.Length > 0 || StatusMessage.Length > 0 || ErrorMessage.Length > 0);

    public QuickChatViewModel(IAiService aiService, ILocalizationService localization)
    {
        _aiService = aiService ?? throw new ArgumentNullException(nameof(aiService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
    }

    public QuickChatViewModel(
        IAiService aiService,
        IScreenCaptureService screenCaptureService,
        ILocalizationService localization)
        : this(aiService, localization)
    {
        _screenCaptureService = screenCaptureService;
    }

    /// <summary>Asks the question and shows the answer as it arrives.</summary>
    [RelayCommand(CanExecute = nameof(CanSubmitQuery), IncludeCancelCommand = true)]
    private async Task SubmitQueryAsync(CancellationToken ct)
    {
        var query = QueryText.Trim();
        IsProcessing = true;
        StatusMessage = _localization.GetString("QuickChat_Thinking");
        ErrorMessage = string.Empty;
        ResponseText = string.Empty;
        ScreenNote = string.Empty;

        try
        {
            var screenContext = await ReadScreenAsync(ct);

            var messages = new List<ChatMessage>
            {
                new() { Role = "user", Content = query }
            };

            // Quick Chat retrieves nothing from the vault; claiming otherwise invited answers that
            // pretend to quote the user's documents.
            var systemPrompt = "You are Agent-X Quick Chat, a fast assistant that answers questions " +
                               "concisely from general knowledge and any screen or IDE context given below. " +
                               "You cannot see the user's documents here. Be brief, accurate, and helpful. " +
                               "If you don't know the answer, say so clearly.";

            // Append IDE context and screen context to the system prompt if available.
            if (screenContext is not null)
            {
                var contextSection = new StringBuilder();
                contextSection.AppendLine();
                contextSection.AppendLine();

                // IDE context comes first - it's structured and more precise than OCR
                if (screenContext.IdeContext is not null)
                {
                    contextSection.AppendLine("--- IDE CONTEXT ---");
                    contextSection.AppendLine($"Active IDE: {screenContext.IdeContext.IdeName}");
                    contextSection.AppendLine($"Active File: {screenContext.IdeContext.ActiveFileName}");

                    if (!string.IsNullOrWhiteSpace(screenContext.IdeContext.ProjectName))
                        contextSection.AppendLine($"Project: {screenContext.IdeContext.ProjectName}");

                    if (!string.IsNullOrWhiteSpace(screenContext.IdeContext.Language))
                        contextSection.AppendLine($"Language: {screenContext.IdeContext.Language}");

                    contextSection.AppendLine();
                }

                contextSection.AppendLine("--- SCREEN CONTEXT ---");

                if (!string.IsNullOrWhiteSpace(screenContext.ActiveWindowTitle))
                    contextSection.AppendLine($"Active window: {screenContext.ActiveWindowTitle}");

                if (!string.IsNullOrWhiteSpace(screenContext.OcrText))
                    contextSection.AppendLine($"Screen text (captured {screenContext.CapturedAtUtc:HH:mm:ss} UTC):\n{screenContext.OcrText}");

                systemPrompt += contextSection.ToString();
            }

            var options = new ChatOptions
            {
                Temperature = 0.5,
                MaxTokens = 1024
            };

            var sb = new StringBuilder();

            await foreach (var token in _aiService.StreamChatAsync(messages, systemPrompt, options, ct))
            {
                sb.Append(token);
                ResponseText = sb.ToString();
                StatusMessage = string.Empty;
            }

            if (sb.Length == 0)
            {
                StatusMessage = _localization.GetString("QuickChat_NoAnswer");
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = _localization.GetString("QuickChat_Stopped");
            Log.Debug("Quick Chat query stopped");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Quick Chat query failed");
            StatusMessage = string.Empty;
            ErrorMessage = _localization.GetString(
                "QuickChat_Failed", ProviderStatusText.CheckHint(_localization, _aiService));
        }
        finally
        {
            IsProcessing = false;
        }
    }

    private bool CanSubmitQuery() => !string.IsNullOrWhiteSpace(QueryText);

    /// <summary>
    /// The text of the window Quick Chat was summoned over, or null without screen awareness.
    /// A failed reading does not hold up the question.
    /// </summary>
    private async Task<ScreenContextResult?> ReadScreenAsync(CancellationToken ct)
    {
        if (_screenCaptureService is null)
        {
            return null;
        }

        try
        {
            var context = TargetWindowHandle != IntPtr.Zero
                ? await _screenCaptureService.CaptureWindowAndOcrAsync(TargetWindowHandle, ct)
                : await _screenCaptureService.CaptureActiveWindowAndOcrAsync(ct);
            if (context.IsEmpty)
            {
                return null;
            }

            ScreenNote = string.IsNullOrWhiteSpace(context.ActiveWindowTitle)
                ? _localization.GetString("QuickChat_ScreenRead")
                : _localization.GetString("QuickChat_ScreenReadFrom", context.ActiveWindowTitle);
            return context;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning(ex, "Screen capture failed; continuing without screen context");
            return null;
        }
    }

    /// <summary>Empties the window for the next question.</summary>
    [RelayCommand]
    private void Clear()
    {
        QueryText = string.Empty;
        ResponseText = string.Empty;
        StatusMessage = string.Empty;
        ErrorMessage = string.Empty;
        ScreenNote = string.Empty;
    }

    /// <summary>Stops an answer that is still arriving; what has arrived stays.</summary>
    public void CancelQuery() => SubmitQueryCancelCommand.Execute(null);
}
