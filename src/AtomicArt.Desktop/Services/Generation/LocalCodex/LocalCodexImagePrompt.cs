namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal sealed record LocalCodexImagePrompt(string Prompt, IReadOnlyList<int> PreviousImages);
