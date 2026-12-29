namespace AtomicArt.Desktop.Resources;

public static class GenerationUiLocalizationKeys
{
    public const string ImageDropLabel = "Generation.ImageDropLabel";

    public static class Prompt
    {
        public const string Placeholder = "Generation.Prompt.Placeholder";
    }

    public static class Actions
    {
        public const string Generate = "Generation.Actions.Generate";
        public const string GenerateWithPrice = "Generation.Actions.GenerateWithPrice";
        public const string PickImagesTitle = "Generation.Actions.PickImagesTitle";
        public const string Reset = "Generation.Actions.Reset";
    }

    public static class Attachments
    {
        public const string CounterFormat = "Generation.Attachments.CounterFormat";
        public const string Failed = "Generation.Attachments.Failed";
        public const string NoSlots = "Generation.Attachments.NoSlots";
    }

    public static class Temperature
    {
        public const string Label = "Generation.Temperature.Label";
        public const string ValueFormat = "Generation.Temperature.ValueFormat";
    }

    public static class Thinking
    {
        public const string Label = "Generation.Thinking.Label";
        public const string TextModel = "Generation.Thinking.TextModel";
        public const string None = "Generation.Thinking.None";
        public const string Minimal = "Generation.Thinking.Minimal";
        public const string Medium = "Generation.Thinking.Medium";
        public const string ExtraHigh = "Generation.Thinking.ExtraHigh";
        public const string Maximum = "Generation.Thinking.Maximum";
        public const string Ultra = "Generation.Thinking.Ultra";
    }

    public static class Skill
    {
        public const string Label = "Generation.Skill.Label";
        public const string ImageGen = "Generation.Skill.ImageGen";
        public const string Unavailable = "Generation.Skill.Unavailable";
    }

    public static class CodexImage
    {
        public const string Label = "Generation.CodexImage.Label";
        public const string BuiltIn = "Generation.CodexImage.BuiltIn";
        public const string Sunburst = "Generation.CodexImage.Sunburst";
        public const string Flare = "Generation.CodexImage.Flare";
    }

    public static class Editor
    {
        public const string Title = "Generation.Editor.Title";
        public const string Mask = "Generation.Editor.Mask";
        public const string Markup = "Generation.Editor.Markup";
        public const string Brush = "Generation.Editor.Brush";
        public const string Eraser = "Generation.Editor.Eraser";
        public const string Arrow = "Generation.Editor.Arrow";
        public const string Rectangle = "Generation.Editor.Rectangle";
        public const string Ellipse = "Generation.Editor.Ellipse";
        public const string Undo = "Generation.Editor.Undo";
        public const string Redo = "Generation.Editor.Redo";
        public const string Clear = "Generation.Editor.Clear";
        public const string Apply = "Generation.Editor.Apply";
        public const string Fit = "Generation.Editor.Fit";
        public const string BrushSize = "Generation.Editor.BrushSize";
        public const string Color = "Generation.Editor.Color";
        public const string MaskSize = "Generation.Editor.MaskSize";
        public const string MarkupSize = "Generation.Editor.MarkupSize";
        public const string MarkupOpaque = "Generation.Editor.MarkupOpaque";
        public const string Empty = "Generation.Editor.Empty";
    }

    public static class Quality
    {
        public const string Label = "Generation.Quality.Label";
        public const string Low = OptionPrefix + "Low";
        public const string Medium = OptionPrefix + "Medium";
        public const string High = OptionPrefix + "High";
        public const string ExtraHigh = OptionPrefix + "Xhigh";
        public const string Maximum = OptionPrefix + "Max";

        internal const string OptionPrefix = "Generation.Quality.";
    }

    public static class Complexity
    {
        public const string Label = "Generation.Complexity.Label";
        public const string Low = OptionPrefix + "Low";
        public const string Medium = OptionPrefix + "Medium";
        public const string High = OptionPrefix + "High";

        internal const string OptionPrefix = "Generation.Complexity.";
    }

    public static class Errors
    {
        public const string ApiUnavailable = "Generation.Errors.ApiUnavailable";
        public const string Failed = "Generation.Errors.Failed";
        public const string AuthenticationFailed =
            "Generation.Errors.AuthenticationFailed";
        public const string AuthorizationFailed =
            "Generation.Errors.AuthorizationFailed";
        public const string RateLimited = "Generation.Errors.RateLimited";
        public const string InvalidResponse = "Generation.Errors.InvalidResponse";
        public const string TimedOut = "Generation.Errors.TimedOut";
        public const string ProviderUnavailable =
            "Generation.Errors.ProviderUnavailable";
        public const string RequestRejected = "Generation.Errors.RequestRejected";
        public const string ResourceNotFound = "Generation.Errors.ResourceNotFound";
        public const string ProviderInternalError =
            "Generation.Errors.ProviderInternalError";
        public const string ConcurrencyLimitReached =
            "Generation.Errors.ConcurrencyLimitReached";
        public const string InvalidRequest = "Generation.Errors.InvalidRequest";
        public const string InvalidAttempt = "Generation.Errors.InvalidAttempt";
        public const string InvalidParameters = "Generation.Errors.InvalidParameters";
        public const string ResponseTooLarge = "Generation.Errors.ResponseTooLarge";
        public const string TransportInterrupted =
            "Generation.Errors.TransportInterrupted";
        public const string ModelNotFound = "Generation.Errors.ModelNotFound";
        public const string UnsupportedResolution =
            "Generation.Errors.UnsupportedResolution";
        public const string UnsupportedAspectRatio =
            "Generation.Errors.UnsupportedAspectRatio";
        public const string ModelRequestValidation =
            "Generation.Errors.ModelRequestValidation";
        public const string GoogleApiKeyMissing =
            "Generation.Errors.GoogleApiKeyMissing";
        public const string OpenAIApiKeyMissing =
            "Generation.Errors.OpenAIApiKeyMissing";
        public const string OpenRouterApiKeyMissing =
            "Generation.Errors.OpenRouterApiKeyMissing";
        public const string ModelCatalogLoadFailed =
            "Generation.Errors.ModelCatalogLoadFailed";
    }

    public static class Status
    {
        public const string Generated = "Generation.Status.Generated";
        public const string Generating = "Generation.Status.Generating";
    }
}
