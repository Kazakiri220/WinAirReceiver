# WinAirReceiver

WinAirReceiver 是一个 Windows 本地局域网 AirPlay 1 / RAOP 音频接收器，目标是让 iPhone/iPad 能在系统 AirPlay 音频列表中选择 Windows 电脑并播放声音。

当前状态：release-candidate hardening 已完成到自动发布验证、fresh-machine-style smoke，以及发布版 exe 的真实 iPhone 播放回归。默认 IPv4 播放路径已验证通过。

## 功能

- Windows 托盘宿主，支持启动/停止接收器。
- AirPlay 1 / RAOP 本地网络音频接收。
- IPv4 mDNS/DNS-SD 广播 `_raop._tcp.local`。
- RTSP/RAOP 握手、RTP 音频接收、AES 解密、ALAC 解码、WASAPI shared-mode 播放。
- 接收器名称、输出设备选择、跟随 Windows 默认输出设备。
- Now Playing metadata、封面、进度、音量和静音处理。
- DACP 远程控制：播放/暂停、上一首、下一首。该能力取决于发送端是否广播 DACP endpoint。
- 可选 AirPlay 密码，认证日志会脱敏。
- 诊断窗口和诊断 zip 导出，导出内容包含脱敏设置和日志。
- Windows 托盘宿主的网络变化恢复。
- `win-x64` self-contained single-file 发布 exe。

## 当前边界

- 仅支持 AirPlay 1 / RAOP 音频。
- 不支持 AirPlay 2、视频播放、屏幕镜像、DRM 播放、网页接收端、云中继、NAT 穿透或远程账号。
- 默认发现和播放路径是 IPv4。IPv6 已有协议/Socket/绑定 groundwork，但仍是显式 opt-in，不默认启用。
- 同一时间只支持一个活跃发送端。
- 当前开发/测试播放需要配置兼容的本地 RAOP key 文件。fresh-machine smoke 会刻意验证仓库本地 `.secrets` 材料不会在仓库外被自动带入。

发布说明和已知问题见 [docs/release-notes.md](docs/release-notes.md)。

## 构建和验证

本仓库目标是 .NET 10。使用本地 SDK 时运行：

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
```

fresh-machine-style release smoke：

```cmd
cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore
```

发布版 exe iPhone 播放回归 harness：

```cmd
cmd /c scripts\p5w3-iphone-playback-regression.cmd -NoRestore -PrepareOnly
```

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
  legal-notes.md
```

## 许可证

GPL-3.0-or-later。详见 [LICENSE](LICENSE) 和 [docs/legal-notes.md](docs/legal-notes.md)。
