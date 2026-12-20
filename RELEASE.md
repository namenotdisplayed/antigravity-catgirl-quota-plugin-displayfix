# 反重力猫猫插件 v0.8.5

Windows x64 跨版本兼容加固与右键菜单体验更新。将 **「调整大小」** 实时缩放滑块加入右键菜单一级目录，并针对 Windows 10 / Windows 11（含多虚拟桌面与精简版系统）深度修复 Z-order 排序干扰、WinRT 通知隔离与 Win10 快捷方式兜底、以及 Win10 深色主题识别与标题栏重绘问题。

## 本版改动

- **随包内置「梵醺儿」巡逻皮肤与双层去重加载（`assets/skins/fam-crawler/`、`CustomSkins.cs`、`MascotMedia.cs`、`SettingsWindow.cs`、`THIRD_PARTY_NOTICES.md`）**：
  - 将「梵醺儿」动态巡逻皮肤包纳入随包 `assets/skins/fam-crawler/`（含 24 FPS 爬行、24 FPS 工作动画、低周额状态与 `动画1`/`动画2` 表演动画），`MascotMedia` 支持先加载随包皮肤再由用户本地 `%LOCALAPPDATA%\QuotaBuddy\skins\` 同名去重覆盖，设置中心自动保护随包皮肤不被误删。
  - 新增标准 MIT `LICENSE` 与详尽的 `THIRD_PARTY_NOTICES.md`、`assets/skins/fam-crawler/NOTICE.txt` 及 README 免责声明，明确限定 MIT 协议仅适用于源代码、**明确排除「梵醺儿」等第三方素材**。
- **右键菜单一级目录新增「调整大小」（`Widget.cs`、`V07Audit.cs`）**：
  - 在右键菜单「切换形态」分隔线下方直接嵌入「调整大小」滑块（`50%～200%`，5% 步进，`StaysOpenOnClick=true` 拖动不关菜单实时预览），释放滑块或关闭菜单自动持久化到 `layout.txt`，并与设置中心滑块双向无循环同步。
- **Win11 / 多虚拟桌面 Z-order 排序过滤加固（`Widget.cs`、`WindowsCompatAudit.cs`）**：
  - 抽出零分配 `SelectInsertAfter`，跳过不可见与 `DWMWA_CLOAKED` 隐形窗口（其他虚拟桌面、Win11 挂起 UWP / Shell 宿主窗口），非 Topmost 宿主扫描到达 `WS_EX_TOPMOST` 区间立即终止并将扫描上限提升至 1024，彻底消除 Win11 下无效 `SetWindowPos` 抖动与跨 Z-band 错位。
- **WinRT 通知彻底隔离 + Windows 10 开始菜单快捷方式兜底（`DesktopAlert.cs`、`WindowsCompatAudit.cs`）**：
  - 将全部 `Windows.UI.Notifications` / `Windows.Data.Xml.Dom` 引用与 `ActiveToasts` 隔离进独立 `WinRtToastBridge`（`MethodImplOptions.NoInlining`）并在线程池最外层兜底，避免精简版 Windows / Windows Server 缺少 WinRT 元数据时连带拖垮 `PlayChime` 或引发进程崩溃。
  - Windows 10（Build < 22000）通过标准 COM（`IShellLinkW` + `IPropertyStore`）自动发现已安装 Antigravity 快捷方式 AUMID；若为便携版或快捷方式缺失，则按需自动生成带 `PKEY_AppUserModel_ID` 的开始菜单 `.lnk` 兜底，避免 Win10 静默丢弃通知；Windows 11 保持零开始菜单写入。
- **Windows 10 深色主题识别兜底与标题栏即时重绘（`Widget.cs`、`EditorWindow.cs`、`WindowsCompatAudit.cs`）**：
  - Windows 10 下因 `DWMWA_USE_IMMERSIVE_DARK_MODE` 只写不可读，新增带 mtime/length 缓存的宿主 `app_storage.json` 主题色头尾窗轻量读取兜底（再回退 `AppsUseLightTheme`）。
  - Windows 10 上为编辑器窗口补充非客户区即时重绘（`WM_NCACTIVATE` 反转恢复 + `SWP_FRAMECHANGED`）与首次 `ContentRendered` 补刷，解决设置中心/账本/语录/音效窗口标题栏卡在旧色的问题；Windows 11 零额外消息。
  - 补充 Z-order 过滤、WinRT 隔离、MTA `.lnk` 读写与 Win10 主题兜底自动化测试，并适配 Win10 下的单测断言。

## 下载与安装

下载本版的两个附件：

- `antigravity-catgirl-quota-plugin-0.8.5-windows-x64.zip` 包含运行程序、钩子、素材和 README。
- `antigravity-catgirl-quota-plugin-0.8.5-windows-x64.zip.sha256` 用于校验下载内容。

将 ZIP 解压到新建的 `antigravity-catgirl-quota-plugin` 目录，然后运行 `agy plugin install .\antigravity-catgirl-quota-plugin`。若使用 GitHub 仓库地址，也可直接运行 `agy plugin install <本仓库的 HTTPS 地址>`。重启 Antigravity 桌面应用后生效。
