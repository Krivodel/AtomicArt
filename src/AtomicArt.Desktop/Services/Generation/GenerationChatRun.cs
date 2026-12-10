namespace AtomicArt.Desktop.Services.Generation;

public sealed class GenerationChatRun
{
    public Guid Id { get; } = Guid.NewGuid();
    public Task<GenerationChatResult?> Completion => _completion.Task;
    internal int Ordinal { get; init; }

    private readonly TaskCompletionSource<GenerationChatResult?> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GenerationChatRun()
    {
    }

    internal GenerationChatRun(Guid id)
    {
        Id = id;
    }

    internal IReadOnlyList<Guid> GetResultCardIds()
    {
        int count = Completion.IsCompletedSuccessfully ? Completion.Result?.GetImages().Count ?? 0 : 0;

        return Enumerable.Range(0, Math.Max(1, count)).Select(index => GenerationImageIdentity.Create(Id, index)).ToArray();
    }

    internal void Complete(GenerationChatResult? result)
    {
        _completion.TrySetResult(result);
    }
}
