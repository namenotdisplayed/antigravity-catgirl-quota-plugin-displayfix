# 反重力猫猫插件 v0.8.3

Windows x64 版角色扩展与微动画体验优化更新。新增内置角色 **「Claude娘」**（切换任意 Claude 模型自动出场，全套 4 种状态表情），升级 4 只猫猫的**独立「耳不动」待机眨眼帧与克制眨眼频率**，修复窗口最小化恢复后重置睡觉计时的问题并将空闲打瞌睡门槛调至 **5 分钟**，同时彻底根治 503 慢响应体超时的 `DrainSocket` 竞态卡顿。

## 本版改动

- **新增内置角色「Claude娘」（`assets/claude*.png`、`mascots.json`、`MascotMedia.cs`、`Widget.cs`、`SettingsWindow.cs`）**：
  - 严格贴合原版平涂 Q 版画风创作 Claude娘 全套 4 张像素对齐透明素材：待机（`claude.png`）、按压 `> <`（`claude.pressed.png`）、周额度 `<15%` 傻化流口水（`claude.low.png`）与眨眼/打瞌睡（`claude.doze.png`）。
  - 「跟随模型」模式下，只要 Antigravity 切换到任意名称含 `Claude` 的模型（如 Claude Sonnet / Opus 等），即自动切换为 Claude娘；右键「角色形象」菜单与设置中心皮肤列表同步加入暖橘色圆环头像的 Claude娘 选项。
- **眨眼与打瞌睡体验精细优化（`assets/*.blink.png`、`MascotMedia.cs`、`Widget.cs`）**：
  - 为 Gemini / Hydrogen / Carbon / Argon 新增 4 张专用 `.blink.png` 眨眼帧：待机眨眼时仅眼部闭合、猫耳与头发 0 像素位移；空闲打瞌睡依然保留垂耳闭眼睡姿。
  - 将待机随机眨眼间隔从 `4.2～8.8 秒` 放宽至更自然克制的 **`12～24 秒`**（首次 `8～16 秒`），并确保切模型/换装时即时清掉眨眼中途态。
  - 移除窗口从最小化/隐藏恢复显示时清空 `lastActivityAt` 的逻辑，并将空闲打瞌睡门槛由 10 分钟调至 **`5 分钟`**（隐藏期间依然 0 功耗不跑动画，切回窗口即可撞见猫猫在睡，鼠标划过/点击/新任务即刻惊醒）。
- **代码自查与可靠性加固（`Widget.cs`、`Quota.cs`、`MediaAudit.cs`、`V07Audit.cs`）**：
  - `portrait` 显式底边对齐（`VerticalAlignment.Bottom`），消除 `Stretch.Uniform` 皮肤的 ~0.4px 底部微缝。
  - `Quota.cs` 将 `ReadWriteTimeout` 设为 `timeout + 1000` 并在异常后显式 `req.Abort()`，根治 503 慢响应体超时时 `ConnectStream.Close()` 阻塞在 `DrainSocket` 的竞态。
  - 补充 Claude娘 自动切换、4 套表情及独立 `.blink.png` 专项回归测试，`build.ps1` 零警告重编，`tests/run.ps1` 全量通过。

## 下载与安装

下载本版的两个附件：

- `antigravity-catgirl-quota-plugin-0.8.3-windows-x64.zip` 包含运行程序、钩子、素材和 README。
- `antigravity-catgirl-quota-plugin-0.8.3-windows-x64.zip.sha256` 用于校验下载内容。

将 ZIP 解压到新建的 `antigravity-catgirl-quota-plugin` 目录，然后运行 `agy plugin install .\antigravity-catgirl-quota-plugin`。若使用 GitHub 仓库地址，也可直接运行 `agy plugin install <本仓库的 HTTPS 地址>`。重启 Antigravity 桌面应用后生效。
