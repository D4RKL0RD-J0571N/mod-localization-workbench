using System.IO;
using System.Text.Json;

namespace ModTranslator.Host.Desktop.Rpc;

public sealed partial class JsonRpcDispatcher
{
    #region App Settings & Community i18n Handlers

    private static AppUserSettings GetAppSettings() => AppSettingsStore.Load();

    private static AppUserSettings SaveAppSettings(JsonElement p)
    {
        AppUserSettings next = Deserialize<AppUserSettings>(p);
        return AppSettingsStore.Save(next);
    }

    private static AppUserSettings ResetAppSettings() => AppSettingsStore.Reset();

    private static object ListExternalLocales() => new
    {
        localesDir = AppLocaleRegistry.GetUserLocalesDir(),
        locales = AppLocaleRegistry.ListExternalLocales()
    };

    private static object LoadExternalLocale(JsonElement p)
    {
        string code = GetString(p, "code");
        var loaded = AppLocaleRegistry.LoadExternalLocale(code);
        if (loaded is null)
            return new { found = false, code };

        return new { found = true, meta = loaded.Value.Meta, strings = loaded.Value.Strings };
    }

    private static object ExportLocaleTemplate(JsonElement p)
    {
        Dictionary<string, string> baseStrings = new(StringComparer.Ordinal);
        if (p.TryGetProperty("strings", out JsonElement strEl) && strEl.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in strEl.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                    baseStrings[prop.Name] = prop.Value.GetString() ?? string.Empty;
            }
        }

        string path = AppLocaleRegistry.ExportTemplate(baseStrings);
        return new { path, localesDir = Path.GetDirectoryName(path)! };
    }

    private static object ImportExternalLocaleFile()
    {
        string? selected = RunFileDialog(false, "UI Locale Bundle (*.json)|*.json");
        if (string.IsNullOrEmpty(selected))
            return new { cancelled = true };

        ExternalLocaleInfo installed = AppLocaleRegistry.InstallLocaleFile(selected);
        return new
        {
            cancelled = false,
            installed,
            localesDir = AppLocaleRegistry.GetUserLocalesDir(),
            locales = AppLocaleRegistry.ListExternalLocales()
        };
    }

    #endregion
}
