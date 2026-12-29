namespace AtomicArt.Contracts.Generation;

public sealed record GenerationEditLayerDto(GenerationEditLayerKind Kind, byte[] Content);
