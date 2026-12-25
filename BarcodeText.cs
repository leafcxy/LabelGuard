using System;
using System.Text;
using System.Collections.Generic;

namespace LabelGuard
{
    internal static class BarcodeText
    {
        public const char GS = '\u001D';
        public const char RS = '\u001E';
        public const char EOT = '\u0004';

        // 只处理真实控制字符，不解释条码中恰好出现的花括号文本。
        public static string Token(char c)
        {
            switch (c)
            {
                case GS: return "{GS}";
                case RS: return "{RS}";
                case EOT: return "{EOT}";
                default: return Char.IsControl(c) ? "{0x" + ((int)c).ToString("X2") + "}" : null;
            }
        }

        public static string Visible(string raw)
        {
            if (String.IsNullOrEmpty(raw)) return String.Empty;
            StringBuilder text = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                string token = Token(c);
                if (token == null) text.Append(c);
                else text.Append(token);
            }
            return text.ToString();
        }

        public static List<BarcodeField> Fields(string raw)
        {
            List<BarcodeField> fields = new List<BarcodeField>();
            if (String.IsNullOrEmpty(raw)) return fields;

            int start = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                string separator = Token(raw[i]);
                if (separator == null) continue;
                // 每个控制符结束一行；相邻控制符之间的空段也要显示。
                fields.Add(new BarcodeField(raw.Substring(start, i - start), separator));
                start = i + 1;
            }
            if (start < raw.Length) fields.Add(new BarcodeField(raw.Substring(start), String.Empty));
            return fields;
        }
    }

    internal sealed class BarcodeField
    {
        public readonly string Value;
        public readonly string Separator;

        public BarcodeField(string value, string separator)
        {
            Value = value;
            Separator = separator;
        }
    }
}
