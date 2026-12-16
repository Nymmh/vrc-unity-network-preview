using UnityEngine;

namespace AvatarNetworkPreview
{
    internal static class WrapWordHelper
    {
        public static string Format(string text, GUIStyle style, float maxWidth)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (style.CalcSize(new GUIContent(text)).x <= maxWidth) return text;

            string result = "";
            string currentLine = "";
            int lastBreak = -1;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                currentLine += c;

                if (style.CalcSize(new GUIContent(currentLine)).x > maxWidth && currentLine.Length > 1)
                {
                    int cut = lastBreak > 0 ? lastBreak : currentLine.Length - 1;
                    result += currentLine.Substring(0, cut).TrimEnd() + "\n";
                    currentLine = currentLine.Substring(cut).TrimStart();
                    lastBreak = -1;
                }
                else if (c == ' ' || c == '_' || c == '-' || c == '/')
                {
                    lastBreak = currentLine.Length;
                }
            }

            return result + currentLine;
        }
    }
}
