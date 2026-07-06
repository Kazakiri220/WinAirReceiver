# WinAirReceiver

WinAirReceiver 是一个 Windows 本地局域网 AirPlay 1 / RAOP 音频接收器，目标是让 iPhone/iPad 能在系统 AirPlay 列表中选择 Windows 电脑并播放声音。

当前状态：P0 PoC 生存线已完成，真实 iPhone 已验证发现、RTSP/RAOP 握手、RTP UDP 收包、RAOP AES 解密、ALAC 到 PCM、WASAPI shared-mode 播放、30 分钟稳定播放以及暂停/恢复/断开/重连生命周期。P1 first usable release 已完成到可发布边界：Windows 托盘宿主、`%APPDATA%\WinAirReceiver` 配置/日志基础、接收器名称设置、输出设备选择、诊断/日志导出和 self-contained single-file 发布脚本已经落地。

## 第一阶段范围

PoC 只验证核心链路：

- IPv4 mDNS/DNS-SD 广播 `_raop._tcp.local`。
- RTSP/RAOP 握手。
- RTP 音频包接收。
- AES/ALAC 解码链路。
- WASAPI shared mode 播放。
- JSONL 结构化日志。
- 单发送端独占，新连接替换旧连接。

暂不做：AirPlay 2、视频、镜像、网页接收端、云服务、metadata、封面、DACP、密码保护和 IPv6。

## 技术栈

- C# / .NET 10 LTS。
- 发布目标：`win-x64` self-contained single-file exe。
- 架构：协议核心库 + PoC 命令行宿主 + Windows 托盘宿主。

## 构建

本仓库目标是 .NET 10。使用本地 SDK 时运行：

```powershell
.\.dotnet\dotnet.exe build .\WinAirReceiver.sln
.\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
```

托盘宿主构建：

```cmd
.\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore
```

发布托盘宿主：

```cmd
scripts\p1w4-publish-windows.cmd
scripts\p1w4-release-smoke.cmd
```

## 许可证

GPL-3.0-or-later。详见 `LICENSE` 和 `docs/legal-notes.md`。
