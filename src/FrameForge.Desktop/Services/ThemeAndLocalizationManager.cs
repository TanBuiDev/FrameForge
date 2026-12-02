using System.Windows;
using FrameForge.Domain.Enums;
using Microsoft.Win32;

namespace FrameForge.Desktop.Services;

public static class ThemeAndLocalizationManager
{
    private const string ThemePrefix = "DesignSystem/Phaseframe/Colors.";
    private const string BrandMarkPrefix = "DesignSystem/Brand/BrandMark.";
    private const string LangPrefix = "Localization/Strings.";

    private static ThemePreference _currentPreference = ThemePreference.System;
    private static bool _systemEventsSubscribed;

    public static bool IsHighContrast => SystemParameters.HighContrast;
    public static bool IsReducedMotion => !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast;

    public static void ApplyTheme(ThemePreference preference)
    {
        _currentPreference = preference;
        EnsureSystemPreferenceListener();

        if (System.Windows.Application.Current is null) return;

        bool useDark = preference switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => IsSystemDarkMode()
        };

        string colorUri = useDark
            ? "DesignSystem/Phaseframe/Colors.Dark.xaml"
            : "DesignSystem/Phaseframe/Colors.Light.xaml";

        string markUri = useDark
            ? "DesignSystem/Brand/BrandMark.Dark.xaml"
            : "DesignSystem/Brand/BrandMark.Light.xaml";

        ReplaceMergedDictionaryInPlace(ThemePrefix, new Uri(colorUri, UriKind.Relative));
        ReplaceMergedDictionaryInPlace(BrandMarkPrefix, new Uri(markUri, UriKind.Relative));
    }

    public static void ApplyLanguage(LanguagePreference language)
    {
        if (System.Windows.Application.Current is null) return;

        string uri = language == LanguagePreference.English
            ? "Localization/Strings.en.xaml"
            : "Localization/Strings.vi.xaml";

        ReplaceMergedDictionaryInPlace(LangPrefix, new Uri(uri, UriKind.Relative));
    }

    public static void UnsubscribeSystemEvents()
    {
        if (!_systemEventsSubscribed) return;
        SystemEvents.UserPreferenceChanged -= OnSystemUserPreferenceChanged;
        _systemEventsSubscribed = false;
    }

    private static void EnsureSystemPreferenceListener()
    {
        if (_systemEventsSubscribed) return;
        SystemEvents.UserPreferenceChanged += OnSystemUserPreferenceChanged;
        _systemEventsSubscribed = true;
    }

    private static void OnSystemUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_currentPreference != ThemePreference.System) return;
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility))
            return;

        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ApplyTheme(ThemePreference.System));
    }

    private static void ReplaceMergedDictionaryInPlace(string prefix, Uri newSource)
    {
        var merged = System.Windows.Application.Current.Resources.MergedDictionaries;
        // Construct new dictionary before replacing old to avoid broken UI on load failure
        var newDict = new ResourceDictionary { Source = newSource };

        for (int i = 0; i < merged.Count; i++)
        {
            if (merged[i].Source?.OriginalString.Contains(prefix, StringComparison.OrdinalIgnoreCase) == true)
            {
                merged[i] = newDict;
                return;
            }
        }

        merged.Insert(0, newDict);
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
