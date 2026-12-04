# WinAirReceiver 0.1.0 代码安全审计报告

| 项 | 内容 |
| --- | --- |
| 项目 | WinAirReceiver — Windows 本地网络 AirPlay 1 / RAOP 音频接收端 |
| 版本 | 0.1.0 |
| 审计日期 | 2026-07-08 |
| 审计者 | Opus 4.8（逐文件一手审阅，约 30 个核心文件，覆盖全部领域） |
| 裁决复核 | Fable 5（**已完成**，见附录 A）—— 因子 agent 持续 429 限流，改由主循环切换为 Fable 5 直接裁决 |
| 审计范围 | `Core` / `Poc` / `Windows` 三个项目，约 11,600 行 C#，重点：协议解析、RAOP 密码学、认证与日志脱敏、ALAC 解码与音频管线、并发与资源生命周期 |
| 方法 | 静态一手代码审阅（未运行构建/测试）；结合威胁模型逐条推导可达性与影响 |

> 说明：本报告除“测试与构建”一节整合了一个在限流前跑完的辅助 agent 结论外，其余全部为审计者一手分析，非二手转述。

---

## 0. 威胁模型（阅读前必读）

本项目所有被解析的字节都来自网络，在局域网内可被攻击者控制：mDNS/DNS（UDP 5353）、RTSP（TCP 5000）、RTP（UDP）、SDP、DMAP、ALAC。三点关键前提：

1. **RAOP 的 RSA“私钥”是公开已知的**。它是 AirPort Express / Shairport4w 内置密钥，由 `scripts\import-shairport4w-raop-key.ps1` 从 Shairport4w 源码中提取。后果：局域网攻击者可以用这把公开密钥**完整地建立一个合法 RAOP 会话**（用它 RSA 封装自己选定的 AES 会话密钥、发送自己的 IV），从而**精确控制解密后的 ALAC 明文与 fmtp 参数**。因此 ALAC/fmtp 输入是“攻击者选定”的，而非“解密后随机”。这把密钥本身不构成机密性防线，只是兼容性垫片，所以针对该密钥的填充预言、密钥零化等问题天然为低危。
2. **默认配置无密码**（AirPlay 密码是可选项）。因此“未认证攻击面”就是默认部署面。
3. 因为是 C#/.NET，威胁不是经典内存破坏，而是：未捕获异常打断接收线程（DoS）、无界分配（内存耗尽 DoS）、死循环（CPU DoS）、长度/偏移算术溢出、缺边界检查引发的异常。

---

## 1. 结论摘要

对其目标场景（家庭局域网内的 AirPlay 1/RAOP 接收端）而言，这是一份**质量很高、有安全意识**的代码。密码学处理、密钥/密文卫生、日志脱敏、ALAC 位级边界检查、WASAPI 的 COM 生命周期、资源释放都做得细致；架构清晰、零外部依赖。

唯一的**系统性弱点**贯穿始终：**攻击者可控的长度/计数字段被直接用于分配内存，缺少上界合理性校验。** 这引出一小簇拒绝服务问题。结合“RAOP 密钥公开”这一前提，攻击者可注入**选定字节**触达 ALAC 解码器与 fmtp 解析器；在默认无密码配置下，这些均为未认证可达。

**发布结论（审计者意见，待 Fable 裁决）：** 面向可信家庭局域网，**可有条件发布**。两处输入尺寸上界修复（H1、H2）成本极低，建议作为发布门槛；其余为发布后加固项。**未发现机密性泄露或远程代码执行类问题**——影响上限是“对自己家里网络的 DoS”。

---

## 2. 架构评估

- `Core` / `Poc` / `Windows` 分层清晰；以接口切分关注点（`IPcmAudioSink`、`IRtspRequestAuthenticator`、`IRaopAesKeyDecryptor`、`IDacpRemoteControlTransport`、`INowPlayingSink`），协议逻辑可独立测试。
- **零外部 NuGet 依赖**（已核实）——mDNS/DNS-SD、RTSP、RTP、SDP、ALAC、RAOP 密码学全部自研在库内，供应链攻击面极小。
- 分阶段（stage）的结构化 JSONL 日志 + 在 formatter 层统一脱敏，是很好的可诊断性基础。
- 异常隔离总体良好：RTSP 循环、Apple-Challenge、ANNOUNCE/SDP/base64/AES 解密、mDNS 接收循环、DACP 的 mDNS 解析都对不可信操作做了 try/catch。下文的缺陷点都是“某个异常类型漏出了 catch 过滤器”。

