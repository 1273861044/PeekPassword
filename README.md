# PeekPassword · 密码框明文查看器

## 功能描述（一段话）

PeekPassword 是一个单文件、免安装的 Windows 小工具：运行后会有一个蓝色小卡片浮在桌面最上层，按住它拖到任意程序的密码输入框上松手，就能立刻弹窗显示这个密码框里的明文内容，并支持一键复制；整个取值过程只在本机通过系统窗口接口读取鼠标下控件的文字，不联网、不写文件、不改动被操作程序的任何数据。

## 使用步骤

1. 双击 `PeekPassword.exe`，屏幕中央出现蓝色小卡片。
2. 先在自己的程序里把密码框打开、光标点进去（让密码框处于可输入状态）。
3. **左键按住**小卡片，拖到密码框上，**松开左键**。
4. 拖动过程中会有一个蓝色细边框实时框住“将要读取的控件”，松手前确认框住了输入框即可。
5. 松手后弹出「取到的内容」窗口，大字号显示明文，可点「复制」；下方会注明控件类名、所属进程、取值方式和是否密码框。

## 关闭方式

- 点小卡片右上角的 **×**
- 按 **Esc**
- 在小卡片上 **右键 → 退出**

> 在小卡片上**按住右键拖动**，可以把卡片挪到不挡视线的地方。

## 工作原理（简述）

读取密码框按三种顺序尝试，取到即停：

| 顺序 | 接口 | 说明 |
| --- | --- | --- |
| 1 | `WM_GETTEXT` | 系统标准输入框（含 Delphi/VCL、WinForms 等基于原生 EDIT 的控件）直接返回真实文字，屏蔽显示只是绘制层面的处理 |
| 2 | UI Automation `ValuePattern / TextPattern` | 部分自绘控件会暴露可供辅助工具读取的文本值 |
| 3 | MSAA `IAccessible::accValue` | 老式程序常用，兼容性兜底 |

命中范围不止鼠标下那一个窗口：会同时检查它的子控件（按“命中坐标 / 密码样式 / EDIT 类名”排序）与上层父窗口，所以“外壳是自绘框、里面藏一个真输入框”的程序也能取到。

## 已知限制

- **程序自绘且不暴露辅助接口的输入框**取不到（会提示“没取到文字”）。这种情况先点一下输入框让它获得焦点，再拖一次；仍失败说明该控件只把文字存在自己的内存里，系统接口无法读取。
- 内嵌浏览器（Chromium/CEF 等）渲染的网页输入框不在支持范围内。
- 目标程序**以管理员权限运行**时，本工具也需要以管理员身份启动才能读取（Windows 的 UIPI 完整性级别限制）。
- 只能读取本机上、当前会话中可见窗口的控件文字。

## 编译

不依赖 Visual Studio，用系统自带的 C# 编译器即可（生成单文件 exe，运行时依赖 Windows 自带的 .NET Framework 4.x）：

```powershell
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ref = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'

& $csc /nologo /t:winexe /platform:anycpu /optimize+ /win32manifest:'src\app.manifest' `
    /out:PeekPassword.exe `
    /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:"$ref\UIAutomationClient.dll" /r:"$ref\UIAutomationTypes.dll" `
    src\PwdExtract.cs src\Program.cs
```

## 文件结构

```
PeekPassword.exe      编译好的单文件程序，双击即用
src\PwdExtract.cs     窗口定位与三种取值接口（WM_GETTEXT / UIA / MSAA）
src\Program.cs        界面：拖动小卡片、取景边框、结果窗口
src\app.manifest      DPI 感知清单（高缩放屏下界面不糊、尺寸正确）
```

## 隐私说明

工具全程在本机内存中读取界面文字，不联网、不写入磁盘、不读取任何程序的配置文件或数据目录，关掉程序即不再有任何驻留。

> AI生成
