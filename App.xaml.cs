using System;
using System.IO;
using System.Reflection;
using System.Windows;

namespace LabelGuard
{
    public partial class App : Application
    {
        public App()
        {
            // 在 WPF 创建主窗口前加载内置依赖，不向车间电脑写入 DLL。
            Assembly zxing;
            using (Stream stream = typeof(App).Assembly.GetManifestResourceStream("LabelGuard.zxing.dll"))
            {
                if (stream == null) throw new InvalidOperationException("程序缺少内置的 ZXing 条码库。");
                using (BinaryReader reader = new BinaryReader(stream))
                    zxing = Assembly.Load(reader.ReadBytes(checked((int)stream.Length)));
            }

            // 仅响应此版本 ZXing 的请求，其他程序集继续交给系统解析。
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
            {
                return String.Equals(args.Name, zxing.FullName, StringComparison.OrdinalIgnoreCase) ? zxing : null;
            };
        }
    }
}
