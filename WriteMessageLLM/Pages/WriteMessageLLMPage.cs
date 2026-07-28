// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using WriteMessageLLM.Diagnostics;
using WriteMessageLLM.Llm;
using WriteMessageLLM.Tasks;
using WriteMessageLLM.Windows;

namespace WriteMessageLLM;

internal sealed record ReplyPreview(
    string Reply,
    string Status,
    long GenerationMilliseconds,
    int TurnCount);

internal sealed partial class WriteMessageLLMPage : ContentPage
{
    private readonly EmailReplyForm _form;
    private readonly Details _details = new();

    public WriteMessageLLMPage()
    {
        Icon = IconHelpers.FromRelativePath("Assets\\StoreLogo.png");
        Title = "Write an email reply";
        Name = "Open";
        Details = _details;
        SetDetails(null);
        _form = new EmailReplyForm(
            new OllamaClient(OllamaOptions.FromEnvironment()),
            new EmailReplyTask(),
            UpdatePreview);
    }

    public override IContent[] GetContent() => [_form];

    private void UpdatePreview(ReplyPreview? preview, bool isLoading)
    {
        IsLoading = isLoading;
        SetDetails(preview);
        RaiseItemsChanged(1);
    }

    private void SetDetails(ReplyPreview? preview)
    {
        if (preview is null)
        {
            _details.Title = "Reply preview";
            _details.Body = """
                Your generated reply will appear here.

                Use the form to create a draft. After that, add follow-up
                instructions to refine it without leaving this view.
                """;
            return;
        }

        if (string.IsNullOrWhiteSpace(preview.Reply))
        {
            _details.Title = "Generating reply";
            _details.Body = $"**{EscapeMarkdown(preview.Status)}**\n\nContacting Ollama…";
            return;
        }

        string safeReply = EscapeMarkdown(preview.Reply);
        _details.Title = preview.TurnCount == 0
            ? "Reply preview"
            : $"Reply preview · revision {preview.TurnCount}";
        _details.Body = $"""
            **{EscapeMarkdown(preview.Status)}**

            {safeReply}

            ---

            Generated in {preview.GenerationMilliseconds / 1000.0:F1} seconds · {preview.Reply.Length} characters
            """;
    }

    private static string EscapeMarkdown(string value)
    {
        StringBuilder result = new(value.Length + 32);
        foreach (char character in value)
        {
            if (character is '\\' or '`' or '*' or '_' or '{' or '}' or '[' or ']'
                or '<' or '>' or '#' or '+' or '-' or '!' or '|' or '~')
            {
                result.Append('\\');
            }

            result.Append(character);
        }

        return result.ToString();
    }
}

internal sealed partial class EmailReplyForm : FormContent
{
    private const int MaxEmailCharacters = 50_000;
    private const int MaxInstructionCharacters = 4_000;
    private const int MaxFollowUpCharacters = 4_000;
    private const int MaxRefinementTurns = 8;

    private readonly ILlmClient _client;
    private readonly EmailReplyTask _task;
    private readonly AppLogger _logger;
    private readonly Action<ReplyPreview?, bool> _updatePreview;
    private string _reply = string.Empty;
    private string _resultStatus = string.Empty;
    private long _generationMilliseconds;
    private int _turnCount;
    private bool _isGenerating;
    private string _displayError = string.Empty;
    private EmailReplyInput _lastInput = new(string.Empty, "Professional", string.Empty);

    public EmailReplyForm(
        ILlmClient client,
        EmailReplyTask task,
        Action<ReplyPreview?, bool> updatePreview)
    {
        _client = client;
        _task = task;
        _updatePreview = updatePreview;
        _logger = AppLogger.Instance;
        _logger.Info("Email reply workspace opened.");
        ShowWorkspaceForm();
    }

    public override CommandResult SubmitForm(string inputs) =>
        HandleSubmit(inputs, null);

    public override CommandResult SubmitForm(string inputs, string data) =>
        HandleSubmit(inputs, data);