---

## 3. 系统性根因（一句话）

> **攻击者可控的 16/32 位长度与计数字段，未经上界校验就流入 `new T[n]` 与 `checked` 乘法。** 涉及 ALAC 采样数、fmtp `SamplesPerFrame`、RTSP `Content-Length`、DNS 记录计数。位级*读取*都有边界检查（这部分做得好）——缺的是从“声明但未验证的量级”推导*分配尺寸*时的上界。

一次性修好这一类（若干处范围检查），可同时关闭 H1、H2、M6、L2。

---

## 4. 高危（High）

### H1 · ALAC 采样数无上界 → 未认证 DoS（音频循环被杀 / 进程 OOM）

**位置：** `Alac/AlacFrameDecoder.cs:124-136, 205, 261, 272, 666, 733-742`；`Raop/RaopAudioFormat.cs:21-47`；`Rtp/RtpUdpSession.cs:160, 235`
**类别：** 健壮性 / DoS · **可达性：** 默认配置下未认证可达

`RaopAudioFormat.TryCreate` 只校验了 `Values.Count >= 12`，对数值**不做任何范围校验**，因此 `SamplesPerFrame = fmtp.Values[1]` 可被攻击者取到 `int.MaxValue`。另一条独立路径：ALAC 部分帧（partial frame）的 `explicitSampleCount` 仅在 `> int.MaxValue` 时才拒绝。二者都会流入：每声道 `new int[sampleCount]`（压缩路径还有第二份 shifted-bits 缓冲）+ PCM `byte[]`，以及 `expectedPcmBytes = checked(sampleCount * channels * bytesPerSample)`。

- 超大值 → `checked` 乘法抛 `OverflowException`；
- 上亿量级 → 数百 MB~GB 分配 → `OutOfMemoryException`。

而 `RtpUdpSession.ProcessAudioPacket` 只捕获 `ArgumentException/InvalidOperationException/CryptographicException`（`:235`），`OverflowException`/`OOM` 会逸出到接收循环的**外层兜底 catch（`:160`）** → **数据接收循环退出 → 该会话音频中断**；OOM 变体还可能拖垮整个进程。由于 RAOP 密钥公开，攻击者用一条 ANNOUNCE + 一个 RTP 包即可用选定字节触发。

**修复：** 在 `RaopAudioFormat.TryCreate` 中校验 `SampleSize == 16`、`Channels ∈ {1,2}`、`SampleRate` 合理（如 8k–192k）、`SamplesPerFrame` 合理（如 `1..16384`），否则拒绝；在 `AlacFrameDecoder` 中把 `explicitSampleCount` 限到 `format.SamplesPerFrame`（或硬上限 ≤16384）。合计约 15 行。

### H2 · RTSP 请求体无界缓冲 → 内存耗尽 DoS

**位置：** `Rtsp/RtspMessageReader.cs:26-45`
**类别：** 健壮性 / DoS · **可达性：** 默认配置下未认证可达

请求头有 1 MB 上限，但请求体按 `Content-Length` 读入 `List<byte>` **完全没有上限**。`Content-Length: 2000000000` + 慢速投喂，缓冲会朝 ~2 GB 增长 → `OutOfMemoryException`，且该异常不在连接层 catch 过滤器内（`RtspServer.cs:137`）。默认无密码时任意主机均可打开 TCP 5000。（合法最大请求体是封面图，仅数百 KB。）

**修复：** 给 `Content-Length` 设合理上限（如 4–8 MB），超限返回 `4xx`/关闭连接。`RtspMessageReader.cs:34` 处一处判断即可。

