using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;

namespace AtomicArt.Desktop.Services;

public sealed class OpenAIApiKeySettingDefinition : IProviderCredentialSettingDefinition
{
    public const string KeyValue = "generation.openai.apiKey";
    public const string SecretNameValue = "OpenAIApiKey";

    public string Key => KeyValue;
    public int Order => 105;
    public string SecretName => SecretNameValue;
    public string DisplayNameKey => SettingsLocalizationKeys.Connection.ApiKey;
    public SettingsSection Section => SettingsSections.OpenAI;
    public string PlaceholderKey => SettingsLocalizationKeys.OpenAIApiKey.Label;
    public string ProviderId => GenerationProviderIds.OpenAI;
    public string MissingCredentialMessageKey => GenerationUiLocalizationKeys.Errors.OpenAIApiKeyMissing;
}
