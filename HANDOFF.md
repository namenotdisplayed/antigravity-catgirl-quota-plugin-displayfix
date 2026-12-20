# 反重力猫猫插件维护交接报告

**Antigravity Catgirl Quota Plugin** 面向 Windows x64 版 Antigravity 桌面应用。本报告对应 `v0.8.5`。仓库根目录就是插件根目录，Git 中随源码提交可执行文件，Agent 可以直接通过仓库 HTTPS 地址安装。

## 接手时先核对版本和标识

| 项目 | 约定 |
| --- | --- |
| 对外标识 | 仓库目录、`plugin.json` 的 `name`、MCP 的 `serverInfo.name` 和 ZIP 前缀均为 `antigravity-catgirl-quota-plugin`。 |
| 旧版迁移 | `v0.3.35` 及更早版本的标识为 `quota-buddy`。先用 `agy plugin list --json` 检查；若旧版已启用，执行 `agy plugin disable quota-buddy`，再安装新版。从托盘退出并重开宿主，确保旧进程退出。 |
| 用户设置 | `%LOCALAPPDATA%\QuotaBuddy` 仍是数据目录。`appearance.txt` 存固定形象（含 `custom:<id>` 自定义皮肤），`layout.txt` 存缩放比例与停靠边位置，`alerts.txt` 存提醒、全部模型显示、迷你探头与多会话感知开关，`refill-watch.txt` 存回满监测状态，`history.jsonl` 存配额消耗账本，`quotes.txt` 及迁移标记存语录，`sounds\` 存自定义音效，`skins\` 存社区自定义 PNG 皮肤包，`turns-<Windows 会话号>\` 存临时轮次状态与跨进程 `.say` 中继。升级时保留这些文件。 |
| 构建产物 | `scripts/QuotaBuddy.exe` 供 MCP 和两个钩子共用，编译额外引用 `Windows.Data.winmd` / `Windows.UI.winmd` 以支持原生 Toast。改动源码后，提交发布脚本重新构建的程序。 |

## 从界面现象找到代码

| 现象 | 先看这里 |
| --- | --- |
| 猫猫消失、遮住托盘菜单、长时运行后点不了、卡顿、拖动错位、迷你探头异常或切边翻转异常 | `Widget.cs` 负责查找宿主、创建 Owned 顶层透明层（`WS_POPUP | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`，通过 `GW_OWNER` 绑定宿主以规避 Win11 24H2/26H2 跨进程 `WS_CHILD` 隐身）、`SetWinEventHook` 实时跟随与宿主销毁清理、`SelectInsertAfter`（过滤 `DWMWA_CLOAKED` 与跨层 `WS_EX_TOPMOST` 的安全 Z-Order）与 `SWP_NOOWNERZORDER`、`WM_DPICHANGED` 跨屏即时重排、`WM_MOUSEACTIVATE` 非焦点激活宿主防抢焦、自适应 UIA 轮询、右键一级菜单快捷「调整大小」滑块、Win10 `app_storage.json` 主题色读取兜底、立绘 `BitmapCache`、24 FPS 呼吸与轻量微动画、二维竖轴纸片翻转（`FlipPortrait`）、四边贴墙与整圈巡逻引擎、底边猫耳迷你探头与非宿主 PID 缓存；`EdgeDock.cs` 负责吸附、左右朝向与 `layout.txt` 状态恢复；`EditorWindow.cs` 负责 Win10/11 深浅标题栏同步（Win10 自动补刷非客户区）。思考气泡由 `Widget.BuildVectorBubble` 纯矢量绘制，左侧气泡由 `EdgeDock.PlaceBubble` 选位，`Widget.FaceBubble` 调整外框方向和文字位置。 |
| 切换模型后没有换装、挤眼/傻化图不匹配或自定义 PNG 皮肤异常 | `ModelSelectorEvents.cs` 监听模型选择器（不带 `CacheRequest` 避免全树 COM 属性风暴），`ApprovalPrompt.cs` 读取辅助功能控件，`MascotMedia.cs` 根据 `assets/mascots.json` 选择内置人物、按压图（`.pressed.png`）与低周额傻化图（`.low.png`，周额度 `<15%` 懒加载触发，按压仍优先显示 `> <`），并统一调度 `custom:<id>` 自定义皮肤；`CustomSkins.cs` 负责 `%LOCALAPPDATA%\QuotaBuddy\skins\` 扫描、20 MB / 64M 像素头校验保护、`<= 512px` 规范缩放、同画布联合 Alpha 包围盒裁切（`LoadPairAligned`）及 `96px` 轻量菜单缩略图。先检查是否固定了某个角色。`MediaAudit.cs` 核对内置表情的肩膀、衣服和背景透明度。 |
| 多会话并发计数、审批聚合切窗或设置中心异常 | `TurnUsage.CountActiveTurns()` 统计当前活跃运行会话数；`MultiSession.cs` 负责同会话 Antigravity 顶层窗口枚举、标题精简、最多 4 个后台可见窗口的审批探测与窗口句柄激活；`BalanceCard.BuildSessionBoard` 渲染可点击切窗的聚合气泡。`SettingsWindow.cs` 继承 `EditorWindow`（支持 `RefreshTitleBarTheme` 同步 DWM 深浅标题栏），收敛外观/停靠、皮肤导入、提醒开关与音效/语录入口。 |
| 余额显示异常、单轮消耗重复弹窗、误报并行、取消任务卡住工作态或账本趋势异常 | `Quota.cs` 通过存活 `language_server` 验证本机服务并按 `showAllModels` 解析分组额度，同时提供 `QueryConversationInfo` 查询 `GetConversation` RPC 获取运行态与 `parentConversationId`/`rootConversationId`；`BalanceCard.cs` 绘制配额卡片（多模型自动启用胶囊页签）、无边框双色进度环消耗卡及黑体椭圆自适应语录排版。`TurnUsage.cs` 处理 `PreInvocation` 和 `Stop`（仅在 `fullyIdle` 或 `USER_CANCELED` 取消时结算，通过载荷 / RPC / `transcript.jsonl` 三层识别隔离派生子 Agent 并给父 `.turn` 心跳续命，按 `ServerPid`、活跃窗与服务端运行态自愈清理残留），并在结算后通过 `BalanceChanged` 触发 `Widget.InvalidateSettledBalance` 同步刷新余额与已打开的账本。`UsageHistory.cs` 负责 JSONL 账本读写、64 KB transcript 尾窗模型归因及 384 KB 水位自压缩；`UsageWindow.cs` 负责今日／近 7 天／全部 KPI、近 7 天趋势图（默认每周额度，可切五小时）、模型排行与每轮明细。 |
| 右下角 Windows 弹窗、回满／提前周重置提醒或 MCP 工具异常 | `DesktopAlert.cs` 通过嵌套 `WinRtToastBridge`（`NoInlining`）隔离异步 WinRT 原生 Toast（含 Win10 开始菜单快捷方式 AUMID 探测与按需 `.lnk` 兜底、线程池外层容错防崩）与 48kHz 内存提示音（含 4 音阶 `WeeklyReset`）；`RefillMonitor.cs` 管理 `<100% → 100%` 回满退避探测、15 分钟低频每周巡检与 `≥5%` 提前重置跃升检测；`Program.cs` 暴露 `mascot_say` 和 `get_quota_summary` MCP 工具（带 `sourceIncludeAll` 范围校验防串扰）。 |
| 语录重复、自动收起后触发语录 | `Widget.cs` 只在手动关闭额度气泡后开启 1 秒窗口。点击猫猫只收起当前语录。语录手动或自动收起后，下次点击显示额度。`QuoteBook.cs` 按文本内容避重。只有一种语录时隔一次抽取再说。 |
| 自定义音效失效、连点后持续补播或残留大文件 | `PointerSounds.cs` 区分手势，`CustomSounds.cs` 转码保存并在加载/保存时自动清理孤立 GUID WAV，`GestureAudio.cs` 取消旧手势，`GestureOutput.cs` 管理 Windows 播放缓冲区。自定义模式的空槽表示静音。 |

## 最近审计与回归覆盖

- `tests/V07Audit.cs` 覆盖自定义 PNG 皮肤导入与联合 Alpha 包围盒对齐、散放中文名 PNG 识别与路径穿越拦截、底边猫耳迷你探头、多会话并发计数与聚合气泡切窗、任务主动取消自愈、官方提前每周重置提醒与后台延迟报喜合并、4 只猫猫 `<15%` 低周额傻化切换、子 Agent 三层隔离防并行误报、配额范围隔离、动态角标边界裁剪及 `SettingsWindow` 全 4 页实时联动。
- `tests/LedgerAudit.cs` 覆盖多模型分组开关、`RefillMonitor` 第三方周期桶过滤、transcript 尾窗模型提取（忽略转义 JSON）、JSONL 384 KB 水位压缩、多周期聚合与 `UsageWindow` 趋势切换（默认每周额度 / 五小时）、实时刷新及深浅主题切换。
- `tests/CompanionAudit.cs` 覆盖 Toast XML 转义与代理项过滤、48kHz 提示音生成、`AlertSettings` 持久化、`RefillMonitor` 跨重启回满与退避防循环、MCP 工具参数与 Emoji 截断校验、`.say` 中继、双色环布局及 `Widget` 联动与宿主销毁清理。
- 两个动作选择同一文件时共享一份本地 WAV，加载/保存时自动清理孤立 GUID WAV、保留无关文件并在配置读锁异常时保护既有音频。对应用例在 `tests/SoundAudit.cs`。
- 清理轮次状态时只处理符合命名规则的过期文件，并验证 Antigravity 2.x 钩子解析、单轮唯一结算通知、回退残留防误报并行、`ServerPid` 隔离与已关闭 `.turn` 不误续命。相关用例在 `tests/TurnAudit.cs`。
- `tests/QuoteAudit.cs` 覆盖语录编辑、判定窗口和自动收起；`tests/MediaAudit.cs`、`tests/BackgroundHostAudit.cs` 和 `tests/Regression.cs` 覆盖表情、`XHigh` 挡位、音效顺序、二维纸片翻转（`TestPaperFlip`）、气泡、Owned `WS_POPUP` 透明层、`SetWinEventHook` 实时跟随、弹窗防误唤醒、前景覆盖与置顶升降级同步、宿主销毁释放以及 MCP 握手。
- 宿主升级后的高风险兼容点是本地额度接口、模型和审批控件的辅助功能名称、钩子负载和会话路径。测试使用模拟数据，实际账户扣减与真人听感需在桌面应用复核。

## 构建、试装与发布

1. 在 Windows x64 的 64 位 PowerShell 中，从根目录运行 `.\package.ps1`。它会编译、执行完整回归测试，再生成 `dist\` 下的 ZIP 与 SHA-256 校验文件。
2. 分别运行 `agy plugin validate --strict .` 和 `agy plugin validate --strict <ZIP路径>`。当前配置应识别到一个 MCP 服务和一组轮次钩子。
3. 在测试配置中，从全新克隆和解压后的目录分别运行 `agy plugin install <目录>`。用 `agy plugin list --json` 核对新标识、版本和启用状态。MCP 的 `initialize` 应返回同一标识和版本。
4. 桌面验收覆盖五小时与每周倒计时、单轮结算、审批提示、四种形象、鼠标拖动、按下与松开音效、快速连点和单侧静音。已有个人设置的用户还要检查重启后的语录与形象。
5. 发下一版时同步清单、`src/Program.cs`、README 中的文件名与 `RELEASE.md`，提交已测试的二进制后打版本标签。发布人将分支和标签推到自己的 GitHub 仓库，以 `RELEASE.md` 为正文，上传 ZIP 和 `.sha256`；公开后再用真实仓库 URL 试装一次。

回退到旧标识版本时，先禁用新版，再启用旧版或安装其完整 Release，最后重启宿主。仓库素材随版本分发；如果曾手动替换安装目录里的素材，回退前先另存自己的修改。