> 待 Fable 裁决的一点：此处 .NET 是抛出可捕获的 `OutOfMemoryException`，还是直接拖垮进程——决定 H2 是“杀连接”还是“杀应用”。无论哪种，修复都是加上限。

---

## 5. 中危（Medium）

### M1 · Digest nonce 非一次性 → 存在重放窗口

**位置：** `Rtsp/RtspDigestAuthenticator.cs:11, 235-249`
nonce 有效期 10 分钟；`IsKnownFreshNonce` 只校验“存在且未过期”，从不跟踪 `nc`，nonce 也不绑定 TCP 连接。局域网内被嗅探到的一次合法 `Authorization` 可在窗口内重放。
**修复：** nonce 一次性（认证成功即删除）或强制 `nc` 单调递增；缩短有效期；可选绑定连接。

### M2 · 接受了自己从未通告的 `Basic` 认证

**位置：** `Rtsp/RtspDigestAuthenticator.cs:52-55, 218-233`
服务端只用 `Digest` 发起挑战，但 `Authenticate` 会接受 `Basic` 头并比对 base64 解码后的明文口令——多余的降级攻击面（明文口令接受路径）。
**修复：** 删除 `Basic` 分支。

### M3 · RTSP 无连接数上限 / 无读取超时 → slowloris 与连接洪泛 DoS

**位置：** `Rtsp/RtspServer.cs:93`；`Rtsp/RtspMessageReader.cs`
`RunAsync` 对每个 accept 无上限地 `Task.Run(HandleClientAsync)`；`ReadAsync` 只带取消令牌、无空闲/读取超时。大量半开连接可无限期占用线程/套接字/增长中的缓冲。未认证可达。
**修复：** 限制并发会话数；增加空闲/读取超时。

### M4 · `ReplaceActiveSession` 在持锁期间执行约 1 秒的阻塞式释放

**位置：** `Rtsp/RtspServer.cs:191-216` → `RtspSessionState.Dispose` → `RtpUdpSession.cs:77`（`Task.WaitAll(…, 1s)`）
旧会话的释放发生在 `activeSessionLock` **内部**，而释放会阻塞等待 RTP 任务 join 最长 1 秒，从而在连接/SETUP 抖动时阻塞所有其他 RTSP 处理线程。非死锁，但有明显延迟/争用。
**修复：** 持锁只做引用交换，释放旧会话放到锁外。

### M5 · Windows 宿主：`StartAsync` 漏捕异常类型 / async-void 自动启动吞异常

**位置：** `Windows/ReceiverHost.cs:116, 236, 290`
catch 过滤器漏了 `UnauthorizedAccessException`（受保护的配置目录 `Directory.CreateDirectory :236`、或受保护的密钥文件 `File.ReadAllText :290`），且托盘自动启动是 fire-and-forget，进程无 `Application.ThreadException`/`AppDomain.UnhandledException` 处理器（辅助审阅亦印证）。受保护路径场景会表现为未处理/未观察的故障。
**修复：** 扩大 catch 过滤器；安装 WinForms 全局异常处理器；自动启动经由带上报的包装方法。

### M6 · fmtp `int.Parse` 抛出未捕获的 `OverflowException`

**位置：** `Sdp/RaopFmtp.cs:22`；`Rtsp/RtspServer.cs:450`
`HandleAnnounce` 只捕获 `FormatException/ArgumentException`，因此 `a=fmtp:… 99999999999 …` 会以 `OverflowException` 逸出并拆掉该连接（未观察异常）。
**修复：** 改用 `int.TryParse` 并做范围校验（并入 H1 的 fmtp 修复）。

---

## 6. 低危 / 提示（Low / Info）

