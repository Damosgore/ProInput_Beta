using System.ComponentModel;
using System.Globalization;
namespace RLInputLab;

/// <summary>Runtime-switchable localisation. XAML binds to Loc.Instance["key"]; code uses Loc.T("key", args).</summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    public static readonly (string Code, string Name)[] Languages = [("fr", "Français"), ("en", "English")];

    string lang = "fr";
    public string Language
    {
        get => lang;
        set
        {
            var v = Languages.Any(l => l.Code == value) ? value : "en";
            if (v == lang) return;
            lang = v;
            CultureInfo.CurrentUICulture = new CultureInfo(v);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        }
    }

    public string this[string key] => Get(key);

    public string Get(string key)
    {
        var table = lang == "fr" ? Strings.Fr : Strings.En;
        if (table.TryGetValue(key, out var s)) return s;
        if (Strings.En.TryGetValue(key, out s)) return s;
        return "[" + key + "]";
    }

    public static string T(string key) => Instance.Get(key);
    public static string T(string key, params object[] args)
    {
        try { return string.Format(CultureInfo.CurrentCulture, Instance.Get(key), args); } catch (FormatException) { return Instance.Get(key); }
    }

    public static string DetectSystemLanguage() =>
        CultureInfo.InstalledUICulture.TwoLetterISOLanguageName.Equals("fr", StringComparison.OrdinalIgnoreCase) ? "fr" : "en";
}