    private CommandResult HandleSubmit(string inputs, string? data)
    {
        try
        {
            JsonObject? values = JsonNode.Parse(inputs)?.AsObject();
            if (values is null)
            {
                ShowWorkspaceForm("The form could not be read.");
                RefreshPreview();
                return CommandResult.KeepOpen();
            }

            string action = ReadAction(values, data);
            _logger.Info($"Form action received. Action={action}.");
            if (action is not ("generate" or "refine" or "copy" or "new"))
            {
                ShowWorkspaceForm("The requested form action was not recognized.");
                RefreshPreview();
                return CommandResult.KeepOpen();
            }

            if (_isGenerating)
            {
                ShowWorkspaceForm("A reply is already being generated.");
                RefreshPreview();
                return CommandResult.KeepOpen();
            }

            if (action == "copy")
            {
                CopyReply();
                return CommandResult.KeepOpen();
            }

            if (action == "new")
            {
                ResetWorkspace();
                return CommandResult.KeepOpen();
            }

            EmailReplyInput input = new(
                ReadValue(values, "email").Trim(),
                ReadValue(values, "tone", "Professional"),
                ReadValue(values, "instructions").Trim());
            _lastInput = input;

            string? validationError = ValidateInput(input);
            if (validationError is not null)
            {
                ShowWorkspaceForm(validationError);
                RefreshPreview();
                return CommandResult.KeepOpen();
            }

            LlmRequest request;
            if (action == "refine")
            {
                string followUp = ReadValue(values, "followUp").Trim();
                if (string.IsNullOrWhiteSpace(_reply))
                {
                    ShowWorkspaceForm("Generate a reply before refining it.");
                    RefreshPreview();
                    return CommandResult.KeepOpen();
                }

                if (string.IsNullOrWhiteSpace(followUp))
                {
                    ShowWorkspaceForm("Enter a follow-up instruction.");
                    RefreshPreview();
                    return CommandResult.KeepOpen();
                }

                if (followUp.Length > MaxFollowUpCharacters)
                {
                    ShowWorkspaceForm(
                        $"Follow-up instructions are limited to {MaxFollowUpCharacters:N0} characters.");
                    RefreshPreview();
                    return CommandResult.KeepOpen();
                }

                if (_turnCount >= MaxRefinementTurns)
                {
                    ShowWorkspaceForm(
                        $"This workspace is limited to {MaxRefinementTurns} refinement turns. Start a new reply.");
                    RefreshPreview();
                    return CommandResult.KeepOpen();
                }

                request = _task.CreateRefinementRequest(input, _reply, followUp);
            }
            else
            {
                _turnCount = 0;
                request = _task.CreateRequest(input);
            }

            BeginGeneration(request, action == "refine");
            return CommandResult.KeepOpen();
        }
        catch (Exception ex)
        {
            HandleGenerationError(ex);
            return CommandResult.KeepOpen();
        }
    }

    private void BeginGeneration(LlmRequest request, bool isRefinement)
    {
        _isGenerating = true;
        _displayError = string.Empty;
        _resultStatus = isRefinement ? "Updating reply…" : "Generating reply…";
        ShowWorkspaceForm();
        RefreshPreview();
        _ = GenerateReplyAsync(request, isRefinement);
    }

    private async Task GenerateReplyAsync(LlmRequest request, bool isRefinement)
    {
        try
        {
            Stopwatch generationTimer = Stopwatch.StartNew();
            string replacementReply = await _client.CompleteAsync(request);
            generationTimer.Stop();

            _reply = replacementReply;
            _generationMilliseconds = generationTimer.ElapsedMilliseconds;
            if (isRefinement)
            {
                _turnCount++;
                _resultStatus = $"Reply updated · revision {_turnCount}";
            }
            else
            {
                _resultStatus = "Reply generated successfully";
            }

            _displayError = string.Empty;
            _logger.Info(
                $"Email reply received. CharacterCount={_reply.Length} Revision={_turnCount}.");
        }
        catch (Exception ex)
        {
            HandleGenerationError(ex, refresh: false);
        }
        finally
        {
            _isGenerating = false;
            ShowWorkspaceForm();
            RefreshPreview();
        }
    }

