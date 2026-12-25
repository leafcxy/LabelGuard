# LabelGuard · 条码查看助手

LabelGuard 是一款 Windows 离线条码查看工具，适合在车间核对物流标签和产品贴纸。它把肉眼看不到的控制字符显示为 `{GS}`、`{RS}`、`{EOT}` 等标记，让操作员能分辨 `4LCN{GS}{EOT}` 和 `4LCN{RS}{EOT}` 这样的细微差异。

## 下载 Windows 单文件版

两个版本功能相同，均支持手机照片中的小型 Data Matrix 和深底浅色码。按电脑已安装的 **.NET Framework** 版本选择一份即可。

| 电脑环境 | 下载 |
| --- | --- |
| .NET Framework 4.6.1 或更高的 4.x 版本（如 4.8） | [下载 4.6.1 版（ZIP）](https://github.com/leafcxy/LabelGuard/raw/refs/heads/main/dist/LabelGuard-net461-Single.zip) |
| 已启用 .NET Framework 3.5 的旧设备 | [下载 3.5 版（ZIP）](https://github.com/leafcxy/LabelGuard/raw/refs/heads/main/dist/LabelGuard-Single.zip) |

[试用混排样图](docs/images/mixed.png) · [从源码构建](#从源码构建)

![LabelGuard 深色界面：左侧选择图片中的第 2 个条码，右侧查看 Data Matrix 的控制符、解码文本和字段明细](docs/images/labelguard.png)

> 程序只展示解码结果，不判定标签是否合规，也不会自动修正分隔符。图片在本机处理，不上传、不保存扫描历史，不会打开二维码中的网址。

## 快速使用

1. **选择版本**：使用 4.6.1 版不需要启用 .NET Framework 3.5。如果选择 3.5 版且系统提示缺少组件，可在“启用或关闭 Windows 功能”中勾选“.NET Framework 3.5（包括 .NET 2.0 和 3.0）”。
2. **启动**：解压所选的 ZIP，双击 `LabelGuard.exe`。分发给同事时只需这一个 EXE，不用另带 DLL、PDB 或安装 NuGet。
3. **打开图片**：点击“打开图片”、按 `Ctrl+O`，或直接将一张 JPG、JPEG、PNG、BMP 图片拖入窗口。支持 **Data Matrix、QR Code、Code 93 和 Code 128**。
4. **选择条码**：单码直接显示。识别到多个码时，点击图片上的绿点，或使用“上一个 / 下一个”切换。即使内容相同，不同位置的码也可以分别查看。绿点表示位置，不代表合格。
5. **核对与复制**：在“分隔符对照”中查看高亮标记，悬停可看十六进制值。“复制文本”复制的是带可见占位符的文本，**不是原始控制字符**。成功后按钮短暂显示绿色“已复制”。若显示橙色“重试复制”，请查看底部原因，再次点击才会重试，不会自动写入剪贴板。

## 框选识别

整图没有读到条码、漏掉小码，或只想查看某一张贴纸时，不需要先用其他软件裁图：

1. 点击预览下方的 **框选识别**，在图片内按住鼠标左键，拖出一个包含完整条码的矩形，四周留少量空白。
2. 松开鼠标后自动从原始分辨率读取框内区域。框外变暗，右侧只显示选区结果。若框内有多个码，仍可点绿点或用前后按钮选择。
3. **重新框选** 可直接选取原图的其他区域；**恢复整图** 返回打开图片时的识别结果。拖动过程中按 `Esc` 可取消。

拍摄显示器上的 QR Code 时，建议框住单个完整二维码，四边各留一点空白。常规识别失败时，程序会自动放大小选区并尝试不同亮度阈值。遇到斜拍的屏幕，程序还会尝试校正透视，再根据实际黑白边界调整每一行、每一列的取样位置。深度补扫需要两次不同范围的取样解出相同文本才显示。

程序只在内存中处理选区，不写出裁剪文件，不修改原图。选区无法恢复原照片里已经丢失的条纹细节，必要时请靠近重新对焦拍摄。

## 如何看懂字段明细

| 显示标记 | 十六进制 | 含义 | 高亮颜色 |
| --- | --- | --- | --- |
| `{GS}` | `0x1D` | 组分隔符 | 蓝色 |
| `{RS}` | `0x1E` | 记录分隔符 | 紫色 |
| `{EOT}` | `0x04` | 传输结束符 | 珊瑚红色 |
| `{HT}` | `0x09` | 水平制表符（Tab） | 灰色 |
| `{LF}` | `0x0A` | 换行（Line Feed） | 灰色 |
| `{CR}` | `0x0D` | 回车（Carriage Return） | 灰色 |
| `{FS}`、`{US}` | `0x1C`、`0x1F` | 文件分隔符、单元分隔符 | 灰色 |
| `{NUL}`、`{STX}`、`{ETX}`、`{DEL}` 等 | 对应字符值 | 空字符、正文开始、正文结束、删除等 | 灰色 |

全部 33 个 ASCII 控制字符（`0x00`–`0x1F` 和 `0x7F`）均按标准缩写显示。字段明细在标记旁显示中文含义，悬停可查看英文名、十进制和十六进制值。复制时只保留 `{LF}` 等标记，不加入解释文字。非 ASCII 控制字符仍按十六进制显示。

“字段明细”遇到一个实际控制字符就结束一行，并在右侧标明该字符。以这条模拟标签为例：

```text
[)>{RS}06{GS}1PDEMO{GS}Q10{GS}4LCN{RS}{EOT}
```

| 序号 | 字段内容 | 行末控制符 |
| --- | --- | --- |
| 01 | `[)>` | `{RS}` |
| 02 | `06` | `{GS}` |
| 03 | `1PDEMO` | `{GS}` |
| 04 | `Q10` | `{GS}` |
| 05 | `4LCN` | `{RS}` |
| 06 | `{空段}` | `{EOT}` |

最后的 `{RS}` 和 `{EOT}` 之间没有数据，因此第 06 行显示 `{空段}`。这只是界面提示，不会写入复制的文本。普通空格、网址中的斜杠、标点和条码中按普通文本编码的 `{GS}` 不触发分行；只有真实控制字符才会高亮。

### 用样图试一试

把下列图片保存到本机后，用 LabelGuard 打开。所有样图均使用模拟数据生成。

| 样图 | 可以核对什么 |
| --- | --- |
| [Data Matrix · GS 结尾示例](docs/images/matrix-gs.png) | 最后两个控制符为 `{GS}{EOT}` |
| [Data Matrix · RS 结尾示例](docs/images/matrix-rs.jpg) | 最后两个控制符为 `{RS}{EOT}`，对应上面的字段表 |
| [四码混排](docs/images/mixed.png) | 同一张图中切换 QR Code、Data Matrix 和 Code 128，观察结果同步更新 |

## 识别注意事项

- 一张截图包含多张标签时，程序会在整图识别后对小块区域补扫 QR Code，必要时局部放大。多次读到同一位置的相同码只显示一个绿点。
- 手机拍照时，尽量正对标签并对焦到条码，避开金属表面的反光。程序会根据照片亮度尝试不同的黑白分界，改善轻微拖影下的 QR Code 识别；小型 Data Matrix 还会进行局部对比度增强、反色重试和倾斜校正。处理仅用于识别，不修改原图。
- 对斜拍变形的 QR Code，若能定位到三个定位方块但常规解码失败，程序会尝试有限范围的透视校正。补扫时要求两次取样的解码文本一致。整图和框选都支持这一处理。
- 拍摄显示器上的 Data Matrix 时，整图和框选都会尝试缩小图像、减弱屏幕细纹并重新定位。低清图片仍可能漏读；能直接截图时请优先使用截图。
- Code 93 和 Code 128 支持横、竖两个方向。如果常规扫描未读到一维码，程序还会尝试斜向扫描，并用相邻扫描线交叉核对。拍摄时请尽量保留首尾的空白区域和完整的条纹。
- 未识别到条码或绿点数量少于预期时，优先发送原图，或裁剪到目标码附近并保留四周空白。缩略图、模糊照片、遮挡和密集排列都可能影响识别。
- 文件超过 128 MB、图片超过 2400 万像素或任一边超过 32768 像素时，请先缩小图片。文件被占用时，关闭占用它的程序后重试。
- 显示内容来自 ZXing 的 `Result.Text`，不是原始码字转储，也不是对印刷文字做 OCR。已开启 `AssumeGS1`，GS1-128 的起始 FNC1 可能显示为 `]C1`，内部 FNC1 可解为 GS。

## 从源码构建

项目采用 **WPF、C# 3.0、.NET Framework 3.5** 和 `System.Drawing`。使用安装了 .NET 桌面开发工具及 3.5 开发组件的 Visual Studio 打开 [LabelGuard.sln](LabelGuard.sln)，选择 `Release | Any CPU` 后生成解决方案。

也可以在项目根目录使用 PowerShell 构建：

```powershell
$msbuild = "$env:WINDIR\Microsoft.NET\Framework64\v3.5\MSBuild.exe"
if (-not (Test-Path $msbuild)) { $msbuild = "$env:WINDIR\Microsoft.NET\Framework\v3.5\MSBuild.exe" }
& $msbuild .\LabelGuard.csproj /tv:3.5 /t:Rebuild /p:Configuration=Release
```

输出文件为 `bin\Release\LabelGuard.exe`。仓库已包含 [ZXing.Net 0.16.11](https://www.nuget.org/packages/ZXing.Net/0.16.11) 的 `lib/net35/zxing.dll`，无需联网还原。项目将 DLL 和许可文本作为资源嵌入 EXE，启动时从内存加载条码库。

如需自行构建 4.6.1 版，请在独立的工程副本中将 `TargetFrameworkVersion` 改为 `v4.6.1`，添加 `System.Xaml` 引用，从同一版本的 ZXing.Net 包提取 `lib/net461/zxing.dll`，并将项目中的 `HintPath` 与 `EmbeddedResource` 两处路径都改为 `lib\net461\zxing.dll`。使用已安装 4.6.1 目标包的 Visual Studio 构建，保留原 `LogicalName`。

### 运行测试

在 Windows 上从默认的 .NET Framework 3.5 项目根目录运行完整检查：

```powershell
.\Tests\ui.cmd
```

脚本先执行 [字符与图片测试](Tests/Checks.cs)，再构建 Release，在没有外置 `zxing.dll` 的独立目录运行 [WPF 测试](Tests/UiChecks.cs)。测试覆盖分隔符、空段、带框小图旋转识别、多码定位与切换、滚动条及内嵌依赖。生成的样图和预览位于 `bin\Tests\`。

### 代码导航

| 文件 | 职责 |
| --- | --- |
| [App.xaml.cs](App.xaml.cs) | 加载内嵌的 ZXing 程序集 |
| [MainWindow.xaml](MainWindow.xaml) / [MainWindow.xaml.cs](MainWindow.xaml.cs) | 图片预览、拖放、绿点选择、分隔符高亮和复制 |
| [MainWindow.Region.cs](MainWindow.Region.cs) | 预览区拖框、选区坐标换算和恢复整图 |
| [ImageReader.cs](ImageReader.cs) | 加载与释放位图、原图选区解码、生成 WPF 预览和转换 `BitmapSource` |
| [CodeLocator.cs](CodeLocator.cs) | 多码定位、分区补扫、Data Matrix 四向重试和坐标还原 |
| [PhotoRegions.cs](PhotoRegions.cs) | 手机照片小码定位、局部对比度增强和放大 |
| [MatrixRegion.cs](MatrixRegion.cs) | 估算矩阵码倾角、局部转正及绿点坐标还原 |
| [QrPerspective.cs](QrPerspective.cs) | 斜拍 QR 透视补偿、网格取样和解码结果交叉核对 |
| [ScreenQr.cs](ScreenQr.cs) | 屏摄 QR 定位、非等宽码格边界识别和框选深度补扫 |
| [BarcodeText.cs](BarcodeText.cs) | 控制字符映射和逐段拆分 |

## 许可

LabelGuard 使用 [MIT 许可证](LICENSE.txt)。随项目分发的 [ZXing.Net](https://github.com/micjahn/ZXing.Net) 由 Michael Jahn 等贡献者开发，采用 [Apache License 2.0](lib/LICENSE-ZXing.txt)。