- **L1 · DACP 出站端点未受约束（类 SSRF）。** `Control/MdnsDacpRemoteEndpointResolver.cs` 从局域网通告的 mDNS 中解析目标 host:port（攻击者可通告一个匹配 DACP-ID 的服务指向任意地址，含回环）；随后 `DacpHttpRemoteControlTransport` 向 `http://addr:port/ctrl-int/1/…` 发 GET。受 2 秒超时限制、由用户点击托盘触发、路径/方法固定、响应体不使用。**修复：** 将解析地址约束为发送方 RTSP 远端 IP（已是回退值）或私网/非回环范围。
- **L2 · 集合按不可信 16 位 DNS 计数预分配容量。** `Mdns/DnsPacketReader.cs:19, 78` 从攻击者头部计数（最多 65535 / ~196k）预分配 `List` 容量 → 每个构造包 ~0.5–1.5 MB。循环本身有良好隔离（`MdnsPublisher.cs:75` 捕获 `FormatException`）。**修复：** 不要按不可信计数预分配。
- **L3 · 每个 RTP 包新建一次 AES。** `Raop/RaopAesCbcAudioDecryptor.cs:38-44` 每包 `Aes.Create()`+transform（每秒数百次）——语义正确（IV 每包重置）但热路径 GC 压力大。**修复：** 缓存每会话 `Aes`，调用 `DecryptCbc`。
- **L4 · `remote-control.json` 导出绕过脱敏器。** `Windows/DiagnosticsLogExporter.cs:36` 直接序列化 `snapshot.RemoteControl`。当前安全（`DacpRemoteControlStatus` 只含长度/非机密字段），但若未来新增字段则脆弱。**修复：** 走脱敏器，或加回归测试断言。
- **L5 · `DevelopmentRaopKeyAutoDetect` 在发布版默认 `true`。** `Windows/WindowsReceiverSettings.cs:22`——一个“开发期便利”会向上回溯 8 层目录寻找 `.secrets\raop-key.b64`。已被 fresh-machine smoke + reset 缓解，但对已发布应用是意外默认。**修复：** 发布版默认 `false`。
- **L6 · DPAPI 未使用应用级 entropy。** `Windows/WindowsDataProtector.cs`——`CurrentUser` 作用域正确；加 entropy 可阻止同一用户下的其他进程解密（低价值的）AirPlay 口令。属纵深防御项。

---

## 7. 测试与构建（整合已完成的辅助审阅）

- **最重要的测试缺口：没有“错误口令被拒绝”的测试**——若某次回归让 Digest 认证器接受了错误口令，整个测试套件与发布门都不会发现。应补：错误口令、被篡改的 `response`、非本机签发的 nonce 等负例。
- 无对抗性解析/解码测试（畸形 RTSP/ALAC/`Content-Length`）；Windows 宿主与 Poc CLI 解析器零测试；断言普遍是一长串 `&&`，失败时无法定位是哪一项。手写测试运行器本身健全（正确传播退出码）。
- 构建加固良好：`Nullable`、`TreatWarningsAsErrors`、未启用 trimming（鉴于 `System.Text.Json` 反射，这是正确选择）、发布包排除 PDB。不足：无程序集 `<Version>`（发布为 1.0.0.0）、跨平台 Poc 可达的 Bcrypt P/Invoke 缺 `[SupportedOSPlatform("windows")]`、Poc 的 `--airplay-password` 经进程参数暴露。

---

## 8. 值得保留的优点（一手核实）

- **ALAC `AlacBitReader` 完全边界安全**——每次读取都检查、到末尾返回 `false`、无越界读。Rice/zero-run/预测器解码均有界（zero-run 长度按剩余样本校验、`k` 校验、预测器每步重新截断到 16 位）。
- **DNS 名称解压已加固**（深度上限 8、指针/标签边界、截断 → `FormatException`）；**RTP 载荷范围计算防越界读**；**DMAP 解析器逐字段按剩余长度校验并限制嵌套深度**。
- **Digest 认证要害处扎实**：加密安全 nonce（`RandomNumberGenerator`）、`CryptographicOperations.FixedTimeEquals` 定时比较、**每个候选口令都必须包含配置口令**——那套宽松的 AirPlay/Shairport4w 兼容（大写中间哈希、多编码、uri/method 变体）**并非口令绕过**。
- **密钥/口令卫生扎实**：AirPlay 口令从不明文落盘（`[JsonIgnore]` + DPAPI，旧明文迁移即删除）；脱敏递归/大小写不敏感，且导出历史 JSONL 时逐行重脱敏；`.gitignore` 覆盖 `.secrets/`/日志/artifacts；密钥导入脚本从不回显密钥字节。
- **WASAPI sink**：单锁线程安全、各路径（含重初始化）COM `FinalReleaseComObject` 生命周期正确、16 位增益 clamp 正确、COM 异常被隔离并可恢复。
- **资源生命周期**：UDP 端口租约与运行时在所有路径释放；RTP 循环可取消并 join；运行时按序拆解。

