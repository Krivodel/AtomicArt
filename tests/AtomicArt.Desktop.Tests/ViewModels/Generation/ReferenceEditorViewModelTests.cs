using FluentAssertions;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services.Generation.Editing;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Desktop.ViewModels.Generation;

namespace AtomicArt.Desktop.Tests.ViewModels.Generation;

public sealed class ReferenceEditorViewModelTests
{
    private static readonly ReferenceEditStroke Line = new(
        ReferenceEditTool.Brush, 10, SKColors.Blue, [new SKPoint(8, 24), new SKPoint(55, 24)]);

    [Theory]
    [InlineData(GenerationEditLayerKind.Mask, 0, 255)]
    [InlineData(GenerationEditLayerKind.Markup, 255, 0)]
    public async Task ApplyCommand_WithEraser_ReversesOnlyTheErasedArea(GenerationEditLayerKind kind, int drawn, int erased)
    {
        using ReferenceEditorViewModel editor = CreateEditor();
        await editor.OpenCommand.ExecuteAsync(null);
        editor.ModeIndex = (int)kind;
        editor.AddStrokeCommand.Execute(Line);
        editor.AddStrokeCommand.Execute(Line with { Tool = ReferenceEditTool.Eraser, Points = [new SKPoint(24, 24)] });

        await editor.ApplyCommand.ExecuteAsync(null);

        editor.IsOpen.Should().BeFalse();
        GenerationEditLayerDto layer = editor.AppliedLayer ?? throw new InvalidOperationException(editor.ErrorMessage);
        using SKBitmap result = SKBitmap.Decode(layer.Content);
        result.GetPixel(48, 24).Alpha.Should().Be((byte)drawn);
        result.GetPixel(24, 24).Alpha.Should().Be((byte)erased);
        result.GetPixel(24, 0).Alpha.Should().Be((byte)erased);
    }

    [Fact]
    public async Task SwitchMode_WithIndependentEdits_PreservesUndoAndRedoAndAppliesOnlySelectedLayer()
    {
        using ReferenceEditorViewModel editor = CreateEditor();
        await editor.OpenCommand.ExecuteAsync(null);
        editor.AddStrokeCommand.Execute(Line);
        editor.ModeIndex = (int)GenerationEditLayerKind.Markup;
        editor.Strokes.Should().BeEmpty();
        editor.UndoCommand.CanExecute(null).Should().BeFalse();
        editor.AddStrokeCommand.Execute(Line with { Tool = ReferenceEditTool.Arrow });
        editor.ClearCommand.Execute(null);
        editor.UndoCommand.Execute(null);
        editor.Strokes.Should().ContainSingle().Which.Tool.Should().Be(ReferenceEditTool.Arrow);

        editor.ModeIndex = (int)GenerationEditLayerKind.Mask;
        editor.UndoCommand.Execute(null);
        editor.Strokes.Should().BeEmpty();
        editor.RedoCommand.Execute(null);
        editor.Strokes.Should().ContainSingle().Which.Should().Be(Line);
        await editor.ApplyCommand.ExecuteAsync(null);

        editor.AppliedLayer?.Kind.Should().Be(GenerationEditLayerKind.Mask);
        await editor.OpenCommand.ExecuteAsync(null);
        editor.ClearCommand.Execute(null);
        editor.CloseCommand.Execute(null);
        editor.HasLayer.Should().BeTrue();
        await editor.OpenCommand.ExecuteAsync(null);
        editor.Strokes.Should().ContainSingle().Which.Should().Be(Line);
        editor.ClearCommand.Execute(null);
        await editor.ApplyCommand.ExecuteAsync(null);
        editor.HasLayer.Should().BeFalse();
    }

    [Theory]
    [InlineData(GenerationEditLayerKind.Mask)]
    [InlineData(GenerationEditLayerKind.Markup)]
    public async Task ApplyCommand_WhenEveryPixelWasErased_DoesNotSubmitBlankLayer(GenerationEditLayerKind kind)
    {
        using ReferenceEditorViewModel editor = CreateEditor();
        await editor.OpenCommand.ExecuteAsync(null);
        editor.ModeIndex = (int)kind;
        editor.AddStrokeCommand.Execute(Line);
        editor.AddStrokeCommand.Execute(Line with { Tool = ReferenceEditTool.Eraser, Width = 24 });

        await editor.ApplyCommand.ExecuteAsync(null);

        editor.IsOpen.Should().BeTrue();
        editor.HasLayer.Should().BeFalse();
        editor.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Editor.Empty));
    }

    [Fact]
    public async Task ApplyCommand_WithOpaqueMarkup_RejectsLayerAndKeepsEditorUsable()
    {
        using ReferenceEditorViewModel editor = CreateEditor();
        await editor.OpenCommand.ExecuteAsync(null);
        editor.ModeIndex = (int)GenerationEditLayerKind.Markup;
        editor.AddStrokeCommand.Execute(Line with { Width = 200 });

        await editor.ApplyCommand.ExecuteAsync(null);

        editor.ErrorMessage.Should().Be(TestLocalizationTextProvider.Default.Get(GenerationUiLocalizationKeys.Editor.MarkupOpaque));
        editor.CanEdit.Should().BeTrue();
        editor.UndoCommand.Execute(null);
        editor.HasErrorMessage.Should().BeFalse();
    }

    [Fact]
    public void ColorHex_WithPartialInput_KeepsLastValidColorUntilComplete()
    {
        using ReferenceEditorViewModel editor = CreateEditor();
        editor.ColorHex = "ce4007";
        editor.SelectedColor.Should().Be("#CE4007");
        editor.SelectedSwatch.Should().Be(-1);

        editor.ColorHex = "#z";

        editor.HasColorError.Should().BeTrue();
        editor.SelectedColor.Should().Be("#CE4007");
        editor.SelectedSwatch = 1;
        editor.ColorHex.Should().Be(ReferenceEditorViewModel.Colors[1]);
        editor.HasColorError.Should().BeFalse();
    }

    private static ReferenceEditorViewModel CreateEditor()
    {
        ReferenceEditorViewModel editor = new(new TestViewModelErrorHandler(), TestLocalizationTextProvider.Default);
        editor.SetReference(new AttachedImageViewModel(new AttachedImageDto(
            "source.png", GenerationImageContentTypes.Png, EncodedImageTestData.Create(64, 48, SKColors.White))));

        return editor;
    }
}
