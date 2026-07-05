# WinAirReceiver

WinAirReceiver 是一个 Windows 本地局域网 AirPlay 1 / RAOP 音频接收器，目标是让 iPhone/iPad 能在系统 AirPlay 列表中选择 Windows 电脑并播放声音。

当前状态：PoC 协议链路和 Week 3 音频诊断已完成。发现、RTSP/RAOP 握手、RTP UDP 收包、RAOP AES 解密、ALAC 帧诊断以及 ALAC 到 PCM buffer 重建已经实现，并已通过真实 iPhone 流量手动验证。下一阶段是 WASAPI shared-mode 播放。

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
- 架构：协议核心库 + PoC 命令行宿主 + 后续 Windows 托盘宿主。

## 构建

本仓库目标是 .NET 10。使用本地 SDK 时运行：

```powershell
.\.dotnet\dotnet.exe build .\WinAirReceiver.sln
.\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
```

## 许可证

GPL-3.0-or-later。详见 `LICENSE` 和 `docs/legal-notes.md`。