    private void HandleGenerationError(Exception exception, bool refresh = true)
    {
        string message;
        if (exception is LlmException)
        {
            _logger.Error("Email reply generation failed.", exception);
            message = WithLogLocation(exception.Message);
        }
        else
        {
            _logger.Error("Unexpected email reply generation failure.", exception);
            message = WithLogLocation(
                "The reply could not be generated. Check the extension configuration.");
        }

        _resultStatus = "Generation failed";
        ShowWorkspaceForm(message);
        if (refresh)
        {
            RefreshPreview();
        }
    }

    private void CopyReply()
    {
        if (string.IsNullOrWhiteSpace(_reply))
        {
            ShowWorkspaceForm("There is no reply to copy yet.");
            RefreshPreview();
            return;
        }

        try
        {
            ClipboardService.SetText(_reply);
            _resultStatus = "Copied to clipboard";
            _displayError = string.Empty;
            _logger.Info($"Reply copied to clipboard. CharacterCount={_reply.Length}.");
            ShowWorkspaceForm();
        }
        catch (Exception ex)
        {
            _resultStatus = "Copy failed";
            ShowWorkspaceForm($"Copy failed: {ex.Message}");
            _logger.Error("Copy to clipboard failed.", ex);
        }

        RefreshPreview();
    }

    private void ResetWorkspace()
    {
        _reply = string.Empty;
        _resultStatus = string.Empty;
        _generationMilliseconds = 0;
        _turnCount = 0;
        _displayError = string.Empty;
        _lastInput = new EmailReplyInput(string.Empty, "Professional", string.Empty);
        ShowWorkspaceForm();
        _updatePreview(null, false);
        _logger.Info("Email reply workspace reset.");
    }

    private void RefreshPreview()
    {
        _updatePreview(string.IsNullOrWhiteSpace(_reply) && !_isGenerating
            ? null
            : new ReplyPreview(
                _reply,
                _resultStatus,
                _generationMilliseconds,
                _turnCount),
            _isGenerating);
    }

