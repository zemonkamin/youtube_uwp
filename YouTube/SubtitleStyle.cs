using System;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // How captions look, kept for every video. The choices follow YouTube's own caption options.
    internal static class SubtitleStyle
    {
        internal sealed class Choice
        {
            public string TitleKey;
            public string Value;
        }

        internal const string SizeKey = "SubtitleStyleSize";
        internal const string FontKey = "SubtitleStyleFont";
        internal const string ColorKey = "SubtitleStyleColor";
        internal const string BackColorKey = "SubtitleStyleBackColor";
        internal const string BackOpacityKey = "SubtitleStyleBackOpacity";

        private const string DefaultFont = "Segoe UI";

        internal static readonly string[] Sizes = { "50", "75", "100", "150", "200", "300" };
        internal static readonly string[] Opacities = { "0", "25", "50", "75", "100" };

        internal static readonly Choice[] Fonts =
        {
            new Choice { TitleKey = "SubtitleFontSans", Value = DefaultFont },
            new Choice { TitleKey = "SubtitleFontSerif", Value = "Georgia" },
            new Choice { TitleKey = "SubtitleFontMono", Value = "Consolas" },
            new Choice { TitleKey = "SubtitleFontCasual", Value = "Comic Sans MS" }
        };

        internal static readonly Choice[] ColorChoices =
        {
            new Choice { TitleKey = "ColorWhite", Value = "FFFFFF" },
            new Choice { TitleKey = "ColorYellow", Value = "FFFF00" },
            new Choice { TitleKey = "ColorGreen", Value = "00FF00" },
            new Choice { TitleKey = "ColorCyan", Value = "00FFFF" },
            new Choice { TitleKey = "ColorBlue", Value = "0000FF" },
            new Choice { TitleKey = "ColorMagenta", Value = "FF00FF" },
            new Choice { TitleKey = "ColorRed", Value = "FF0000" },
            new Choice { TitleKey = "ColorBlack", Value = "080808" }
        };

        internal static string Get(string key)
        {
            object value;
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out value))
            {
                var text = value as string;
                if (!string.IsNullOrEmpty(text)) return text;
            }
            switch (key)
            {
                case SizeKey: return "100";
                case FontKey: return DefaultFont;
                case ColorKey: return "FFFFFF";
                case BackColorKey: return "080808";
                default: return "75";
            }
        }

        internal static void Set(string key, string value)
        {
            ApplicationData.Current.LocalSettings.Values[key] = value;
        }

        internal static void Reset()
        {
            foreach (var key in new[] { SizeKey, FontKey, ColorKey, BackColorKey, BackOpacityKey })
                ApplicationData.Current.LocalSettings.Values.Remove(key);
        }

        internal static void Apply(Border box, TextBlock text, double baseSize)
        {
            text.FontSize = baseSize * ParseNumber(Get(SizeKey), 100) / 100.0;
            var font = Get(FontKey);
            if (text.FontFamily == null || text.FontFamily.Source != font) text.FontFamily = new FontFamily(font);
            SetBrush(text.Foreground as SolidColorBrush, ParseColor(Get(ColorKey), 255), brush => text.Foreground = brush);
            SetBrush(box.Background as SolidColorBrush,
                ParseColor(Get(BackColorKey), (byte)(ParseNumber(Get(BackOpacityKey), 75) * 255 / 100)),
                brush => box.Background = brush);
        }

        // This runs for every caption line: build a brush only when the colour changed.
        private static void SetBrush(SolidColorBrush current, Color color, Action<SolidColorBrush> assign)
        {
            if (current == null || current.Color != color) assign(new SolidColorBrush(color));
        }

        private static int ParseNumber(string text, int fallback)
        {
            int value;
            return int.TryParse(text, out value) ? value : fallback;
        }

        private static Color ParseColor(string hex, byte alpha)
        {
            int value;
            if (!int.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out value)) value = 0xFFFFFF;
            return Color.FromArgb(alpha, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
        }
    }
}
