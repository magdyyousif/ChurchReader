using System.Text;

namespace ChurchReader.Server.Data.Search;

public static class ArabicTextNormalizer
{
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length);
        var prevSpace = false;

        foreach (var ch in input)
        {
            // Strip Tatweel / Kashida (U+0640) and Arabic diacritics/tashkeel marks
            if (ch == '\u0640' ||
                (ch >= '\u0610' && ch <= '\u061A') ||
                (ch >= '\u064B' && ch <= '\u065F') ||
                ch == '\u0670' ||
                (ch >= '\u06D6' && ch <= '\u06ED'))
            {
                continue;
            }

            var mapped = ch switch
            {
                '\u0622' or '\u0623' or '\u0625' or '\u0671' => '\u0627', // آ أ إ ٱ -> ا
                '\u0629' => '\u0647', // ة -> ه
                '\u0649' => '\u064A', // ى -> ي
                '\u0624' => '\u0648', // ؤ -> و
                '\u0626' => '\u064A', // ئ -> ي
                _ => ch
            };

            if (char.IsWhiteSpace(mapped))
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(mapped);
                prevSpace = false;
            }
        }

        return sb.ToString().Trim();
    }
}
