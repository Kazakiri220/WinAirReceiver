# WinAirReceiver

WinAirReceiver 是一个 Windows 本地局域网 AirPlay 1 / RAOP 音频接收器。它可以让 iPhone/iPad 在系统 AirPlay 音频列表中选择 Windows 电脑，并把声音播放到电脑扬声器。

当前发布版本：`0.3.0`。默认 IPv4 播放路径、P6 文件/可靠性能力与 P7 原生 Windows 体验已经通过自动发布验证、fresh-machine-style smoke，以及发布版 exe 的真实 iPhone/Windows 桌面验证。

## 运行环境

- Windows 10 2004 / build 19041 或更新版本，`win-x64`。
- 发布包是 self-contained。运行 `WinAirReceiver.Windows.exe` 不需要单独安装 .NET 运行时。
- 可用的 Windows 音频输出设备。
- iPhone/iPad 与 Windows 电脑在同一个本地网络。
- 本地网络必须允许 multicast/mDNS。发现使用 UDP `5353`。
- RTSP 默认使用 TCP `5000`。RTP 音频会在播放 SETUP 时分配 UDP 端口。
- Windows 防火墙需要允许 `WinAirReceiver.Windows.exe` 在专用/本地网络通信。
- 默认使用内置 RAOP 兼容 key；不需要首次手动配置本地 key 文件。需要时仍可在托盘应用里选择外部 `.b64` key 作为覆盖。不要提交、打印或分享外部 key 文件。
- 本地文件上传和浏览器状态页默认关闭。需要时在托盘菜单里先启用本地 web service，再分别启用 file upload / status page；上传 MVP 接受带 `Content-Length` 的 raw `PUT /upload`。
- 原生 Windows 体验包括四种托盘状态、独立 Now Playing 窗口、SMTC 系统媒体浮层、物理媒体键到 iPhone DACP 控制，以及 receiver fault / 异常断开 toast。便携模式不会写入开始菜单快捷方式，因此通知会按设计关闭。
- 托盘中的 system-audio sender 是实验性预览：已通过 self-target、加密和重传自动测试，但尚未完成 shairport-sync、真实 RAOP 硬件、抓包对照和 30 分钟漂移验证。不要把它视为已发布支持的硬件投送路径。
- MQTT 事件发布为可选功能；broker 不可用不会影响音频接收。
- 从源码构建需要 .NET 10 SDK。

默认且已验证的路径是 IPv4。IPv6 目前只是显式 opt-in 的 groundwork，不默认启用。

## 下载或构建发布包

公开发布包只包含：

- `WinAirReceiver.Windows.exe`
- `LICENSE.txt`
- `README.md`
- `README.zh-CN.md`
- `release-notes.md`

从源码构建本地发布包：

```cmd
cmd /c scripts\package-release.cmd -NoRestore -Version 0.3.0
```

输出：

```text
artifacts\release-package\WinAirReceiver-0.3.0-win-x64.zip
artifacts\release-package\WinAirReceiver-0.3.0-win-x64-SHA256SUMS.txt
artifacts\release-package\WinAirReceiver-0.3.0-win-x64-manifest.txt
```

## 运行接收器

1. 解压 `WinAirReceiver-0.3.0-win-x64.zip`。
2. 运行 `WinAirReceiver.Windows.exe`。

   ```cmd
   cmd /c .\WinAirReceiver.Windows.exe
   ```

3. 如果 Windows 防火墙弹窗，允许它访问专用/本地网络。
4. 首次启动时选择或接受数据目录。默认应用数据目录是 `%APPDATA%\WinAirReceiver`。
5. 可按需设置：
   - 接收器名称，
   - AirPlay 密码，
   - 输出设备，
   - 是否跟随 Windows 默认输出设备。
   - 本地 web service / file upload / status page，
   - 接收文件夹。
6. 如果接收器没有运行，从托盘菜单启动。
7. 在 iPhone/iPad 上打开 AirPlay 音频选择器，选择接收器名称。
8. 播放音频。

托盘 tooltip/menu 会显示简要播放状态。诊断窗口和诊断导出也在托盘菜单里。

## 日志和诊断

默认设置和日志目录：

```text
%APPDATA%\WinAirReceiver
```

运行日志默认保留 5 天，并在日志启动时自动清理更旧的 `winaireceiver-*.jsonl` 文件。

诊断导出会生成 zip，包含：

- 诊断摘要，
- 发现自诊断（`discovery-diagnosis.json`），
- 排障提示，
- 脱敏后的设置，
- Now Playing 快照，
- remote-control 快照，
- 脱敏后的 JSONL 日志。

诊断窗口可以执行 `Check discovery`，并在缺少 Windows 防火墙规则时通过 `Repair firewall` 只提权修复命令本身，添加针对当前 exe 的专用网络入站规则。

程序设计上不会记录 RAOP 私钥材料、解密后的会话 key、AirPlay 密码、完整 Authorization 头或原始封面图片字节。

文件上传使用本地 HTTP raw `PUT /upload`，文件名可通过 percent-encoded UTF-8 的 `X-Filename` header 传入。上传会先写入接收文件夹内隐藏的 `.incoming` staging 目录，flush 后再移动到最终文件名；默认单文件上限 4 GB，硬上限 64 GB，并保留 1 GB 磁盘余量。