---

## 9. 0.1.0 修复优先级建议

**建议作为发布门槛（成本低、收益高）：**
1. **H1** — 在 `RaopAudioFormat.TryCreate` 做 fmtp 范围校验 + 限制 ALAC 采样数（~15 行）。
2. **H2** — 限制 RTSP `Content-Length`（~2 行）。

**紧随其后（本里程碑内）：**
3. **M2**（去掉 `Basic`）、**M6**（fmtp `TryParse`）——琐碎，并入第 1 项。
4. **M1**（nonce 一次性）、**M3**（连接数上限 + 读取超时）。
5. **M5**（WinForms 全局异常处理 + 扩大 catch）。
6. 补“错误口令被拒”测试 + 少量畸形输入解析测试。

**发布后 / 可选：** M4（缩小锁范围）、L1（DACP 端点约束）、L2/L3（分配优化）、L4/L5/L6（卫生项）、程序集 `<Version>`、`[SupportedOSPlatform]`。

---

## 10. 过程说明与待办

- 本次辅助 agent 编队（含 Fable）在启动时遭遇账号级 429 限流，故审计者以 Opus 一手完成全部基础审阅，报告内容均经一手核实。
- **Fable 5 裁决复核已完成**（严重度校准、误报排查、独立发布结论、+ UI/易用性/功能路线图建议）——因裁决子 agent 持续 429 限流，改由主循环切换为 Fable 5 直接产出，见**附录 A**（裁决）与**附录 C**（改进建议）。裁决过程新增确认了 M7、L7 两项，并将 M2/M4 降级。

---

## 附录 A · Fable 5 裁决复核与改进建议

> 说明：因裁决子 agent 持续遭遇账号级 429 限流，改由主循环切换为 Fable 5 模型直接产出。裁决前补读了 4 个此前未被一手覆盖的文件（`Sdp/SdpParser.cs`、`Playback/TextParametersParser.cs`、`Playback/NowPlayingProgress.cs`、`Mdns/DnsPacketWriter.cs`），使裁定建立在事实而非推测上。

### A.1 逐条裁定

| 编号 | 裁定 | 要点 |
| --- | --- | --- |
| H1 | **确认 High** | 外层 catch(`RtpUdpSession.cs:160`)确实使其成为**可靠的每会话音频中断**而非整进程崩溃；fmtp 巨大 `SamplesPerFrame` 下，第一个数据包就在 header 解析阶段的 `checked` 乘法(`:205`)抛 `OverflowException`，无需精心构造帧。确定性、默认未认证。上亿量级的 OOM 变体会真实分配数百 MB~GB + 上亿次循环。修复≈15 行，**卡发布**。 |
| H2 | **确认 High（与 M3 合并）** | `List<byte>` 增长到 ~2GB；OOM 不在 `HandleClientAsync` catch 过滤器(`:137`)→ 逸出为**未观察任务异常**（.NET 默认不崩）。单连接=瞬时 ~2GB 峰值（可存活），但结合 M3（无连接上限）多连接并发即真实内存耗尽。修复=1 行，**卡发布**。 |
| M1 | 确认 Medium（家用可视为 Medium-low） | 需交换网/Wi-Fi 嗅探；无口令仍无法伪造新请求。发布后。 |
| M2 | **降为 Low** | 利用仍需口令；本质是"删 15 行死代码"的姿态加固。顺手做。 |
| M3 | 确认 Medium | H2 的放大器 + slowloris。至少加读超时（可与 H2 一并卡发布）。 |
| M4 | **降为 Low-Medium** | 单发送方家用场景 churn 罕见；属延迟/争用而非安全。发布后。 |
| M5 | 确认 Medium | 健壮性/体验（坏目录/坏密钥路径致异常退出）。发布后打磨。 |
| M6 | 确认，并入 H1 修复 | fmtp `int.Parse` 溢出。 |
| L1–L6 | 确认 Low/Info | 见正文。 |
| **M7（新）** | **新增 Medium** | **`NowPlayingProgress` 除零 → 未捕获异常拆连接。** `NowPlayingProgress.cs:11-13`：`/(double)SampleRate` 除零得 ±Infinity/NaN，随后 `TimeSpan.FromSeconds(Infinity)` 抛 `OverflowException`、`FromSeconds(NaN)` 抛 `ArgumentException`。触发：攻击者 fmtp 令 `SampleRate=0` → SET_PARAMETER 带 `progress` → `RtspServer.cs:582` 求值即抛 → 未包 try → 拆连接。默认未认证、确定性。与 H1 的"fmtp 校验 `SampleRate>0`"一并关闭。 |
| **L7（新）** | **新增 Low + 易用性** | **接收器名/端口无长度与范围校验。** `DnsPacketWriter.WriteName` 对 >63 字节标签抛 `InvalidOperationException`、`AddSrv` 对 `RtspPort` 的 `checked((ushort))` 对 >65535 抛 `OverflowException`。名称/端口是本地用户设置（非攻击者可控），但会让接收器**启动即 Faulted**、报错晦涩。设置层校验/截断即可（同时缓解 M5 的糟糕体验）。 |