    private static string? ValidateInput(EmailReplyInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Email))
        {
            return "Paste the email you want to answer.";
        }

        if (input.Email.Length > MaxEmailCharacters)
        {
            return $"Received emails are limited to {MaxEmailCharacters:N0} characters.";
        }

        if (input.Instructions.Length > MaxInstructionCharacters)
        {
            return $"Additional instructions are limited to {MaxInstructionCharacters:N0} characters.";
        }

        return input.Tone is "Professional" or "Friendly" or "Concise" or "Warm"
            ? null
            : "The selected tone is not valid.";
    }

    private static string ReadValue(JsonObject values, string name, string fallback = "") =>
        values[name]?.GetValue<string>() ?? fallback;

    private static string ReadAction(JsonObject inputs, string? data)
    {
        string mergedAction = ReadValue(inputs, "action");
        if (!string.IsNullOrWhiteSpace(mergedAction))
        {
            return mergedAction;
        }

        if (string.IsNullOrWhiteSpace(data))
        {
            return string.Empty;
        }

        try
        {
            JsonObject? state = JsonNode.Parse(data)?.AsObject();
            return state is null ? string.Empty : ReadValue(state, "action");
        }
        catch (System.Text.Json.JsonException)
        {
            return string.Empty;
        }
    }

    private string WithLogLocation(string message) =>
        $"{message} Error log: {_logger.LogDirectory}";

    private void ShowWorkspaceForm(string? errorMessage = null)
    {
        if (errorMessage is not null)
        {
            _displayError = errorMessage;
        }

        bool hasReply = !string.IsNullOrWhiteSpace(_reply);
        DataJson = new JsonObject
        {
            ["email"] = _lastInput.Email,
            ["tone"] = _lastInput.Tone,
            ["instructions"] = _lastInput.Instructions,
            ["errorMessage"] = _displayError,
            ["hasError"] = !string.IsNullOrWhiteSpace(_displayError),
            ["hasReply"] = hasReply,
            ["resultStatus"] = _resultStatus,
            ["primaryActionTitle"] = hasReply ? "Regenerate reply" : "Generate reply",
            ["turnCounter"] = hasReply
                ? $"{_turnCount} of {MaxRefinementTurns} refinement turns used"
                : string.Empty,
            ["isGenerating"] = _isGenerating,
            ["canSubmit"] = !_isGenerating,
        }.ToJsonString();
        TemplateJson = """
        {
          "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
          "type": "AdaptiveCard",
          "version": "1.6",
          "height": "stretch",
          "body": [
            {
              "type": "TextBlock",
              "text": "Email reply workspace",
              "size": "Large",
              "weight": "Bolder",
              "wrap": true
            },
            {
              "type": "TextBlock",
              "text": "Your draft stays in the preview panel while you refine it.",
              "isSubtle": true,
              "spacing": "None",
              "wrap": true
            },
            {
              "type": "TextBlock",
              "text": "${errorMessage}",
              "color": "Attention",
              "weight": "Bolder",
              "wrap": true,
              "isVisible": "${hasError}"
            },
            {
              "type": "Input.Text",
              "id": "email",
              "label": "Received email",
              "value": "${email}",
              "placeholder": "Paste the email here",
              "isMultiline": true,
              "isRequired": true,
              "errorMessage": "An email is required.",
              "maxLength": 50000,
              "height": "stretch"
            },
            {
              "type": "Input.ChoiceSet",
              "id": "tone",
              "label": "Tone",
              "value": "${tone}",
              "style": "compact",
              "choices": [
                { "title": "Professional", "value": "Professional" },
                { "title": "Friendly", "value": "Friendly" },
                { "title": "Concise", "value": "Concise" },
                { "title": "Warm", "value": "Warm" }
              ]
            },
            {
              "type": "Input.Text",
              "id": "instructions",
              "label": "Reply guidance (optional)",
              "value": "${instructions}",
              "placeholder": "Accept the meeting and ask for an agenda",
              "isMultiline": true,
              "maxLength": 4000,
              "height": "stretch"
            },
            {
              "type": "TextBlock",
              "text": "Generating reply…",
              "color": "Accent",
              "weight": "Bolder",
              "wrap": true,
              "isVisible": "${isGenerating}"
            },
            {
              "type": "Container",
              "separator": true,
              "spacing": "Large",
              "isVisible": "${hasReply}",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "Refine the current draft",
                  "weight": "Bolder",
                  "wrap": true
                },
                {
                  "type": "Input.Text",
                  "id": "followUp",
                  "label": "Follow-up instruction",
                  "placeholder": "Make it shorter and propose Tuesday afternoon",
                  "isMultiline": true,
                  "maxLength": 4000
                },
                {
                  "type": "TextBlock",
                  "text": "${turnCounter}",
                  "isSubtle": true,
                  "spacing": "None"
                }
              ]
            }
          ],
          "actions": [
            {
              "type": "Action.Submit",
              "title": "${primaryActionTitle}",
              "data": { "action": "generate" },
              "isEnabled": "${canSubmit}"
            },
            {
              "type": "Action.Submit",
              "title": "Apply follow-up",
              "data": { "action": "refine" },
              "isVisible": "${hasReply}",
              "isEnabled": "${canSubmit}"
            },
            {
              "type": "Action.Submit",
              "title": "Copy reply",
              "data": { "action": "copy" },
              "isVisible": "${hasReply}",
              "isEnabled": "${canSubmit}"
            },
            {
              "type": "Action.Submit",
              "title": "New reply",
              "data": { "action": "new" },
              "isVisible": "${hasReply}",
              "isEnabled": "${canSubmit}"
            }
          ]
        }
        """;
    }
}
