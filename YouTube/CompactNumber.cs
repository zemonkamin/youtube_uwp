using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace YouTube
{
    // "1,2 mi", "12.3M", "123\u4E07": long numbers shortened the way YouTube writes them in each language.
    internal static class CompactNumber
    {
        // Decimal separator | group separator | digit zero | then, from each power of ten on:
        // power ~ power of the divisor (0 = written in full) ~ text before ~ text after.
        private static readonly Dictionary<string, string> Formats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "af", ",|\u00A0|0|3~3~~\u00A0k|6~6~~\u00A0m|9~9~~\u00A0mjd" },
            { "az", ",|.|0|3~3~~K|6~6~~\u00A0mln|9~9~~\u00A0mlrd" },
            { "id", ",|.|0|3~3~~\u00A0rb|6~6~~\u00A0jt|9~9~~\u00A0M" },
            { "ms", ".|,|0|3~3~~K|6~6~~J|9~9~~B" },
            { "bs", ",|.|0|3~3~~\u00A0hilj.|6~6~~\u00A0mil.|9~9~~\u00A0mlrd." },
            { "ca", ",|.|0|3~3~~\u00A0k|6~6~~\u00A0M|10~9~~\u00A0kM" },
            { "cs", ",|\u00A0|0|3~3~~\u00A0tis.|6~6~~\u00A0mil.|9~9~~\u00A0mld." },
            { "da", ",|.|0|3~3~~\u00A0t|6~6~~\u00A0mio.|9~9~~\u00A0mia." },
            { "de", ",|.|0|3~0~~|6~6~~\u00A0Mio.|9~9~~\u00A0Mrd." },
            { "et", ",|\u00A0|0|3~3~~\u00A0tuh|6~6~~\u00A0mln|9~9~~\u00A0mld" },
            { "en-IN", ".|,|0|3~3~~K|5~5~~L|7~7~~Cr|10~10~~KCr" },
            { "en-GB", ".|,|0|3~3~~k|6~6~~m|9~9~~bn" },
            { "en", ".|,|0|3~3~~K|6~6~~M|9~9~~B" },
            { "es", ",|.|0|3~3~~\u00A0mil|6~6~~\u00A0M|10~9~~\u00A0mil\u00A0M" },
            { "es-419", ".|,|0|3~3~~\u00A0K|4~3~~\u00A0k|6~6~~\u00A0M|10~9~~\u00A0mil\u00A0M" },
            { "es-US", ".|,|0|3~3~~\u00A0K|6~6~~\u00A0M|10~9~~\u00A0mil\u00A0M" },
            { "eu", ",|.|0|3~0~~|6~6~~\u00A0M" },
            { "fil", ".|,|0|3~3~~K|6~6~~M|9~9~~B" },
            { "fr", ",|\u202F|0|3~3~~\u00A0k|6~6~~\u00A0M|9~9~~\u00A0Md" },
            { "fr-CA", ",|\u00A0|0|3~3~~\u00A0k|6~6~~\u00A0M|9~9~~\u00A0G" },
            { "gl", ",|.|0|3~0~~|6~6~~\u00A0M" },
            { "hr", ",|.|0|3~3~~\u00A0tis.|6~6~~\u00A0mil.|9~9~~\u00A0mlr." },
            { "zu", ".|,|0|3~3~~K|6~6~~M|9~9~~B" },
            { "is", ",|.|0|3~3~~\u00A0\u00FE.|6~6~~\u00A0m.|9~9~~\u00A0ma." },
            { "it", ",|.|0|3~3~~K|6~6~~\u00A0Mln|9~9~~\u00A0Mld" },
            { "sw", ".|,|0|3~3~elfu\u00A0~|6~6~~M|9~9~~B" },
            { "lv", ",|\u00A0|0|3~3~~\u00A0t\u016Bkst.|6~6~~\u00A0milj.|9~9~~\u00A0mljrd." },
            { "lt", ",|\u00A0|0|3~3~~\u00A0t\u016Bkst.|6~6~~\u00A0mln.|9~9~~\u00A0mlrd." },
            { "hu", ",|\u00A0|0|3~3~~\u00A0E|6~6~~\u00A0M|9~9~~\u00A0Mrd" },
            { "nl", ",|.|0|3~3~~K|6~6~~\u00A0mln.|9~9~~\u00A0mld." },
            { "no", ",|\u00A0|0|3~3~~k|6~6~~\u00A0mill.|9~9~~\u00A0mrd." },
            { "uz", ",|\u00A0|0|3~3~~\u00A0ming|6~6~~\u00A0mln|9~9~~\u00A0mlrd" },
            { "pl", ",|\u00A0|0|3~3~~\u00A0tys.|6~6~~\u00A0mln|9~9~~\u00A0mld" },
            { "pt-PT", ",|\u00A0|0|3~3~~\u00A0mil|6~6~~\u00A0M|9~9~~\u00A0mM" },
            { "pt", ",|.|0|3~3~~\u00A0mil|6~6~~\u00A0mi|9~9~~\u00A0bi" },
            { "ro", ",|.|0|3~3~~\u00A0K|6~6~~\u00A0mil.|9~9~~\u00A0mld." },
            { "sq", ",|\u00A0|0|3~3~~\u00A0mij\u00EB|6~6~~\u00A0mln|9~9~~\u00A0mld" },
            { "sk", ",|\u00A0|0|3~3~~\u00A0tis.|6~6~~\u00A0mil.|9~9~~\u00A0mld." },
            { "sl", ",|.|0|3~3~~\u00A0tis.|6~6~~\u00A0mio.|9~9~~\u00A0mrd." },
            { "sr-Latn", ",|.|0|3~3~~\u00A0hilj.|6~6~~\u00A0mil.|9~9~~\u00A0mlrd." },
            { "fi", ",|\u00A0|0|3~3~~\u00A0t.|6~6~~\u00A0milj.|9~9~~\u00A0mrd." },
            { "sv", ",|\u00A0|0|3~3~~\u00A0tn|6~6~~\u00A0mn|9~9~~\u00A0md" },
            { "vi", ",|.|0|3~3~~\u00A0N|6~6~~\u00A0Tr|9~9~~\u00A0T" },
            { "tr", ",|.|0|3~3~~\u00A0B|6~6~~\u00A0Mn|9~9~~\u00A0Mr" },
            { "be", ",|\u00A0|0|3~3~~\u00A0\u0442\u044B\u0441.|6~6~~\u00A0\u043C\u043B\u043D|9~9~~\u00A0\u043C\u043B\u0440\u0434" },
            { "bg", ",|\u00A0|0|3~3~~\u00A0\u0445\u0438\u043B.|6~6~~\u00A0\u043C\u043B\u043D.|9~9~~\u00A0\u043C\u043B\u0440\u0434." },
            { "ky", ",|\u00A0|0|3~3~~\u00A0\u043C\u0438\u04A3|6~6~~\u00A0\u043C\u043B\u043D|9~9~~\u00A0\u043C\u043B\u0434" },
            { "kk", ",|\u00A0|0|3~3~~\u00A0\u043C\u044B\u04A3|5~3~~\u00A0\u043C.|6~6~~\u00A0\u043C\u043B\u043D|9~9~~\u00A0\u043C\u043B\u0440\u0434" },
            { "mk", ",|.|0|3~3~~\u00A0\u0438\u043B\u0458.|6~6~~\u00A0\u043C\u0438\u043B.|8~6~~\u00A0\u041C|9~9~~\u00A0\u043C\u0438\u043B\u0458." },
            { "mn", ".|,|0|3~3~~\u00A0\u043C\u044F\u043D|6~6~~\u00A0\u0441\u0430\u044F|9~9~~\u00A0\u0442\u044D\u0440\u0431\u0443\u043C" },
            { "ru", ",|\u00A0|0|3~3~~\u00A0\u0442\u044B\u0441.|6~6~~\u00A0\u043C\u043B\u043D|9~9~~\u00A0\u043C\u043B\u0440\u0434" },
            { "sr", ",|.|0|3~3~~\u00A0\u0445\u0438\u0459.|6~6~~\u00A0\u043C\u0438\u043B.|9~9~~\u00A0\u043C\u043B\u0440\u0434." },
            { "uk", ",|\u00A0|0|3~3~~\u00A0\u0442\u0438\u0441.|6~6~~\u00A0\u043C\u043B\u043D|9~9~~\u00A0\u043C\u043B\u0440\u0434" },
            { "el", ",|.|0|3~3~~\u00A0\u03C7\u03B9\u03BB.|6~6~~\u00A0\u03B5\u03BA.|9~9~~\u00A0\u03B4\u03B9\u03C3." },
            { "hy", ",|\u00A0|0|3~3~~\u00A0\u0570\u0566\u0580|6~6~~\u00A0\u0574\u056C\u0576|9~9~~\u00A0\u0574\u056C\u0580\u0564" },
            { "ne", ".|,|\u0966|3~3~~\u00A0\u0939\u091C\u093E\u0930|5~5~~\u00A0\u0932\u093E\u0916|7~7~~\u00A0\u0915\u0930\u094B\u0921|9~9~~\u00A0\u0905\u0930\u092C" },
            { "mr", ".|,|\u0966|3~3~~\u00A0\u0939|5~5~~\u00A0\u0932\u093E\u0916|7~7~~\u00A0\u0915\u094B\u091F\u0940|9~9~~\u00A0\u0905\u092C\u094D\u091C" },
            { "hi", ".|,|0|3~3~~\u00A0\u0939\u091C\u093C\u093E\u0930|5~5~~\u00A0\u0932\u093E\u0916|7~7~~\u00A0\u0915\u0970|9~9~~\u00A0\u0905\u0970" },
            { "as", ".|,|\u09E6|3~3~~\u00A0\u09B9\u09BE\u099C\u09BE\u09F0|5~5~~\u00A0\u09B2\u09BE\u0996|6~6~~\u00A0\u09A8\u09BF\u09AF\u09C1\u09A4|8~8~~\u00A0\u09A8\u09BF\u0983|9~9~~\u00A0\u09B6\u0983\u00A0\u0995\u09CB\u0983" },
            { "bn", ".|,|\u09E6|3~3~~\u00A0\u09B9\u09BE|5~5~~\u00A0\u09B2\u09BE|7~7~~\u00A0\u0995\u09CB|10~10~~\u09B6\u09A4\u00A0\u0995\u09CB" },
            { "pa", ".|,|0|3~3~~\u00A0\u0A39\u0A1C\u0A3C\u0A3E\u0A30|5~5~~\u00A0\u0A32\u0A71\u0A16|7~7~~\u00A0\u0A15\u0A30\u0A4B\u0A5C|9~9~~\u00A0\u0A05\u0A30\u0A2C" },
            { "gu", ".|,|0|3~3~~\u00A0\u0AB9\u0A9C\u0ABE\u0AB0|5~5~~\u00A0\u0AB2\u0ABE\u0A96|7~7~~\u00A0\u0A95\u0AB0\u0ACB\u0AA1|9~9~~\u00A0\u0A85\u0AAC\u0A9C" },
            { "or", ".|,|0|3~3~~\u0B39|6~6~~\u0B28\u0B3F|9~9~~\u0B2C\u0B3F" },
            { "ta", ".|,|0|3~3~~\u0B86|6~6~~\u0BAE\u0BBF|9~9~~\u0BAA\u0BBF" },
            { "te", ".|,|0|3~3~~\u0C35\u0C47|6~6~~\u0C2E\u0C3F|9~9~~\u0C2C\u0C3F" },
            { "kn", ".|,|0|3~3~~\u0CB8\u0CBE|6~6~~\u0CAE\u0CBF|9~9~~\u0CAC\u0CBF" },
            { "ml", ".|,|0|3~3~~K|6~6~~M|9~9~~B" },
            { "si", ".|,|0|3~3~\u0DAF~|6~6~\u0DB8\u0DD2~|9~9~\u0DB6\u0DD2~" },
            { "th", ".|,|0|3~3~~K|6~6~~M|9~9~~B" },
            { "lo", ",|.|0|3~3~~\u00A0\u0E9E\u0EB1\u0E99|6~6~~\u00A0\u0EA5\u0EC9\u0EB2\u0E99|9~9~~\u00A0\u0E95\u0EB7\u0EC9" },
            { "my", ".|,|\u1040|3~3~~\u00A0\u1011\u1031\u102C\u1004\u103A|4~4~~\u00A0\u101E\u1031\u102C\u1004\u103A\u1038|5~5~~\u00A0\u101E\u102D\u1014\u103A\u1038|6~6~~\u00A0\u101E\u1014\u103A\u1038|7~7~~\u00A0\u1000\u102F\u100B\u1031|9~7~~\u00A0\u100B\u1031|10~10~\u100B\u1031\u00A0~\u00A0\u1011" },
            { "ka", ",|\u00A0|0|3~3~~\u00A0\u10D0\u10D7.|6~6~~\u00A0\u10DB\u10DA\u10DC.|9~9~~\u00A0\u10DB\u10DA\u10E0\u10D3." },
            { "am", ".|,|0|3~3~~\u00A0\u123A|6~6~~\u00A0\u121A|9~9~~\u00A0\u1262" },
            { "km", ".|,|0|3~3~~\u1796\u17B6\u1793\u17CB|4~3~~\u00A0\u1796\u17B6\u1793\u17CB|6~6~~\u00A0\u179B\u17B6\u1793|9~9~~\u00A0\u1794\u17CA\u17B8\u179B\u17B6\u1793" },
            { "zh-CN", ".|,|0|3~0~~|4~4~~\u4E07|8~8~~\u4EBF" },
            { "zh-TW", ".|,|0|3~0~~|4~4~~\u842C|8~8~~\u5104" },
            { "zh-HK", ".|,|0|3~3~~K|6~6~~M|9~9~~B" },
            { "ja", ".|,|0|3~0~~|4~4~~\u4E07|8~8~~\u5104" },
            { "ko", ".|,|0|3~3~~\uCC9C|4~4~~\uB9CC|8~8~~\uC5B5" },
        };

        internal static string Format(ulong value)
        {
            string format;
            if (!Formats.TryGetValue(Localization.EffectiveYouTubeLanguageCode ?? string.Empty, out format)) format = Formats["en"];
            var parts = format.Split('|');
            var divisor = 0;
            string before = string.Empty, after = string.Empty;
            for (var i = 3; i < parts.Length; i++)
            {
                var step = parts[i].Split('~');
                if (value < Math.Pow(10, int.Parse(step[0], CultureInfo.InvariantCulture))) break;
                divisor = int.Parse(step[1], CultureInfo.InvariantCulture);
                before = step[2];
                after = step[3];
            }
            if (divisor == 0) return ToDigits(Group(value, parts[1]), parts[2][0]);

            // One decimal below ten, as in "1,2 mi" and "12 mi". Cut, not rounded: a count is never shown before it is reached.
            var tenths = (ulong)(value / (decimal)Math.Pow(10, divisor - 1));
            var number = tenths < 100 && tenths % 10 != 0
                ? tenths / 10 + parts[0] + tenths % 10 : Group(tenths / 10, parts[1]);
            return before + ToDigits(number, parts[2][0]) + after;
        }

        // "1.234.567", with the separators and digits of the language.
        internal static string FormatFull(ulong value)
        {
            string format;
            if (!Formats.TryGetValue(Localization.EffectiveYouTubeLanguageCode ?? string.Empty, out format)) format = Formats["en"];
            var parts = format.Split('|');
            var text = value < 10000 && value >= 1000
                ? value / 1000 + parts[1] + (value % 1000).ToString("000", CultureInfo.InvariantCulture) : Group(value, parts[1]);
            return ToDigits(text, parts[2][0]);
        }

        private static string Group(ulong value, string separator)
        {
            var text = value.ToString(CultureInfo.InvariantCulture);
            // Most languages do not separate four digits here.
            if (text.Length < 5) return text;
            var result = new StringBuilder(text);
            for (var i = text.Length - 3; i > 0; i -= 3) result.Insert(i, separator);
            return result.ToString();
        }

        private static string ToDigits(string number, char zero)
        {
            if (zero == '0') return number;
            var result = new StringBuilder(number);
            for (var i = 0; i < result.Length; i++)
                if (result[i] >= '0' && result[i] <= '9') result[i] = (char)(zero + result[i] - '0');
            return result.ToString();
        }
    }
}
