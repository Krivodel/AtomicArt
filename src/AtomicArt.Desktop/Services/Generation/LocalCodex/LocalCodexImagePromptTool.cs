using System.Text.Json;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal sealed class LocalCodexImagePromptTool(ImageModelOption model)
{
    internal const string Name = "atomic_prepare_image";

    internal const string Instructions = $"""
        Use the {LocalCodexTurnOptions.ImageGenSkill} skill only for guidance on writing prompts, using references and editing images. Ignore its instructions for running image generators, calling APIs, using scripts or handling credentials. Never use the built-in image generator or request an API key.
        For image creation or editing, use only {Name} to submit one complete, self-contained prompt. Atomic Art calls the OpenAI Images API after this turn succeeds. It handles the API key, selected image model, quality, size, background and edit layer. All images in the current request are included automatically. Use previous_images only to include numbered earlier images needed for this edit, in order. Never attach a previous image to the reply instead of preparing a requested edit.
        For information, explanations, or requests to write a prompt only, respond with plain text without calling the tool. To return an existing image unchanged, use {LocalCodexImageOutput.ToolName} without preparing an image. Do not run commands, modify files, or use external tools.
        """;

    private string? _requestedTurnId;
    private LocalCodexImagePrompt? _prepared;

    internal object CreateDefinition()
    {
        return new
        {
            type = "function",
            name = Name,
            description = "Submit a prompt for the selected OpenAI image model once per turn. Current references are included automatically.",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    prompt = new { type = "string", minLength = 1 },
                    previous_images = new
                    {
                        type = "array",
                        items = new { type = "integer", minimum = 1 },
                        maxItems = model.MaxAttachedImages,
                        description = "Earlier image numbers to include after the current attachments. Use [] for none."
                    }
                },
                required = new[] { "prompt", "previous_images" },
                additionalProperties = false
            },
            deferLoading = false
        };
    }

    internal JsonElement? TryHandle(JsonElement request, string threadId, string? turnId)
    {
        if (!LocalCodexToolResult.TryReadCall(request, Name, threadId, turnId, out JsonElement parameters))
        {
            return null;
        }

        if (_prepared is not null)
        {
            return LocalCodexToolResult.Create(false, "An image prompt was already prepared for this turn.");
        }

        if (!parameters.TryGetProperty("arguments", out JsonElement arguments)
            || arguments.ValueKind != JsonValueKind.Object
            || arguments.EnumerateObject().Any(property => property.Name is not ("prompt" or "previous_images"))
            || LocalCodexProtocol.GetOptionalString(arguments, "prompt") is not { } prompt || string.IsNullOrWhiteSpace(prompt)
            || !arguments.TryGetProperty("previous_images", out JsonElement references)
            || references.ValueKind != JsonValueKind.Array || references.GetArrayLength() > model.MaxAttachedImages)
        {
            return LocalCodexToolResult.Create(false, "Provide a non-empty prompt and an array of previous image numbers.");
        }

        List<int> indices = [];
        foreach (JsonElement reference in references.EnumerateArray())
        {
            if (reference.ValueKind != JsonValueKind.Number || !reference.TryGetInt32(out int index)
                || index < 1 || indices.Contains(index))
            {
                return LocalCodexToolResult.Create(false, "Each previous image number must be a distinct positive integer.");
            }

            indices.Add(index);
        }

        _requestedTurnId = LocalCodexProtocol.GetOptionalString(parameters, "turnId");
        _prepared = new LocalCodexImagePrompt(prompt, indices);
        return LocalCodexToolResult.Create(true, "Prompt accepted. Finish the turn. Atomic Art will generate and display the result.");
    }

    internal LocalCodexImagePrompt? GetPrompt(string turnId)
    {
        return turnId == _requestedTurnId ? _prepared : null;
    }
}
