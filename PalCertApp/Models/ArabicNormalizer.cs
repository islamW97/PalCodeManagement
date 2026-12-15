using System.Globalization;
using System.Text;

namespace PostalCode.Models
{
    public static class ArabicNormalizer
    {
        public static string Normalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;

            var normalized =
                text.Normalize(NormalizationForm.FormD);

            var chars =
                normalized
                .Where(c =>
                    CharUnicodeInfo.GetUnicodeCategory(c)
                    != UnicodeCategory.NonSpacingMark)
                .ToArray();

            var result =
                new string(chars);

            result =
                result
                .Replace("أ", "ا")
                .Replace("إ", "ا")
                .Replace("آ", "ا")
                .Replace("ة", "ه")
                .Replace("ى", "ي");

            return result;
        }
    }
}
