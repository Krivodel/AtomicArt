namespace AtomicArt.Desktop.Resources;

public static class SettingsLocalizationKeys
{
    public const string Title = "Settings.Title";

    public static class Sections
    {
        public const string Connection = "Settings.Sections.Connection";
        public const string Models = "Settings.Sections.Models";
        public const string Appearance = "Settings.Sections.Appearance";
        public const string References = "Settings.Sections.References";
        public const string StorageAndPerformance =
            "Settings.Sections.StorageAndPerformance";
    }

    public static class Connection
    {
        public const string Server = "Settings.Connection.Server";
        public const string Google = "Settings.Connection.Google";
        public const string OpenAI = "Settings.Connection.OpenAI";
        public const string OpenRouter = "Settings.Connection.OpenRouter";
        public const string ApiKey = "Settings.Connection.ApiKey";
        public const string ManagementKey = "Settings.Connection.ManagementKey";
    }

    public static class Language
    {
        public const string Label = "Settings.Language.Label";
        public const string SearchPlaceholder =
            "Settings.Language.SearchPlaceholder";
    }

    public static class ApiBaseAddress
    {
        public const string Label = "Settings.ApiBaseAddress.Label";
        public const string Placeholder = "Settings.ApiBaseAddress.Placeholder";
        public const string Invalid = "Settings.ApiBaseAddress.Invalid";
    }

    public static class GoogleApiKey
    {
        public const string Label = "Settings.GoogleApiKey.Label";
    }

    public static class OpenAIApiKey
    {
        public const string Label = "Settings.OpenAIApiKey.Label";
    }

    public static class OpenRouterApiKey
    {
        public const string Label = "Settings.OpenRouterApiKey.Label";
    }

    public static class OpenRouterManagementKey
    {
        public const string Label = "Settings.OpenRouterManagementKey.Label";
    }

    public static class GenerationModels
    {
        public const string Label = "Settings.GenerationModels.Label";
        public const string Model = "Settings.GenerationModels.Model";
        public const string Direct = "Settings.GenerationModels.Direct";
    }

    public static class LocalCodex
    {
        public const string Title = "Settings.LocalCodex.Title";
        public const string Folder = "Settings.LocalCodex.Folder";
        public const string SystemPrompt = "Settings.LocalCodex.SystemPrompt";
        public const string Check = "Settings.LocalCodex.Check";
        public const string Connected = "Settings.LocalCodex.Connected";
        public const string Unavailable = "Settings.LocalCodex.Unavailable";
        public const string SignInRequired = "Settings.LocalCodex.SignInRequired";
        public const string NoImage = "Settings.LocalCodex.NoImage";
    }

    public static class Appearance
    {
        public const string ScaleLabel = "Settings.Appearance.ScaleLabel";
        public const string PromptTextSizeLabel =
            "Settings.Appearance.PromptTextSizeLabel";
        public const string ChatTextSizeLabel = "Settings.Appearance.ChatTextSizeLabel";
        public const string ConfirmDeletionLabel =
            "Settings.Appearance.ConfirmDeletionLabel";
    }

    public static class ImageViewer
    {
        public const string WindowLimitLabel = "Settings.ImageViewer.WindowLimitLabel";
    }

    public static class GpuCache
    {
        public const string Label = "Settings.GpuCache.Label";
        public const string RestartNotice = "Settings.GpuCache.RestartNotice";
        public const string MegabytesFormat = "Settings.GpuCache.MegabytesFormat";
    }

    public static class SaveReferences
    {
        public const string Label = "Settings.SaveReferences.Label";
    }

    public static class AlwaysCopyPixels
    {
        public const string Label = "Settings.AlwaysCopyPixels.Label";
    }

    public static class ReferenceCompressionFormats
    {
        public const string Label = "Settings.ReferenceCompressionFormats.Label";
    }

    public static class DataRoot
    {
        public const string Label = "Settings.DataRoot.Label";
        public const string PickerTitle = "Settings.DataRoot.PickerTitle";
        public const string InitialSelectionMessage =
            "Settings.DataRoot.InitialSelectionMessage";
        public const string Preparing = "Settings.DataRoot.Preparing";
        public const string Copying = "Settings.DataRoot.Copying";
        public const string Verifying = "Settings.DataRoot.Verifying";
        public const string Switching = "Settings.DataRoot.Switching";
        public const string Cleaning = "Settings.DataRoot.Cleaning";
        public const string Completed = "Settings.DataRoot.Completed";
        public const string MigrationFailed = "Settings.DataRoot.MigrationFailed";
        public const string CleanupFailed = "Settings.DataRoot.CleanupFailed";
    }
}
