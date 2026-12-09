namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal sealed class LocalCodexTurnCanceledException : OperationCanceledException
{
    internal GenerationChatResult ChatResult { get; }

    internal LocalCodexTurnCanceledException(OperationCanceledException exception, GenerationChatResult result)
        : base(exception.Message, exception, exception.CancellationToken)
    {
        ChatResult = result ?? throw new ArgumentNullException(nameof(result));
    }
}
