using System.Text;

namespace CopyApp.Core.Services;

public static class TextPreviewFormatter
{
    public static string Format(string? text, int maxLength = 40)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        maxLength = Math.Max(5, maxLength);

        var sb = new StringBuilder(Math.Min(text.Length, maxLength + 4));
        var previousWasWhitespace = false;

        foreach (var ch in text.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasWhitespace)
                {
                    sb.Append(' ');
                    previousWasWhitespace = true;
                }
            }
            else
            {
                sb.Append(ch);
                previousWasWhitespace = false;
            }

            if (sb.Length > maxLength)
            {
                break;
            }
        }

        var normalized = sb.ToString().Trim();
        if (normalized.Length <= maxLength)
        {
            return normalized;
        }

        return string.Concat(normalized.AsSpan(0, maxLength - 1).TrimEnd(), "…");
    }
}