**补读后澄清为"非问题"（供放心）：** `SdpParser.cs` 干净（仅按行取 `a=` 键值，不做数值解析、无无界循环、不抛异常）；`TextParametersParser.cs` 干净（数值解析在上层用 `TryParse`）；`DnsPacketWriter` 对**攻击者**输入安全（响应字段来自本机），唯一暴露即 L7 的本地误配。

### A.2 系统性根因裁定

审计者的"**对攻击者可控长度/计数字段缺上界校验**"是**准确的主根因**，统一了 H1/H2/M6/M7/L2。补充一条**同源第二根因**：**过窄的异常 `when` 过滤器**——H1 的 Overflow/OOM、H2 的 OOM、M5 的 UnauthorizedAccessException、M6/M7 的 Overflow/Argument 都从"只列了几种预期类型"的 `catch when` 里漏出。根治之道是 **validate-then-parse（先校验再解析）**，并给每个进入解析/解码的循环体加一层 per-message 宽兜底（记录并丢弃该消息，**绝不杀循环/连接**）。这两条根因值得做一次全库梳理。

### A.3 优先级修复清单

**应卡 0.1.0 发布（未认证、确定性、成本≈0）：**
1. fmtp 全字段范围校验（`SampleSize==16`、`Channels∈{1,2}`、`SampleRate>0` 且合理、`SamplesPerFrame` 1..16384）——一次关闭 H1 主路径、M6、M7。（~15 行）
2. ALAC `explicitSampleCount` 上限。（~3 行）
3. RTSP `Content-Length` 上限。（~2 行）

**建议同批（廉价）：** 4. `RtspMessageReader.ReadAsync` 加读/空闲超时（缓解 H2 放大与 M3 slowloris）。 5. 给 RTP 数据 / RTSP 请求处理循环体加宽兜底 catch（坏消息只丢该消息）。

**发布后：** M1、M2、M4、M5、L1–L7、设置层校验、程序集 `<Version>`、`[SupportedOSPlatform]`、补"错误口令被拒"测试。

### A.4 发布就绪结论

面向"可信家庭局域网"的既定场景，**0.1.0 可有条件发布**。无机密性泄露、无 RCE、无越权——密码学/密钥/脱敏/位级边界均已核实扎实，架构干净、零依赖。真正该在发布前落地的，是三处**未认证、确定性、修复成本近乎为零**的输入上界校验（清单第 1–3 项，本质是同一个 fmtp/尺寸校验补丁）——这不是"高危漏洞焦虑"，而是"花 ~20 行把一整类 LAN DoS 一次性堵死"的高性价比收尾。做掉这批并补一个"错误口令被拒"测试后，0.1.0 达到可对外发布的质量线；其余（M/L 与体验项）作为 0.1.x 打磨。

