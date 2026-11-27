using System;
using System.Text;

namespace RightLoom
{
    internal static class MnemonicParser
    {
        internal static bool IsKey(char value)
        {
            return (value >= 'a' && value <= 'z') || (value >= 'A' && value <= 'Z') ||
                (value >= '0' && value <= '9');
        }

        internal static char? Extract(string caption)
        {
            if (caption != null)
                for (int i = 0; i + 1 < caption.Length; ++i)
                {
                    if (caption[i] != '&')
                        continue;
                    char next = caption[i + 1];
                    if (next == '&')
                        ++i;
                    else if (IsKey(next))
                        return Char.ToUpperInvariant(next);
                }
            return null;
        }

        // Keep escaped literals encoded until the final display boundary.
        internal static string Strip(string caption)
        {
            string text = (caption ?? "").TrimEnd();
            int end = text.Length;
            if (text.EndsWith("...", StringComparison.Ordinal))
                end -= 3;
            else if (text.EndsWith("…", StringComparison.Ordinal))
                --end;
            if (end >= 4)
            {
                int n = end - 4;
                if (((text[n] == '(' && text[n + 3] == ')') || (text[n] == '（' && text[n + 3] == '）')) &&
                    text[n + 1] == '&' && IsKey(text[n + 2]))
                    text = text.Substring(0, n).TrimEnd() + text.Substring(end);
            }
            StringBuilder result = new StringBuilder();
            for (int i = 0; i < text.Length; ++i)
            {
                if (text[i] == '&' && i + 1 < text.Length)
                {
                    if (text[i + 1] == '&')
                    {
                        result.Append("&&");
                        ++i;
                        continue;
                    }
                    if (IsKey(text[i + 1]))
                        continue;
                }
                result.Append(text[i]);
            }
            return result.ToString();
        }

        internal static string Display(string caption)
        {
            return Strip(caption).Replace("&&", "&");
        }

        internal static string Rewrite(string caption, char? key)
        {
            string stripped = Strip(caption);
            if (!key.HasValue)
                return stripped;
            if (!IsKey(key.Value))
                throw new ArgumentException("快捷键须为一个英文字母或数字。");
            return stripped + "(&" + Char.ToUpperInvariant(key.Value) + ")";
        }
    }
}
