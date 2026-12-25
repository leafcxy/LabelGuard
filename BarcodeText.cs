using System;
using System.Collections.Generic;
using System.Text;

namespace LabelGuard
{
    internal sealed class ControlLabel
    {
        public readonly string Token;
        public readonly string Meaning;
        public readonly string ToolTip;

        public ControlLabel(int code, string name, string meaning, string english)
        {
            Token = "{" + name + "}";
            Meaning = meaning;
            ToolTip = name + " · " + meaning + "（" + english + "）\n" +
                (code < 128 ? "ASCII " + code + "  ·  0x" : "Unicode U+") + code.ToString(code < 128 ? "X2" : "X4");
        }
    }

    internal static class BarcodeText
    {
        // 只处理真实控制字符，不解释条码中恰好出现的花括号文本。
        // 按字符值索引，三处显示、字段拆分与复制共用同一份定义。
        private static readonly Dictionary<int, ControlLabel> Labels = CreateLabels();

        private static Dictionary<int, ControlLabel> CreateLabels()
        {
            Dictionary<int, ControlLabel> labels = new Dictionary<int, ControlLabel>();
            Action<int, string, string, string> add = delegate(int code, string name, string meaning, string english)
            {
                labels.Add(code, new ControlLabel(code, name, meaning, english));
            };
            add(0x00, "NUL", "空字符", "Null");
            add(0x01, "SOH", "标题开始", "Start of Heading");
            add(0x02, "STX", "正文开始", "Start of Text");
            add(0x03, "ETX", "正文结束", "End of Text");
            add(0x04, "EOT", "传输结束符", "End of Transmission");
            add(0x05, "ENQ", "询问", "Enquiry");
            add(0x06, "ACK", "确认", "Acknowledge");
            add(0x07, "BEL", "响铃", "Bell");
            add(0x08, "BS", "退格", "Backspace");
            add(0x09, "HT", "水平制表符", "Horizontal Tab");
            add(0x0A, "LF", "换行", "Line Feed");
            add(0x0B, "VT", "垂直制表符", "Vertical Tab");
            add(0x0C, "FF", "换页", "Form Feed");
            add(0x0D, "CR", "回车", "Carriage Return");
            add(0x0E, "SO", "移出", "Shift Out");
            add(0x0F, "SI", "移入", "Shift In");
            add(0x10, "DLE", "数据链路转义", "Data Link Escape");
            add(0x11, "DC1", "设备控制 1", "Device Control 1 / XON");
            add(0x12, "DC2", "设备控制 2", "Device Control 2");
            add(0x13, "DC3", "设备控制 3", "Device Control 3 / XOFF");
            add(0x14, "DC4", "设备控制 4", "Device Control 4");
            add(0x15, "NAK", "否定确认", "Negative Acknowledge");
            add(0x16, "SYN", "同步空闲", "Synchronous Idle");
            add(0x17, "ETB", "传输块结束", "End of Transmission Block");
            add(0x18, "CAN", "取消", "Cancel");
            add(0x19, "EM", "介质结束", "End of Medium");
            add(0x1A, "SUB", "替代", "Substitute");
            add(0x1B, "ESC", "转义", "Escape");
            add(0x1C, "FS", "文件分隔符", "File Separator");
            add(0x1D, "GS", "组分隔符", "Group Separator");
            add(0x1E, "RS", "记录分隔符", "Record Separator");
            add(0x1F, "US", "单元分隔符", "Unit Separator");
            add(0x7F, "DEL", "删除", "Delete");
            return labels;
        }

        public static ControlLabel Label(char c)
        {
            if (!Char.IsControl(c)) return null;
            ControlLabel label;
            if (Labels.TryGetValue(c, out label)) return label;
            return new ControlLabel(c, "0x" + ((int)c).ToString("X2"), "控制字符", "Control Character");
        }

        public static string Visible(string raw)
        {
            if (String.IsNullOrEmpty(raw)) return String.Empty;
            StringBuilder text = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                ControlLabel label = Label(c);
                if (label == null) text.Append(c);
                else text.Append(label.Token);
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
                ControlLabel label = Label(raw[i]);
                if (label == null) continue;
                // 每个控制符结束一行；相邻控制符之间的空段也要显示。
                fields.Add(new BarcodeField(raw.Substring(start, i - start), label));
                start = i + 1;
            }
            if (start < raw.Length) fields.Add(new BarcodeField(raw.Substring(start), null));
            return fields;
        }
    }

    internal sealed class BarcodeField
    {
        public readonly string Value;
        public readonly ControlLabel Label;
        public string Separator { get { return Label == null ? String.Empty : Label.Token; } }

        public BarcodeField(string value, ControlLabel label)
        {
            Value = value;
            Label = label;
        }
    }
}