---

## 附录 C · Fable 5 改进建议（UI 美化 / 易用性 / 功能路线图）

### C.1 UI 美化

**核心判断：不要为美观推倒 WinForms 重来。** 项目哲学是"托盘优先、单文件、无安装、自包含 win-x64"——这是产品优势（下载即用、零依赖）。全面转 WinUI 3 会引入 Windows App SDK 运行时依赖、破坏零依赖；Avalonia 虽可单文件但引入大依赖与新学习曲线。分级建议：

- **快速见效（仍用 WinForms）：** ① "正在播放"小窗（封面 + 标题/艺人 + 进度条 + 音量条 + 播放/上一首/下一首，复用现有 DACP 控制与 `NowPlayingState`），双击托盘弹出。② 托盘图标按状态区分（未运行/等待/播放中/故障）。③ Toast 通知（连接/断开/故障）。④ `DiagnosticsForm` 视觉统一（等宽日志字体、状态色、封面圆角占位）。⑤ 深色模式（`DwmSetWindowAttribute` 标题栏 + 手动配色，成本中、观感提升大）。
- **中期（想要"现代感"时）：** 仅把"主窗口 + Now Playing"用一个轻量 WebView2 面板承载（HTML/CSS 做卡片与动效），系统集成仍留 WinForms。收益：现代 UI 不牺牲系统集成；成本：WebView2 依赖（多数 Win10/11 已内置 Runtime）。
- **不建议：** 为纯美观整体迁移 WinUI 3。若未来功能扩张到需要富 UI（多房间/设备管理），再评估 Avalonia（跨平台 + AOT 单文件）作长期方向。

### C.2 易用性

**头号门槛（必须解决）：RAOP 私钥。** 现状要求用户"自备兼容密钥"，对普通用户是硬门槛。
- **现实：** 这把密钥是**公开已知**的 AirPort Express 密钥（Shairport4w/Shairport-Sync 用的同一把），不是"每台机器不同的秘密"，而是让接收器"看起来像 AirPort Express"的固定兼容垫片。**技术上内置进程序完全可行，也是所有开源 AirPlay 接收器的通行做法。**
- **但要分清技术可行 vs 法律/策略：** 该密钥源自 Apple 固件，内置有版权/商标顾虑；项目当前刻意不内置很可能正是出于此。这是**产品/法律决策**，应由维护者明确表态，而非技术障碍。
- **分级方案（越靠前越友好）：** ① 首次运行向导：无密钥时引导"一键从本机 Shairport4w 目录导入 / 选择 .b64 文件"，并解释原因（而非让用户读 README 跑 PowerShell）。② 图形化"导入密钥"步骤，内部复用现有 `RaopPrivateKeyLoader` 与导入脚本逻辑。③ 若维护者法律上接受：直接内置该公开密钥，彻底移除门槛——对易用性收益最大，需维护者拍板。

**其他易用性项：** 首次运行向导（数据目录/命名/密钥/开机自启/防火墙）；发现-连接失败**主动自诊断 + 一键修复**（查 Windows 防火墙是否放行本 exe、UDP 5353 是否被占/拦、是否同网段，给"点此添加防火墙规则"）；设置输入校验（名称/端口/目录可写，关联 L7/M5）；错误信息可读化（HRESULT/NTSTATUS→人话）；开机自启一键开关；故障 Toast 内置"导出诊断"按钮。

### C.3 功能升级路线图

**术语澄清（用户把 AirDrop 与 AirPlay 混用了，这很关键）：**
- **AirPlay 1 / RAOP（现状）**：音频串流。
- **AirPlay 2 音频**：多房间、缓冲播放、新配对认证（类 HomeKit 的 SRP/HKDF/ChaCha20-Poly1305 + PTP 时钟）。比 AirPlay 1 复杂，但**是最自然的下一步**。
- **AirPlay 视频 / 屏幕镜像**：**独立协议栈**（FairPlay 保护通道传 H.264；部分内容涉 DRM）。是"用户想要的视频"里**最接近可实现**的一条（参考 RPiPlay）。
- **"类 AirDrop 文件接收"**：与 AirPlay **完全不同**的栈——AWDL（Apple 私有 Wi-Fi ad-hoc）+ BLE 发现 + TLS/Apple 握手（逆向见 OpenDrop）。**Windows 无 AWDL 支持**，属重大、高风险、可能不切实际的研究级工程，**不是 AirPlay 接收器的自然延伸**。

