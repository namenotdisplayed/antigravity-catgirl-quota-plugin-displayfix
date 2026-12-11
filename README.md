# 反重力猫猫插件

**Antigravity Catgirl Quota Plugin** · Windows x64

> **Display Fix 分支说明**：本仓库基于原版 [MC-10086/antigravity-catgirl-quota-plugin](https://github.com/MC-10086/antigravity-catgirl-quota-plugin) 修复了以下桌面端兼容问题，已同步合并上游 `v0.8.0` 更新并重新编译预置 `scripts/QuotaBuddy.exe`：
> 1. **修复立绘被遮挡**：部分 Windows 10/11 及显卡环境下「右键菜单可弹出但猫猫立绘不可见」。原版使用 `WS_CHILD` 透明子窗口挂载到 `Antigravity`（`Chrome_WidgetWin_1`），会被 Chromium DirectComposition（`Intermediate D3D Window`）遮挡；本分支改为由宿主 `Owner` 拥有的顶层透明浮窗（`WS_POPUP` + `WS_EX_NOACTIVATE` + `WS_EX_TOOLWINDOW`），并通过 `ClientToScreen` 与 `GW_OWNER` 同步跟随宿主位置与状态。
> 2. **修复发送消息后立绘回退默认角色**：在 Antigravity 对话进行中，模型按钮的 UIA 名称会附带 `. Applies to /btw and messages sent after this turn` 提示后缀，导致模型名匹配失败并短暂回退为默认 Gemini 形象；现已在 [src/ModelSelectorEvents.cs](src/ModelSelectorEvents.cs) 中剥离该后缀。
> 3. **修复 Orchestrator 模式下无法跟随切换立绘**：Orchestrator 模式下模型按钮 UIA 名称会带有 `Orchestrator ` 前缀（如 `Orchestrator Gemini 4 Carbon Low`），现已在 [src/ModelSelectorEvents.cs](src/ModelSelectorEvents.cs) 中剥离该前缀。
> 4. **新增 Claude 角色与专属语录**：所有含 Claude 的模型自动切换 Claude 立绘（含按压、低额度及特殊台词捂嘴表情）；Claude 形象下随机语录使用独立列表（默认「好模型...」「臭外地的」「你是中国人，对吧？」「侬身榔相耶股中国宁密道」），触发「侬身榔相耶股中国宁密道」时立绘同步切换为捂嘴瞪眼表情，可在 设置中心 → 音效与语录 → Claude 专属语录 中增删与恢复默认，保存在 `%LOCALAPPDATA%\QuotaBuddy\claude-quotes.txt`。

一只住在 Google Antigravity 桌面窗口边缘的猫猫。点它就能在气泡中查看套餐的五小时和每周剩余额度（多模型分组支持胶囊页签点按 / 滚轮切换）、单轮对话消耗与重置倒计时，右键可打开「用量账本与趋势」查看近 7 天消耗柱状图与模型耗额排行；周额度低于 15% 时 4 只内置猫猫会自动切换**「傻化」失神流口水表情**；支持**官方 / 提前每周额度重置提醒**、**黑体粗体自适应椭圆语录排版**、**边缘迷你探头模式**、**零门槛自定义 PNG 皮肤包（自动 Alpha 裁切）**、**多会话并发感知与待审批窗口一键切窗**以及**统一深浅设置中心**；拖动换边支持二维纸片翻转动画，AI 干活时轻轻呼吸陪伴，需要审批、额度满血或收到每周重置时在 Windows 右下角弹出原生通知，还支持 Agent 通过 MCP 主动让猫猫报喜或读取余额。

![Gemini 猫猫显示套餐额度、Carbon 猫猫说出语录；图中使用演示数据](docs/preview.png)

## 让 Agent 安装

**从旧版升级**：如果 `agy plugin list --json` 显示旧标识 `quota-buddy` 已启用，请先运行 `agy plugin disable quota-buddy`，再安装新版，避免两份轮次钩子同时运行。新标识为 `antigravity-catgirl-quota-plugin`；原有语录、声音和固定形象仍从同一用户目录读取。

把本仓库的 GitHub 网页地址和下面这句话发给你的 Agent：

> 请在这台 Windows 电脑上安装这个 GitHub 仓库里的「反重力猫猫插件」。用我给的仓库 HTTPS 地址执行 `agy plugin install <仓库地址>`，再用 `agy plugin list --json` 确认 `antigravity-catgirl-quota-plugin` 已安装并启用。

需要 **Windows x64、Antigravity 桌面应用**，以及可运行的 `agy` 命令。仓库内含预编译的 Windows 程序，直接安装后即可使用。第一次安装 CLI 可参考 [Google 官方入门指南](https://antigravity.google/docs/getting-started?tab=cli)。

### 从仓库或 Release 安装

如果已经用 Git 克隆了本仓库，在仓库根目录运行：

```powershell
agy plugin validate --strict .
agy plugin install .
agy plugin list --json
```

也可以下载 Release 中的 Windows x64 ZIP 和同名 `.sha256` 文件。用下面的命令计算 ZIP 的 SHA-256，与校验文件中的值比对，再解压到一个新文件夹并安装：

```powershell
Get-FileHash .\antigravity-catgirl-quota-plugin-0.8.0-windows-x64.zip -Algorithm SHA256
Expand-Archive .\antigravity-catgirl-quota-plugin-0.8.0-windows-x64.zip -DestinationPath .\antigravity-catgirl-quota-plugin
agy plugin install .\antigravity-catgirl-quota-plugin
```

在 Antigravity 的 **Customizations → Installed** 中查看「反重力猫猫插件」。如已禁用，运行 `agy plugin enable antigravity-catgirl-quota-plugin`。从系统托盘退出并重开 Antigravity，打开主窗口后猫猫会出现在右下角。卸载命令为 `agy plugin uninstall antigravity-catgirl-quota-plugin`。[官方插件安装说明](https://antigravity.google/docs/marketplace)

## 怎么和猫猫互动

| 操作 | 效果 |
| --- | --- |
| 左键点猫猫 | 弹出矢量思考气泡显示额度和重置倒计时（圆角进度环按余量自动分色：充足绿、`15%～40%` 琥珀黄、`<15%` 珊瑚红胶囊预警；未使用满额周期提示「满额 · 使用后开始计时」）。开启全部模型时顶部自动出现胶囊页签，支持点击或滚轮切换 Gemini / Claude / GPT 分组。再点收起，空闲 5 秒自动收起。 |
| 手动收起额度后，1 秒内再点 | 随机说一句语录（内置 14 条，采用黑体加粗 + 椭圆弦宽二分自适应大字号铺满气泡）。点击猫猫可收起语录，空闲 5 秒也会自动收起。语录收起后，下次点击猫猫显示额度。语录按内容避重，设置中心支持添加、删除与「恢复默认」。 |
| 拖动猫猫并松手 | 吸附到最近的窗口边缘，切换左右朝向时播放二维竖轴纸片翻转动画，并自动记住停靠位置。 |
| 右键 → 角色形象 | 跟随当前模型（切模型自动换装并轻弹跳；当前模型周额度 `<15%` 时自动切换专属傻化流口水表情，按压仍保留 `> <` 表情），或固定为 Gemini、Hydrogen、Carbon、Argon 及已导入的社区自定义 PNG 皮肤（子菜单含迷你圆形头像）。 |
| 右键 → 边缘迷你探头 | 默认关闭；开启后空闲时猫猫贴紧底边缩回只露猫耳与额头，旁边附带微型三色配额胶囊，绝不遮挡代码与输入框；鼠标移入或收到消息时丝滑展开。 |
| 右键 → 用量账本与趋势 | 打开本地配额消耗账本，查看今日／近 7 天／全部累计消耗 KPI、近 7 天消耗趋势柱状图（默认按每周额度展示，支持一键切换五小时额度）、模型耗额排行与近期每轮明细，结算后自动实时刷新并跟随深浅主题。 |
| 右键 → 显示全部模型额度 | 开关是否同时展示与统计非 Gemini（如 Claude / GPT）模型分组额度；气泡内自动切换为紧凑胶囊页签，零缩放不糊字，并联动影响单轮消耗、回满／周重置监测、低周额傻化与 MCP 工具。 |
| 右键 → 设置中心… | 打开深浅自适应统一设置面板，集中管理缩放（50%～200%）、左右换边停靠、迷你探头、一键导入透明 PNG 自定义皮肤、多会话并发审批开关、满血与官方提前每周重置提醒、内置 4 组轻提示音试听以及自定义音效与随机语录。 |
| 点击头顶并发／待批角标 | 多任务并行（`N 任务`）或后台窗口等待批准（`待批 N`）时，点角标展开多会话聚合气泡，点击条目一键切到对应 Antigravity 窗口。 |
| 右键 → 关闭猫猫 | 仅对本次运行生效，重启 Antigravity 后会再次显示。 |

### 额度、工作搭档联动与本地数据

插件在本机通过回环连接向 Antigravity 桌面后台查询配额，复用当前登录会话。Gemini 气泡以矢量外框和弹入动效展示服务返回的额度周期与剩余时间。查询结果短时缓存，收到轮次结算信号后会立即刷新。地区、套餐和宿主版本都可能影响可用字段。

- **单轮对话消耗（双色进度环）与本地账本**：通过 `PreInvocation` 和 `Stop` 钩子（兼容 Antigravity 2.x 的 `transcript_full.jsonl` 与 proto3 零值省略）比较单轮前后的余额，以 Antigravity 原生无边框卡片、Gemini 四角星渐变标题与按真实比例绘制的双色圆环展示扣减值、剩余额度与重置倒计时（悬停显示会话 ID）。支持识别主对话内部派生的子 Agent（通过钩子载荷、`GetConversation` RPC 与 `transcript.jsonl` 三层校验），将主对话与子 Agent 消耗合并为单条准确结算，杜绝单对话误报并行；主动取消任务也会结合 `USER_CANCELED` 原因与服务端状态实时自愈，立即退出工作呼吸态。每轮对话仅在真正结束（`fullyIdle`）时弹出一次最终结算并自动记入本机 `history.jsonl`（结合 transcript 尾窗精准归因模型，自动按 60 天 / 1500 条 / 384 KB 水位压缩）。
- **工作搭档与 MCP 工具**：插件向 Antigravity 暴露 `mascot_say`（让猫猫弹出「搭档播报」气泡，可选播轻提示音或发 Windows 右下角通知）和 `get_quota_summary`（读取当前五小时与每周余量及重置时间，可选 `includeAllModels` 覆盖菜单设置）两个 MCP 工具。AI 干活期间猫猫会以低开销 8 FPS 轻呼吸并亮起三点状态角标，回合结束时轻弹跳；前台等待审批时播放轻提示音，切屏后台等待审批时弹出 Windows 右下角通知（点击返回主窗口）。
- **额度满血与官方提前每周重置提醒**：五小时或每周额度低于 100% 时本地记录重置时间，到达重置点后按退避间隔后台探测，恢复至 100% 时立即在右下角弹出 Windows 原生通知（前台同步弹出「满血复活」气泡）。针对谷歌偶尔提前为全员重置每周额度的场景，插件内置每 15 分钟一次的低频后台巡检，即使重置后用户已消耗少许额度（周余量相对前值跃升 `≥5%`）也能精准识别，立即推送 Windows 通知与 4 音阶欢快提示音，切回窗口时由猫猫弹出金色「收到每周额度重置！」报喜气泡并展示提前节省的时间。

挂件会自动监测并恢复长时间运行、休眠唤醒、锁屏解锁或显示器切换后的子窗口层级与输入状态，并通过立绘 `BitmapCache`、自适应空闲 UIA 退避与非阻塞 WinRT 通知保持低 CPU 与内存占用。形象选择（`appearance.txt`）、缩放与停靠位置（`layout.txt`）、提醒与模式开关（`alerts.txt`）、回满监测状态（`refill-watch.txt`）、配额消耗账本（`history.jsonl`）、个人语录（`quotes.txt`）、导入的声音（`sounds\`）、自定义皮肤包（`skins\`）和临时轮次状态保存在 `%LOCALAPPDATA%\QuotaBuddy`。轮次记录使用会话标识和额度快照。账户授权字段仅用于本机的配额请求。

## 开发与发布

维护入口见 [交接报告](HANDOFF.md)，包括代码入口、发版检查、旧版迁移和故障定位。

仓库根目录即插件根目录。`plugin.json` 是清单，`mcp_config.json` 启动挂件，`hooks.json` 注册轮次钩子。两者都调用随仓库分发的 `scripts/QuotaBuddy.exe`。`src/` 为 C# / WPF 源码，`assets/` 为挂件所需素材，`tests/` 为回归测试。

在 Windows x64 上使用 64 位 PowerShell，构建脚本调用 Windows 的 .NET Framework 4.x 编译器、WPF 和 WinRT 元数据。运行以下命令：

```powershell
.\build.ps1
.\tests\run.ps1
agy plugin validate --strict .
.\package.ps1
```

`package.ps1` 重新编译并在 `dist/` 生成可安装的 ZIP 和 SHA-256 文件。新版本应同步更新 `plugin.json` 和 MCP 握手版本，并将重新编译的可执行文件一并提交，以便用户直接从 GitHub URL 安装。

猫猫点击互动参考了 [DeepSeek Balance Whale Widget](https://github.com/MeteorNOX/DeepSeek-Balance-Whale-Widget)。本项目基于 Windows 原生子窗口和 WPF 实现。

## 替换角色图

默认角色使用随包的蓝发猫耳小人，人物通过 `assets\character.clip` 轮廓从原稿 `assets\character-sheet.png` 裁切显示；思考气泡则采用纯 WPF 矢量绘制，任意缩放与贴左翻转都清晰锐利。

- **零门槛自定义 PNG 皮肤包（推荐）**：右键打开「设置中心… → 皮肤与导入」，点击「＋ 导入 PNG 皮肤…」选择任意透明 PNG（若同目录存在同名 `.pressed.png` 会自动配对按压表情），插件会自动识别 Alpha 透明边界并紧密裁切、保存到 `%LOCALAPPDATA%\QuotaBuddy\skins\` 并自动生成 `skin.json`。也可以直接把透明 PNG 或包含 `skin.json` 的皮肤文件夹放入该目录，支持中文文件名。
- **覆盖内置默认角色**：如需直接替换随包默认人物，也可将透明 PNG 放在已安装插件的 `assets\mascot.png`，下次加载插件生效。

### 模型角色和左键音效

`assets/mascots.json` 可配置默认素材和模型专属素材。所有路径相对于 `assets`，图片使用透明 PNG，音效使用短 PCM WAV。下面的文件名和模型 ID 均为示例。

```json
{
  "default": { "tapSound": "sounds/tap.wav", "pressSound": "sounds/press.wav", "clickSound": "sounds/release.wav" },
  "models": {
    "example-model-id": {
      "image": "characters/blue.png",
      "clickSound": "sounds/blue.wav"
    }
  }
}
```

图片和音效可分别配置。默认图片依次采用 `default.image`、`mascot.png`、内置角色。模型缺少某项素材时沿用对应的默认素材。连续点击时，每次新的左键按下都会打断上一次手势的音效并清空待播声音。按住不足 120 毫秒就松手且未拖动时播放 tapSound（默认是小黄鸭）。按住达到 120 毫秒或开始拖动时播放 pressSound，松开时播放 clickSound。未配置 tapSound 时沿用原来的两段播放方式。拖动也使用同一对按下和松开音效，右键仅打开菜单。旧配置若只有 clickSound，仍在单击完成时播放。更改配置后重新加载挂件。

挂件订阅反重力模型按钮的 Windows 辅助功能名称变更通知，收到选中模型的新名称时立即更新角色。首次挂载、按钮重建或漏发通知时，复用前台审批检查（活跃时约每 1.5 秒、空闲时自动退避至 8 秒）校准角色。Hydrogen、Carbon、Argon 各有对应形象。Carbon 使用黑发角色，Argon 使用紫色护目镜角色。两张原稿通过同名 .clip 轮廓显示人物，沿用点击时展开的气泡。切换到没有配置角色的模型时恢复默认角色。模型名称优先完整匹配，再尝试去掉末尾的推理强度（例如 Medium、High、XHigh）。

## 官方资料

- [Antigravity 插件构建规范](https://antigravity.google/docs/build-plugins/)
- [Antigravity 桌面设置和模型配额](https://antigravity.google/docs/settings)
- [插件 MCP 配置](https://antigravity.google/docs/mcp)
