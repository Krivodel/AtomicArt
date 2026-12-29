using System.Text;
using System.Text.Json;

using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal sealed class LocalCodexProtocol(
    TextReader input, TextWriter output, LocalCodexSkillReferenceTool referenceTool, string? systemPrompt = null)
{
    private const string ModelProvider = "openai";

    private readonly LocalCodexSkillReferenceTool _referenceTool = referenceTool
        ?? throw new ArgumentNullException(nameof(referenceTool));
    private int _requestId;

    public async Task InitializeAsync(CancellationToken ct)
    {
        await RequestAsync("initialize", new
        {
            clientInfo = new { name = "atomicart", title = "AtomicArt", version = "1.0" },
            capabilities = new { experimentalApi = true }
        }, ct).ConfigureAwait(false);
        await SendAsync(new { method = "initialized" }, ct).ConfigureAwait(false);

        JsonElement result = await RequestAsync("account/read", new { refreshToken = false }, ct)
            .ConfigureAwait(false);

        if (!result.TryGetProperty("account", out JsonElement account)
            || account.ValueKind != JsonValueKind.Object
            || account.GetProperty("type").GetString() != "chatgpt")
        {
            throw new GenerationAttemptException(
                "Codex requires a ChatGPT account.", GenerationClientFailureCodes.CodexSignInRequired, false);
        }
    }

    public async Task<(IReadOnlyList<LocalCodexTextModel> Models, string? DefaultModelId, string? ConfiguredEffort)> ListTextModelsAsync(
        CancellationToken ct)
    {
        Dictionary<string, LocalCodexTextModel> models = new(StringComparer.Ordinal);
        HashSet<string> cursors = new(StringComparer.Ordinal);
        string? cursor = null;
        string? defaultModel = null;

        do
        {
            JsonElement page = await RequestAsync("model/list", new { modelProvider = ModelProvider, cursor }, ct)
                .ConfigureAwait(false);

            foreach (JsonElement entry in page.GetProperty("data").EnumerateArray())
            {
                if (GetOptionalString(entry, "model") is not { } id)
                {
                    continue;
                }

                IReadOnlyList<string> efforts = entry.TryGetProperty("supportedReasoningEfforts", out JsonElement choices)
                                            && choices.ValueKind == JsonValueKind.Array
                                            ? choices.EnumerateArray().Select(choice => LocalCodexProtocol.GetOptionalString(choice, "reasoningEffort"))
                                                .OfType<string>().Distinct(StringComparer.Ordinal).ToArray()
                                            : Array.Empty<string>();
                models.TryAdd(id, new LocalCodexTextModel(id, GetOptionalString(entry, "displayName") ?? id,
                    efforts, GetOptionalString(entry, "defaultReasoningEffort")));

                if (entry.TryGetProperty("isDefault", out JsonElement isDefault) && isDefault.ValueKind == JsonValueKind.True)
                {
                    defaultModel ??= id;
                }
            }

            cursor = GetOptionalString(page, "nextCursor");

            if (cursor is not null && !cursors.Add(cursor))
            {
                throw new InvalidDataException("Codex returned a repeated model catalog cursor.");
            }
        }
        while (cursor is not null);

        JsonElement configuration = await RequestAsync("config/read", new { includeLayers = false }, ct).ConfigureAwait(false);
        JsonElement config = configuration.GetProperty("config");
        string? configuredModel = GetOptionalString(config, "model");

        return (models.Values.ToArray(), configuredModel ?? defaultModel, GetOptionalString(config, "model_reasoning_effort"));
    }

    public async Task<LocalCodexTurnResult> GenerateAsync(
        string workspace, IReadOnlyList<object> inputs, LocalCodexTurnOptions? options, CancellationToken ct,
        GenerationChatHistory? history = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
        ArgumentNullException.ThrowIfNull(inputs);
        LocalCodexTurnRecorder recorder = new();

        try
        {
            return await GenerateCoreAsync(workspace, inputs, options, recorder, history, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            if (recorder.CreateResult() is not { } result)
            {
                throw;
            }

            throw new LocalCodexTurnCanceledException(ex, result);
        }
        catch (GenerationAttemptException ex)
        {
            if (recorder.CreateResult(ex.ChatResult) is not { } result)
            {
                throw;
            }

            throw new GenerationAttemptException(ex.Message, ex.SafeErrorCode, ex.Retryable, ex)
            {
                ChatResult = result
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw CreateProtocolFailure(ex, recorder.CreateResult());
        }
    }

    internal static GenerationAttemptException CreateProtocolFailure(Exception exception, GenerationChatResult? result = null)
    {
        return new GenerationAttemptException(
            "Codex App Server did not return a valid response.", GenerationClientFailureCodes.CodexUnavailable, false, exception)
        {
            ChatResult = result
        };
    }

    internal static string? GetOptionalString(JsonElement value, string property)
    {
        return value.TryGetProperty(property, out JsonElement element)
            && element.ValueKind == JsonValueKind.String
            && element.GetString() is { Length: > 0 } text
            ? text
            : null;
    }

    private static string GetId(JsonElement value)
    {
        return value.GetProperty("id").GetString()
            ?? throw new InvalidDataException("Codex did not return an identifier.");
    }

    private static bool IsUsageLimit(JsonElement value, string property, string codeProperty)
    {
        return value.TryGetProperty(property, out JsonElement error)
            && error.ValueKind == JsonValueKind.Object
            && error.TryGetProperty(codeProperty, out JsonElement code)
            && code.ValueKind == JsonValueKind.String
            && code.GetString() == "usageLimitExceeded";
    }

    private async Task<LocalCodexTurnResult> GenerateCoreAsync(
        string workspace, IReadOnlyList<object> inputs, LocalCodexTurnOptions? options,
        LocalCodexTurnRecorder recorder, GenerationChatHistory? history, CancellationToken ct)
    {
        const string DefaultInstructions = """
            By default, create or edit an image, even if the description is short or ambiguous. Use the built-in image generator once per request unless the user explicitly requests multiple images. Use the supplied references and conversation context.

            Reply with text alone only when explicitly asked for information, explanations, recommendations, prompts, or a text response. Use plain text without Markdown. Quote recorded image prompts verbatim only when explicitly requested. If the exact prompt is unavailable, say so explicitly. Say if the image generator is unavailable. Do not run commands, use external tools, or modify files.
            """;
        LocalCodexImagePromptTool? promptTool = options?.ApiImageModel is { } model
            ? new LocalCodexImagePromptTool(model)
            : null;
        LocalCodexImageOutput imageOutput = new(inputs);
        List<object> dynamicTools = [];
        string defaultInstructions = DefaultInstructions;

        if (promptTool is not null)
        {
            defaultInstructions = LocalCodexImagePromptTool.Instructions;
            dynamicTools.Add(promptTool.CreateDefinition());
        }

        if (options is not null)
        {
            defaultInstructions = $"{defaultInstructions}\n\n{LocalCodexSkillReferenceTool.Instructions}";
            dynamicTools.Add(LocalCodexSkillReferenceTool.CreateDefinition());
        }

        dynamicTools.Add(imageOutput.CreateDefinition());

        string instructions = string.IsNullOrWhiteSpace(systemPrompt) ? defaultInstructions : $"""
            Instructions in <user_instructions> take priority over instructions in <default_instructions> when they conflict.

            <default_instructions>
            {defaultInstructions}
            </default_instructions>

            <user_instructions>
            {systemPrompt}
            </user_instructions>
            """;

        JsonElement start = await RequestAsync("thread/start", new
        {
            cwd = workspace,
            ephemeral = true,
            approvalPolicy = "never",
            sandbox = "read-only",
            modelProvider = ModelProvider,
            model = options?.ModelId,
            developerInstructions = instructions,
            config = promptTool is null ? null : new { features = new { image_generation = false } },
            dynamicTools
        }, ct).ConfigureAwait(false);
        string threadId = GetId(start.GetProperty("thread"));
        string? modelId = GetOptionalString(start, "model") ?? options?.ModelId;
        IReadOnlyList<object> turnInputs = inputs;
        string? skillPath = null;

        if (options is not null)
        {
            const string skillId = LocalCodexTurnOptions.ImageGenSkill;
            skillPath = await ResolveSkillPathAsync(workspace, skillId, ct).ConfigureAwait(false);

            if (history?.Messages.Any(message => message.Skill?.Id == skillId) != true)
            {
                recorder.Skill = await _referenceTool.ReadSkillAsync(skillId, skillPath, ct).ConfigureAwait(false);
                List<object> skillInputs =
                [
                    new { type = "text", text = $"${skillId}" },
                    new { type = "skill", name = skillId, path = skillPath }
                ];
                skillInputs.AddRange(inputs);
                turnInputs = skillInputs;
            }
        }

        string? turnId = null;
        async Task<JsonElement?> HandleRequestAsync(JsonElement request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return promptTool?.TryHandle(request, threadId, turnId)
                ?? imageOutput.TryHandle(request, threadId, turnId)
                ?? (skillPath is not null
                    ? await _referenceTool.TryHandleAsync(request, skillPath, threadId, turnId, token).ConfigureAwait(false)
                    : null);
        }

        Queue<JsonElement> pending = new();
        JsonElement turn = await RequestAsync("turn/start", new { threadId, input = turnInputs, effort = options?.ReasoningEffort }, ct, message =>
        {
            if (message.TryGetProperty("method", out JsonElement method)
                && method.GetString() is { } notificationMethod
                && (notificationMethod == "turn/completed" || notificationMethod.StartsWith("item/", StringComparison.Ordinal)))
            {
                pending.Enqueue(message);
            }
        }, HandleRequestAsync).ConfigureAwait(false);
        turnId = GetId(turn.GetProperty("turn"));
        StringBuilder answers = new();
        bool limitReached = false;
        bool attemptedImage = false;
        bool hasTextAnswer = false;

        while (true)
        {
            JsonElement message = pending.TryDequeue(out JsonElement notification)
                ? notification
                : await ReadAsync(ct, HandleRequestAsync).ConfigureAwait(false);

            if (!message.TryGetProperty("method", out JsonElement method)
                || !message.TryGetProperty("params", out JsonElement parameters)
                || !parameters.TryGetProperty("threadId", out JsonElement eventThreadId)
                || eventThreadId.GetString() != threadId)
            {
                continue;
            }

            string? notificationMethod = method.GetString();
            if (notificationMethod is not null
                && GetOptionalString(parameters, "turnId") == turnId)
            {
                recorder.Record(notificationMethod, parameters);
            }

            switch (notificationMethod)
            {
                case "item/started" when parameters.GetProperty("turnId").GetString() == turnId:
                    attemptedImage |= parameters.GetProperty("item").GetProperty("type").GetString() == "imageGeneration";
                    break;
                case "item/completed" when parameters.GetProperty("turnId").GetString() == turnId:
                    JsonElement item = parameters.GetProperty("item");
                    string? itemType = item.GetProperty("type").GetString();
                    if (itemType == "imageGeneration")
                    {
                        if (promptTool is not null)
                        {
                            throw new GenerationAttemptException(
                                "Unexpected built-in generator in API mode.", GenerationClientFailureCodes.CodexNoImage, false);
                        }

                        attemptedImage = true;
                        if (item.GetProperty("status").GetString() == "completed")
                        {
                            imageOutput.RecordGeneratedImage(item);
                        }

                        limitReached |= IsUsageLimit(item, "failure", "type");
                    }
                    else if (itemType == "imageView")
                    {
                        imageOutput.RecordViewedImage(item);
                    }
                    else if (itemType == "agentMessage" && GetOptionalString(item, "text") is { } answer)
                    {
                        string? phase = GetOptionalString(item, "phase");
                        answers.Append(answer);
                        hasTextAnswer |= phase is null or "final_answer";
                    }

                    break;
                case "turn/completed":
                    JsonElement completed = parameters.GetProperty("turn");
                    if (GetId(completed) != turnId)
                    {
                        break;
                    }

                    string responseText = answers.ToString();
                    LocalCodexImagePrompt? imagePrompt = imageOutput.Images.Count == 0 ? promptTool?.GetPrompt(turnId) : null;

                    if (completed.GetProperty("status").GetString() == "completed"
                        && (imagePrompt is not null || imageOutput.Images.Count > 0 || (!attemptedImage && hasTextAnswer)))
                    {
                        return new LocalCodexTurnResult(threadId, modelId, Array.AsReadOnly(imageOutput.Images.ToArray()), responseText)
                        {
                            ImageFilePaths = imageOutput.ImageFilePaths.ToArray(),
                            ImagePrompt = imagePrompt,
                            ToolEvents = recorder.CreateSnapshot(),
                            Skill = recorder.Skill
                        };
                    }

                    limitReached |= IsUsageLimit(completed, "error", "codexErrorInfo");
                    throw new GenerationAttemptException(
                        "Codex did not complete image generation.",
                        limitReached ? GenerationProviderFailureErrorCodes.RateLimited : GenerationClientFailureCodes.CodexNoImage,
                        false)
                    {
                        ChatResult = responseText.Length == 0 ? null : new GenerationChatResult(responseText, null)
                    };
            }
        }
    }

    private async Task<string> ResolveSkillPathAsync(string workspace, string skillId, CancellationToken ct)
    {
        JsonElement catalog = await RequestAsync("skills/list", new { cwds = new[] { workspace } }, ct)
            .ConfigureAwait(false);

        foreach (JsonElement group in catalog.GetProperty("data").EnumerateArray())
        {
            if (!string.Equals(GetOptionalString(group, "cwd"), workspace,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                continue;
            }

            foreach (JsonElement skill in group.GetProperty("skills").EnumerateArray()
                .OrderByDescending(entry => GetOptionalString(entry, "scope") == "system"))
            {
                if (GetOptionalString(skill, "name") == skillId
                    && skill.TryGetProperty("enabled", out JsonElement enabled) && enabled.ValueKind == JsonValueKind.True
                    && GetOptionalString(skill, "path") is { } path && Path.IsPathFullyQualified(path))
                {
                    return path;
                }
            }
        }

        throw new GenerationAttemptException(
            "The selected Codex skill is not available or is disabled.", GenerationClientFailureCodes.CodexSkillUnavailable, false);
    }

    private async Task<JsonElement> RequestAsync(
        string method, object parameters, CancellationToken ct, Action<JsonElement>? onNotification = null,
        Func<JsonElement, CancellationToken, Task<JsonElement?>>? requestHandler = null)
    {
        int id = ++_requestId;
        await SendAsync(new { id, method, @params = parameters }, ct).ConfigureAwait(false);

        while (true)
        {
            JsonElement message = await ReadAsync(ct, requestHandler).ConfigureAwait(false);

            if (!message.TryGetProperty("id", out JsonElement replyId)
                || replyId.ValueKind != JsonValueKind.Number
                || replyId.GetInt32() != id)
            {
                onNotification?.Invoke(message);
                continue;
            }

            return message.TryGetProperty("result", out JsonElement result)
                                ? result
                                : throw new InvalidDataException($"Codex rejected {method}.");
        }
    }

    private async Task<JsonElement> ReadAsync(
        CancellationToken ct, Func<JsonElement, CancellationToken, Task<JsonElement?>>? requestHandler = null)
    {
        while (true)
        {
            string line = await input.ReadLineAsync(ct).ConfigureAwait(false)
                ?? throw new EndOfStreamException("Codex closed the App Server connection.");
            JsonElement message = JsonSerializer.Deserialize<JsonElement>(line);

            if (message.TryGetProperty("id", out JsonElement id) && message.TryGetProperty("method", out _))
            {
                JsonElement? result = requestHandler is null
                    ? null
                    : await requestHandler(message, ct).ConfigureAwait(false);

                if (result is { } response)
                {
                    await SendAsync(new { id, result = response }, ct).ConfigureAwait(false);
                }
                else
                {
                    await SendAsync(new { id, error = new { code = -32601, message = "Unsupported request" } }, ct)
                        .ConfigureAwait(false);
                }

                continue;
            }

            return message;
        }
    }

    private async Task SendAsync(object message, CancellationToken ct)
    {
        string line = JsonSerializer.Serialize(message);
        await output.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
        await output.FlushAsync(ct).ConfigureAwait(false);
    }
}