**推荐优先次序（诚实版）：**
1. **近期：** 本报告的安全收尾 + 易用性（密钥门槛、向导、自诊断），让现有 AirPlay 1 音频人人可用。
2. **中期（首选协议扩展）：AirPlay 2 音频。** 收益高（兼容新 iOS），有开源参考（shairport-sync 的 AirPlay 2 分支、nqptp 做 PTP），风险中（认证/时钟同步是主要难点）。**最推荐的下一个大功能。**
3. **中远期：AirPlay 屏幕镜像**（若确实要"视频"）。比 AirDrop 现实得多。障碍：FairPlay 握手逆向、低延迟 H.264 解码渲染、部分内容 DRM 灰区。建议作"实验性可选模块"，先只做非 DRM 场景。
4. **远期 / 不建议：Windows 上的 AirDrop 文件接收。** AWDL 在 Windows 无原生支持是硬障碍，投入产出比差。**替代方案（满足"把 iPhone 文件/视频弄到 PC"的真实诉求而避开 AWDL）：** 在本应用内加一个轻量本地接收服务——内置小型 HTTPS 上传页（iPhone 浏览器打开 `http://<pc>:port` 上传）、或 LocalSend 式自有局域网协议、或对接系统"网络接收"。几百行即可实现核心价值。若非要"原生 AirDrop 图标里出现这台 PC"，那需 AWDL 逆向 + 特定网卡，属独立立项、不建议纳入本接收器。

**一句话路线图：** 先把 AirPlay 1 打磨到人人可用 → 再上 AirPlay 2 音频 → 想要视频就做屏幕镜像（实验性）→ 想要传文件就做"局域网文件接收"替代方案，而非啃 Windows AirDrop。

## 附录 B · 一手审阅的文件清单（部分）

Core：`Raop/*`（AES/RSA/Apple-Challenge/Base64/密钥加载/DPAPI 相关）、`Rtsp/RtspDigestAuthenticator.cs`、`Rtsp/RtspServer.cs`、`Rtsp/RtspMessageReader.cs`、`Rtsp/RtspRequestParser.cs`、`Rtsp/RtspSessionState.cs`、`Rtsp/UdpPortLease.cs`、`Rtp/RtpPacketHeader.cs`、`Rtp/RtpUdpSession.cs`、`Alac/AlacFrameDecoder.cs`、`Alac/AlacFrameHeaderParser.cs`（含 `AlacBitReader`）、`Alac/AlacPcmBuffer.cs`、`Audio/WasapiSharedAudioSink.cs`、`Sdp/RaopFmtp.cs`、`Raop/RaopAudioFormat.cs`、`Mdns/DnsPacketReader.cs`、`Mdns/MdnsPublisher.cs`、`Playback/DmapTaggedMetadataParser.cs`、`Diagnostics/SensitiveLogRedactor.cs`、`Diagnostics/JsonLineLogFormatter.cs`、`Control/DacpHttpRemoteControlTransport.cs`、`Control/DacpRemoteControlService.cs`、`Control/MdnsDacpRemoteEndpointResolver.cs`、`Control/DacpRemoteControlStatus.cs`。

Windows：`ReceiverHost.cs`、`NetworkChangeRecoveryService.cs`、`WindowsReceiverSettings.cs`、`WindowsReceiverSettingsStore.cs`、`WindowsDataProtector.cs`、`DiagnosticsLogExporter.cs`、`ReceiverDiagnosticsSnapshot.cs`。

其他：`.gitignore`、`scripts/import-shairport4w-raop-key.ps1`，以及构建/测试配置（经辅助审阅）。
