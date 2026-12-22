# 反重力猫猫插件

**Antigravity Catgirl Quota Plugin** · Windows x64

> **Display Fix 分支说明**：本仓库基于原版 [MC-10086/antigravity-catgirl-quota-plugin](https://github.com/MC-10086/antigravity-catgirl-quota-plugin)，已同步上游 `v0.8.5`，并在其上保留以下改动，预置 `scripts/QuotaBuddy.exe` 已重新编译：
> 1. **立绘遮挡修复**：本分支最早提出的 Owned `WS_POPUP` 方案已由上游 v0.8.1 正式采纳，现直接使用上游实现。
> 2. **修复发送消息后立绘回退默认角色**：剥离模型按钮 UIA 名称中的 `. Applies to /btw and messages sent after this turn` 提示后缀（[src/ModelSelectorEvents.cs](src/ModelSelectorEvents.cs)）。
> 3. **修复 Orchestrator 模式下无法跟随切换立绘**：剥离 `Orchestrator ` 前缀（如 `Orchestrator Gemini 4 Carbon Low`）。
> 4. **Claude娘 专属语录与捂嘴表情**：Claude娘 形象下随机语录使用独立列表（默认「好模型...」「臭外地的」「你是中国人，对吧？」「侬身榔相耶股中国宁密道」），抽到「侬身榔相耶股中国宁密道」时立绘切换为捂嘴瞪眼表情 `assets/claude.cover.png`；可在 设置中心 → 音效与语录 → Claude 专属语录 中增删与恢复默认，保存在 `%LOCALAPPDATA%\QuotaBuddy\claude-quotes.txt`。早期自制 Claude 立绘已归档至 `archive/claude-custom/`。
> 5. **修复上游 v0.8.3 的资源缺陷**：① Gemini（`character-sheet.doze.png`）与 Argon（`argon.doze.png`）打瞌睡立绘的胸口白衣服被误抠成透明，深色窗口下显示为黑色；② Argon 清醒立绘的轮廓 `argon.clip` 漏掉了胸口白衬衫和夹克翻领白色镶边（`argon.png` 及其按压/低额度/眨眼表情共用该轮廓，一并修复）。
> 6. **兼容宿主新的模型名格式**：Antigravity 的模型按钮文字已从 `Gemini 4 Hydrogen Medium` 变为 `Gemini Hydrogen Medium`（去掉了 `4`），导致 Hydrogen / Carbon / Argon 无法跟随切换立绘；现在按名称中的角色词（Hydrogen / Carbon / Argon / Claude）匹配，不再依赖固定前缀（[src/MascotMedia.cs](src/MascotMedia.cs)）。

一只住在 Google Antigravity 桌面窗口边缘的猫猫。点它就能在气泡中查看套餐的五小时和每周剩余额度（多模型分组支持胶囊页签点按 / 滚轮切换）、单轮对话消耗与重置倒计时，右键一级菜单可直接切换形态（**好女孩 / ！？区区？！**）、拖动滑块实时调整大小，或打开「用量账本与趋势」查看近 7 天消耗柱状图与模型耗额排行；内置 Gemini / Hydrogen / Carbon / Argon / Claude娘 5 位全表情角色与 Gemini 本体区形态（四边贴墙与绕窗口整圈爬行），周额度低于 15% 时自动切换**「傻化」失神流口水表情**；支持**官方 / 提前每周额度重置提醒**、**黑体粗体自适应椭圆语录排版**、**边缘迷你探头模式**、**零门槛自定义 PNG / 动态精灵表皮肤包（自动 Alpha 裁切）**、**多会话并发感知与待审批窗口一键切窗**以及**统一深浅设置中心**；拖动换边支持二维纸片翻转动画，AI 干活时轻轻呼吸陪伴，需要审批、额度满血或收到每周重置时在 Windows 右下角弹出原生通知，还支持 Agent 通过 MCP 主动让猫猫报喜或读取余额。

![Gemini 猫猫显示套餐额度、Carbon 猫猫说出语录；图中使用演示数据](docs/preview.png)

![「！？区区？！」形态：内置 Gemini 本体区形态 12 FPS 手绘抖动、四边贴墙附着与绕窗口整圈爬行预览](docs/crawler-preview.gif)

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
Get-FileHash .\antigravity-catgirl-quota-plugin-0.8.5-windows-x64.zip -Algorithm SHA256
Expand-Archive .\antigravity-catgirl-quota-plugin-0.8.5-windows-x64.zip -DestinationPath .\antigravity-catgirl-quota-plugin
agy plugin install .\antigravity-catgirl-quota-plugin
```

在 Antigravity 的 **Customizations → Installed** 中查看「反重力猫猫插件」。如已禁用，运行 `agy plugin enable antigravity-catgirl-quota-plugin`。从系统托盘退出并重开 Antigravity，打开主窗口后猫猫会出现在右下角。卸载命令为 `agy plugin uninstall antigravity-catgirl-quota-plugin`。[官方插件安装说明](https://antigravity.google/docs/marketplace)

## 怎么和猫猫互动

| 操作 | 效果 |
| --- | --- |
| 右键 → 切换形态 | 位于右键菜单最顶部，支持在 **「好女孩」**（原版猫猫与 Claude娘）与 **「！？区区？！」**（随包内置 Gemini 本体区形态与「梵醺儿」动态巡逻皮肤，及本地导入的巡逻皮肤）间一键切换并持久化；角色形象列表自动按当前形态过滤。 |
| 右键 → 调整大小 | 位于右键菜单一级目录，直接拖动滑块实时预览猫猫与气泡缩放（`50%～200%`，5% 步进，拖动期间菜单不关闭），松手或关闭菜单自动持久化并与设置中心双向同步。 |
| 左键点猫猫 | 弹出矢量思考气泡显示额度和重置倒计时（圆角进度环按余量自动分色：充足绿、`15%～40%` 琥珀黄、`<15%` 珊瑚红胶囊预警；未使用满额周期提示「满额 · 使用后开始计时」）。开启全部模型时顶部自动出现胶囊页签，支持点击或滚轮切换 Gemini / Claude / GPT 分组。再点收起，空闲 5 秒自动收起。 |
| 手动收起额度后，1 秒内再点 | 随机说一句语录（内置 14 条，采用黑体加粗 + 椭圆弦宽二分自适应大字号铺满气泡）。点击猫猫可收起语录，空闲 5 秒也会自动收起。语录收起后，下次点击猫猫显示额度。语录按内容避重，设置中心支持添加、删除与「恢复默认」。 |
| 拖动猫猫并松手 | 吸附到最近的窗口边缘，切换左右朝向时播放二维竖轴纸片翻转动画，并自动记住停靠位置；区形态支持拖放吸附至底边、顶边、左边、右边任意一侧并自动旋转贴墙。 |
| 右键 → 角色形象 | 跟随当前模型（切 Gemini / Hydrogen / Carbon / Argon 或任意 Claude 模型自动换装并轻弹跳；当前模型周额度 `<15%` 时自动切换专属傻化流口水表情，按压仍保留 `> <` 表情），或固定为对应形态下的内置角色及已导入的自定义 PNG / 动态精灵表皮肤包（子菜单含缓存迷你圆形头像）。 |
| 右键 → 巡逻速度 / 附着边缘 / 表演动画 | 仅在区形态／动态巡逻皮肤下显示：「巡逻速度」内置「暂停巡逻」与「慢 / 中 / 快」三档联动；「附着边缘」支持切换「底边 / 顶边 / 左边 / 右边」四边贴墙爬行，并内置默认关闭的 **「绕窗口整圈爬行」**（顺/逆时针转角 90° 自动爬遍四边）；随包「梵醺儿」或自定义皮肤包声明 `shows` 时额外提供「表演动画」菜单（如 `动画1` / `动画2`）。 |
| 右键 → 边缘迷你探头 | 默认关闭；开启后空闲时猫猫贴紧底边缩回只露猫耳与额头，旁边附带微型三色配额胶囊，绝不遮挡代码与输入框；鼠标移入或收到消息时丝滑展开。 |
| 右键 → 用量账本与趋势 | 打开本地配额消耗账本，查看今日／近 7 天／全部累计消耗 KPI、近 7 天消耗趋势柱状图（默认按每周额度展示，支持一键切换五小时额度）、模型耗额排行与近期每轮明细，结算后自动实时刷新并跟随深浅主题。 |
| 右键 → 显示全部模型额度 | 开关是否同时展示与统计非 Gemini（如 Claude / GPT）模型分组额度；气泡内自动切换为紧凑胶囊页签，零缩放不糊字，并联动影响单轮消耗、回满／周重置监测、低周额傻化与 MCP 工具。 |
| 右键 → 设置中心… | 打开深浅自适应统一设置面板，集中管理缩放（50%～200%）、上下左右四边停靠、迷你探头、软件渲染兼容模式、轻量微动画（耳不动待机眨眼 / 工作中抖耳 / 空闲 5 分钟垂耳打瞌睡 + Zzz）、打开有界错误日志、一键导入透明 PNG 自定义皮肤、多会话并发审批开关、满血与官方提前每周重置提醒、内置 4 组轻提示音试听以及自定义音效与随机语录。 |
| 点击头顶并发／待批角标 | 多任务并行（`N 任务`）或后台窗口等待批准（`待批 N`）时，点角标展开多会话聚合气泡，点击条目一键切到对应 Antigravity 窗口。 |
| 右键 → 关闭猫猫 | 仅对本次运行生效，重启 Antigravity 后会再次显示。 |

### 额度、工作搭档联动与本地数据

插件在本机通过回环连接向 Antigravity 桌面后台查询配额，复用当前登录会话。Gemini 气泡以矢量外框和弹入动效展示服务返回的额度周期与剩余时间。查询结果短时缓存，收到轮次结算信号后会立即刷新。地区、套餐和宿主版本都可能影响可用字段。

- **单轮对话消耗（双色进度环）与本地账本**：通过 `PreInvocation` 和 `Stop` 钩子（兼容 Antigravity 2.x 的 `transcript_full.jsonl` 与 proto3 零值省略）比较单轮前后的余额，以 Antigravity 原生无边框卡片、Gemini 四角星渐变标题与按真实比例绘制的双色圆环展示扣减值、剩余额度与重置倒计时（悬停显示会话 ID）。支持识别主对话内部派生的子 Agent（通过钩子载荷、`GetConversation` RPC 与 `transcript.jsonl` 三层校验），将主对话与子 Agent 消耗合并为单条准确结算，杜绝单对话误报并行；主动取消任务也会结合 `USER_CANCELED` 原因与服务端状态实时自愈，立即退出工作呼吸态。每轮对话仅在真正结束（`fullyIdle`）时弹出一次最终结算并自动记入本机 `history.jsonl`（结合 transcript 尾窗精准归因模型，自动按 60 天 / 1500 条 / 384 KB 水位压缩）。
- **工作搭档与 MCP 工具**：插件向 Antigravity 暴露 `mascot_say`（让猫猫弹出「搭档播报」气泡，可选播轻提示音或发 Windows 右下角通知）和 `get_quota_summary`（读取当前五小时与每周余量及重置时间，可选 `includeAllModels` 覆盖菜单设置）两个 MCP 工具。AI 干活期间猫猫会以 24 FPS 低功耗轻呼吸并亮起三点状态角标，回合结束时轻弹跳；前台等待审批时播放轻提示音，切屏后台等待审批时弹出 Windows 右下角通知（点击返回主窗口）。
- **额度满血与官方提前每周重置提醒**：五小时或每周额度低于 100% 时本地记录重置时间，到达重置点后按退避间隔后台探测，恢复至 100% 时立即在右下角弹出 Windows 原生通知（前台同步弹出「满血复活」气泡）。针对谷歌偶尔提前为全员重置每周额度的场景，插件内置每 15 分钟一次的低频后台巡检，即使重置后用户已消耗少许额度（周余量相对前值跃升 `≥5%`）也能精准识别，立即推送 Windows 通知与 4 音阶欢快提示音，切回窗口时由猫猫弹出金色「收到每周额度重置！」报喜气泡并展示提前节省的时间。

挂件针对 **Windows 10 / Windows 11（含 24H2 / 26H2、多虚拟桌面、跨 DPI 多屏与精简版系统）** 做了专项兼容加固：采用 Owned `WS_POPUP` 透明层并过滤 `DWMWA_CLOAKED` 隐形系统窗口与跨层 `WS_EX_TOPMOST` 窗口以保持 Z-order 稳定；WinRT 通知调用完全隔离（缺失 WinRT 组件的精简系统也能稳定降级播提示音不崩溃），Windows 10 下自动识别宿主开始菜单快捷方式 AUMID 并在缺失时按需创建快捷方式防静默吞通知；Windows 10 下同步支持宿主主题色读取兜底与编辑器标题栏即时重绘；自动监测并恢复长时间运行、休眠唤醒、锁屏解锁或显示器切换后的窗口层级与输入状态，并通过立绘 `BitmapCache`、自适应空闲 UIA 退避保持低 CPU 与内存占用。形象选择（`appearance.txt`）、缩放与停靠位置（`layout.txt`）、提醒与模式开关（`alerts.txt`）、回满监测状态（`refill-watch.txt`）、配额消耗账本（`history.jsonl`）、个人语录（`quotes.txt`）、导入的声音（`sounds\`）、自定义皮肤包（`skins\`）、有界错误日志（`error.log`）和临时轮次状态保存在 `%LOCALAPPDATA%\QuotaBuddy`。轮次记录使用会话标识和额度快照。账户授权字段仅用于本机的配额请求。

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

猫猫点击互动参考了 [DeepSeek Balance Whale Widget](https://github.com/MeteorNOX/DeepSeek-Balance-Whale-Widget)。本项目基于 Windows Owned 顶层透明层（`WS_POPUP` + `WS_EX_LAYERED`）和 WPF 实现。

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

## 开源协议与免责声明

> [!IMPORTANT]
> **MIT 协议适用范围与「梵醺儿」素材排除声明（必读）**
>
> 1. **MIT 协议仅适用于源代码**：本仓库根目录的 [MIT License](LICENSE) **仅涵盖本项目的原创源代码、测试与构建脚本**（`src/`、`tests/`、`build.ps1`、`package.ps1` 及配置文件）。
> 2. **MIT 协议明确不适用于「梵醺儿」及相关第三方素材**：随包位于 `assets/skins/fam-crawler/` 的 **「梵醺儿」全部角色立绘、精灵表帧与动画素材**（`idle.png`、`low.png`、`working.png`、`show_dance.png`、`show_giggle.png`）源自游戏《酒鬼女神的酒诡》，其全部著作权与知识产权均归原游戏版权方所有，**绝对不适用 MIT 开源协议**。同样，动作构图参考／描改自该游戏爬行动画的衍生素材（`assets/character-sheet.crawler.png`、`docs/crawler-preview.gif`）亦不适用 MIT 的商业再分发授权。完整明细见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 与 [assets/skins/fam-crawler/NOTICE.txt](assets/skins/fam-crawler/NOTICE.txt)。
> 3. **非官方、非商业与使用限制**：本项目为个人兴趣制作的第三方社区挂件，与 Google、Anthropic 及《酒鬼女神的酒诡》游戏官方无任何隶属、合作或背书关系。上述「梵醺儿」及第三方参考素材**仅供个人学习交流与非商业展示**，**严禁用于任何商业用途、盈利活动或单独提取再分发**；本仓库作者无权亦从未对这些第三方素材授予 MIT 许可。
> 4. **使用者自担风险与通知即删（Notice & Takedown）**：任何下载、复制、修改或再分发本仓库内容的个人或组织均须自行遵守适用法律法规，因未经权利人许可传播或商用第三方素材引发的一切法律责任由使用者自行承担。如原游戏版权方或相关权利人对仓库内包含的「梵醺儿」或其他任何素材有异议，请通过 GitHub Issue 或直接联系仓库维护者，核实后将**第一时间无条件彻底删除相关素材文件**。
> 5. 用户自行导入 `%LOCALAPPDATA%\QuotaBuddy\skins\` 或 `sounds\` 目录的第三方皮肤与音效素材由用户自行负责合法性（若用户目录存在与随包同名的 `fam-crawler` 皮肤包，将自动去重并优先加载用户目录版本）。