状态页提供 `/api/status` 和 `/api/artwork`，展示接收器状态、Now Playing、封面、音量和上传控件。状态 API 不公开发送端 IP、选中的本地地址或原始异常文本。

便携数据目录、开机登录后自启动和无人值守运行说明见 [docs/headless.md](docs/headless.md)。不要把 WinAirReceiver 注册成 Windows Service；它需要交互式用户会话里的音频设备。

## 从源码运行

需要直接从仓库启动托盘程序时，按这一节走，不要先看 release 验证脚本。
如果只是本地启动应用，不需要先打发布包，也不需要先跑 P5 release 验证脚本。

1. 用 `cmd.exe` 进入仓库根目录：

   ```cmd
   cd /d "G:\git repositories\WinAirReceiver"
   ```

2. 确认 .NET 10 SDK 可用。这个仓库可以使用本地 SDK：`.\.dotnet\dotnet.exe`；如果你安装的是全局 SDK，把下面命令里的 `.\.dotnet\dotnet.exe` 换成 `dotnet`。

   ```cmd
   cmd /c .\.dotnet\dotnet.exe --info
   ```

3. 首次运行前先 restore。做过这一步后，后面的 `--no-restore` 命令才有意义。

   ```cmd
   cmd /c .\.dotnet\dotnet.exe restore .\WinAirReceiver.sln
   ```

4. 从源码启动 Windows 托盘接收器：

   ```cmd
   cmd /c .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj -- --config-dir artifacts\dev-run
   ```

   项目路径后面的 `--` 很重要：它后面的参数才会传给 `WinAirReceiver.Windows.exe`。

5. 看系统托盘里的 WinAirReceiver 图标。这个命令会一直运行，直到你从托盘菜单选择 `Exit`。
6. 如果需要覆盖内置 RAOP 兼容 key，可以点 `Select RAOP key file...`，手动选择本地 `.b64` key 文件。配置了外部 key 后，它必须能成功加载；如果文件缺失或格式错误，请清除该设置以回到内置兼容 key。不要把 key 内容粘贴到命令行里。
7. 如果 Windows 防火墙弹窗，允许专用/本地网络访问。
8. 如果接收器还没运行，从托盘菜单启动 receiver。
9. 在 iPhone/iPad 上打开 AirPlay 音频选择器，选择接收器名称。

按上面的命令运行时，设置和日志会写到 `artifacts\dev-run`。如果想使用正常的 `%APPDATA%\WinAirReceiver` 数据目录，去掉 `-- --config-dir artifacts\dev-run`。

如果只是想跑一个会自动退出的源码 smoke：

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj -- --smoke --config-dir artifacts\readme-source-smoke
cmd /c type artifacts\readme-source-smoke\smoke-result.txt
```

## 从源码构建和验证

运行 Core smoke tests：

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
```

构建 solution：

```cmd
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-verify\
```

运行完整 release 验证：

```cmd
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
```

运行 fresh-machine-style release smoke：

```cmd
cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore
```

准备发布版 exe 的 iPhone 播放回归 harness：

```cmd
cmd /c scripts\p5w3-iphone-playback-regression.cmd -NoRestore -PrepareOnly
```

## 已知边界

- 仅支持 AirPlay 1 / RAOP 音频。
- 本地 web service 只用于文件接收和后续状态页，不是网页音频接收端。
- 不支持 AirPlay 2。
- 不支持视频播放、屏幕镜像、DRM 播放、网页接收端、云中继、NAT 穿透或远程账号。
- 同一时间只支持一个活跃发送端。
- DACP 远程控制依赖发送端广播匹配的 `_dacp._tcp.local.` 服务。
- Windows 会把物理媒体键交给最近活跃的媒体会话；其他播放器可能获得按键，这是 SMTC 的正常仲裁行为。
- system-audio sender 仍是实验性预览，外部 RAOP 硬件互操作尚未作为 0.3.0 的完成条件。
- 路由器 multicast 过滤、公用网络防火墙规则、VPN 或 UDP `5353` 被阻止都可能导致发现失败。
- Wi-Fi/网络切换可能中断播放。接收器会尽量避免在近期 RTP 活动中误重启，但 iOS 拥有 AirPlay 发送端会话，真实断网后可能需要重新连接。
- 输出设备物理拔插/重连已有恢复代码，但还不是穷尽硬件压力测试过的能力。

当前发布说明见 [docs/release-notes.md](docs/release-notes.md)。

## 仓库结构

```text
src/
  WinAirReceiver.Core/      协议、音频、网络、诊断、播放状态和控制核心。
  WinAirReceiver.Poc/       命令行 PoC 宿主。
  WinAirReceiver.Windows/   Windows 托盘宿主。

tests/
  WinAirReceiver.Core.Tests/

docs/
  roadmap.md
  build.md
  release-notes.md
  release-packaging.md
  headless.md
  legal-notes.md
```

## 许可证

GPL-3.0-or-later。详见 [LICENSE](LICENSE) 和 [docs/legal-notes.md](docs/legal-notes.md)。
