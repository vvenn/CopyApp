using System.ComponentModel;
using System.Xml.Linq;

namespace CopyApp.Services;

/// <summary>
/// Loads standard .resw string resources (en-US, de-DE, ru-RU) and enables instant live language switching
/// across all WinUI 3 pages and the system tray context menu without restarting the app.
/// </summary>
public sealed class LocalizationService : INotifyPropertyChanged
{
    public static readonly IReadOnlyList<(string Tag, string NativeName)> SupportedLanguages = new[]
    {
        ("en-US", "English"),
        ("de-DE", "Deutsch"),
        ("ru-RU", "Русский")
    };

    private readonly Dictionary<string, Dictionary<string, string>> _catalog = new(StringComparer.OrdinalIgnoreCase);
    private string _currentLanguage = "en-US";

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<string>? LanguageChanged;

    public string CurrentLanguage => _currentLanguage;

    public LocalizationService(string? stringsRootDirectory = null)
    {
        var root = stringsRootDirectory ?? Path.Combine(AppContext.BaseDirectory, "Strings");
        LoadCatalog(root);
    }

    public string this[string key] => GetString(key);

    public string GetString(string key)
    {
        if (_catalog.TryGetValue(_currentLanguage, out var currentDict) &&
            currentDict.TryGetValue(key, out var val) &&
            !string.IsNullOrEmpty(val))
        {
            return val;
        }

        if (_catalog.TryGetValue("en-US", out var fallbackDict) &&
            fallbackDict.TryGetValue(key, out var fallbackVal))
        {
            return fallbackVal;
        }

        return key;
    }

    public string Format(string key, params object[] args)
    {
        var template = GetString(key);
        try
        {
            return string.Format(template, args);
        }
        catch
        {
            return template;
        }
    }

    public void SetLanguage(string languageTag)
    {
        var normalized = SupportedLanguages.Any(l => l.Tag.Equals(languageTag, StringComparison.OrdinalIgnoreCase))
            ? SupportedLanguages.First(l => l.Tag.Equals(languageTag, StringComparison.OrdinalIgnoreCase)).Tag
            : "en-US";

        if (string.Equals(_currentLanguage, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentLanguage = normalized;

        try
        {
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = normalized;
        }
        catch
        {
            // Ignore in unpackaged scenarios where PrimaryLanguageOverride may not apply.
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        LanguageChanged?.Invoke(this, normalized);
    }

    private void LoadCatalog(string stringsRoot)
    {
        foreach (var (tag, _) in SupportedLanguages)
        {
            var reswPath = Path.Combine(stringsRoot, tag, "Resources.resw");
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (File.Exists(reswPath))
            {
                var doc = XDocument.Load(reswPath);
                foreach (var data in doc.Descendants("data"))
                {
                    var name = data.Attribute("name")?.Value;
                    var value = data.Element("value")?.Value;
                    if (!string.IsNullOrWhiteSpace(name) && value is not null)
                    {
                        dict[name] = value;
                    }
                }
            }

            _catalog[tag] = dict;
        }
    }
}
