using System.Windows;
using FrameForge.Domain.Enums;
using Microsoft.Win32;

namespace FrameForge.Desktop.Services;

public static class ThemeAndLocalizationManager
{
    private const string ThemePrefix = "DesignSystem/Tokens/Colors.";
    private const string BrandMarkPrefix = "DesignSystem/Brand/BrandMark.";
    private const string LangPrefix = "Localization/Strings.";

    public static void ApplyTheme(ThemePreference preference)
    {
        if (System.Windows.Application.Current is null) return;

        bool useDark = preference switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => IsSystemDarkMode()
        };

        string colorUri = useDark
            ? "DesignSystem/Tokens/Colors.Dark.xaml"
            : "DesignSystem/Tokens/Colors.Light.xaml";

        string markUri = useDark
            ? "DesignSystem/Brand/BrandMark.Dark.xaml"
            : "DesignSystem/Brand/BrandMark.Light.xaml";

        ReplaceMergedDictionary(ThemePrefix, new Uri(colorUri, UriKind.Relative));
        ReplaceMergedDictionary(BrandMarkPrefix, new Uri(markUri, UriKind.Relative));
    }

    public static void ApplyLanguage(LanguagePreference language)
    {
        if (System.Windows.Application.Current is null) return;

        string uri = language == LanguagePreference.English
            ? "Localization/Strings.en.xaml"
            : "Localization/Strings.vi.xaml";

        ReplaceMergedDictionary(LangPrefix, new Uri(uri, UriKind.Relative));
    }

    private static void ReplaceMergedDictionary(string prefix, Uri newSource)
    {
        var merged = System.Windows.Application.Current.Resources.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            if (merged[i].Source?.OriginalString.Contains(prefix, StringComparison.OrdinalIgnoreCase) == true)
            {
                merged.RemoveAt(i);
            }
        }
        merged.Add(new ResourceDictionary { Source = newSource });
    }

    private static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0;
            }
        }
        catch
        {
            // Default to light if registry unavailable
        }
        return false;
    }
}
