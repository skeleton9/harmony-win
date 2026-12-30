# 鸿传 HarmonyWin

Windows x64 桌面端，支持原生鸿蒙设备的华为分享、iPhone 上的 Petal Interconnect 和 Mac 上的星河互联。

[下载 Windows x64 便携版](https://github.com/skeleton9/harmony-win/releases/latest) · [使用说明](使用说明.txt)

在 Release 页的 Assets 中下载对应版本的 Windows x64 ZIP 包，完整解压到可写目录后启动 `app\HarmonyWin.exe`。请保留 `app` 同级的 `.sdk` 目录，包内已包含所需的 .NET 桌面运行时。升级前请从托盘退出鸿传，保留原目录下的 `state` 和 `Received`。

## 功能与边界

- 关闭窗口保留托盘图标。单击托盘图标恢复，右键退出。没有配置开机自启。
- 文件拖放、多选、右键菜单都会先加入清单。菜单可在齿轮中开关，Windows 11 可在“显示更多选项”中找到“通过鸿传发送”。经典菜单一次多选受资源管理器自身限制，可拖入更多文件。
- 发送成功、失败或取消后，“待发送”都会保留所选文件，可以重试或换设备发送。发送时使用点击当下的清单。点“×”或“清空”只移除清单中的项目，已提交的任务继续执行。退到托盘时保留清单，退出应用后不保存。
- 选择可接收设备后再点击发送。一个批次一次确认，支持取消。对方主动发送时电脑弹出确认窗口，需在 30 秒内确认。每次接收均需同意。
- 对方确认收齐全部文件后显示“发送完成”。若数据已全部发出但缺少完整回执，记录会显示“已发出，未收到确认”。请先在对方设备上核对文件，避免重复发送。
- 默认接收位置是 Windows“下载”目录下的 harmony-win-received。移动系统下载目录后，下次启动时默认位置会随之更新。旧版 Received 中的文件和历史记录保留在原处。
- 点击右上角齿轮或右键托盘图标，选择“更改接收文件夹”，浏览或输入可写的本地文件夹后保存。选择“恢复默认”后也需要保存。自定义路径保存在 state/inbox.txt，优先于默认位置，从下一次请求开始生效。磁盘离线时请重新连接或更改目录。
- 单击成功记录打开文件所在目录，单文件请求资源管理器选中文件。跨目录批次会显示路径菜单。失败记录显示原因。最近 60 条成功记录包含本地路径，保存在 state/history.json，点击行末“×”或按 Delete 移除单条，点击标题旁或齿轮菜单的“清空”并确认可移除已结束的记录。操作只写入历史列表，不删除文件，不中断传输。state/transfers.jsonl 只记录传输时间、方向、字节数和完成状态等诊断信息。请勿分发 state，其中包含设备私钥。
- 同一可信局域网下使用，不支持文件夹、断点续传或华为账号免确认。运行时显示的附近设备名仅作为提示。非华为官方产品。旧 CLI 入口 HarmonyWin.cmd 仅供调试，勿与桌面端同时启用。

### Mac 星河互联

从 0.1.15 开始，鸿传也会在“附近设备”列出同一局域网内通过分享协议公布接收端口的电脑。Mac 和 Windows 连接同一可信局域网，打开 Mac 上的星河互联，保持设备可见。Mac 的广播名可能比系统设备名短，请同时核对名称和局域网地址。

- Windows 发到 Mac 时，在鸿传选择标为“可接收”的电脑，添加文件并发送，在 Mac 上确认接收。
- Mac 发到 Windows 时，在星河互联选择 HarmonyWin-Lenovo，在 Windows 核对来源后确认接收。

列表自动更新，也可按 F5 刷新。如果电脑显示“未开启接收”，请先在对方设备打开接收。鸿传不会把历史记录中的地址当作可发送目标。

2026-12-28，鸿传 0.1.15 与 MacBook Air 的星河互联完成 JPG 双向实测。首个请求等待接收确认超时，随后另一张 JPG 发送和回传均成功。Windows 保留原文件并为重名的回传文件添加序号。两份文件均为 65,470 字节，SHA-256 一致。Mac 上的视频和大文件尚未实测。

### iPhone 双向传输

在 iPhone 上打开 Petal Interconnect，保持亮屏，连接电脑所在的可信局域网。用手机选一张小图发给 HarmonyWin-Lenovo，核对电脑弹窗中的来源并点接收。反向测试时在鸿传选择可接收的 iPhone，发送测试文件并在手机确认。两个方向分别检查文件是否写入及能否正常打开。

0.1.12 已在 iPhone 11 的 Petal Interconnect 与 Windows 之间验证 JPG 双向传输。电脑同意接收后，如果手机交换了网络地址却迟迟没有开始协商，鸿传会根据收到的控制消息判断是否主动发起一次设备信息交换。其他 iPhone 机型、客户端及视频和大文件传输尚待真机验证。详见 [iPhone 接收诊断与测试记录](docs/iphone-receive.md)。

## 验证

2026-12-27，联想 Windows 电脑与 Mate 60 Pro 使用原生华为分享。电脑通过已注册的资源管理器菜单命令把三份文件加入同一实例并发送，手机端确认收到。手机原样回传，桌面出现接收确认。15:46:07 发送完成，15:50:37 回传接收完成。两个时间包含人在手机上操作的间隔，不代表传输用时。每方向合计 134,882,746 字节。

| 文件 | 字节 | SHA-256 与逐字节比对 |
|---|---:|---|
| JPG | 412,548 | 一致 |
| MP4，720p，5 秒 | 252,470 | 一致 |
| ZIP，128 MiB | 134,217,728 | 一致 |

校验明细和测试样例仅保存在本机。附近设备按局域网消息自动更新。只有公布有效文件服务端口的设备会出现在列表中，已开启接收的设备可以选中发送。未测试 GB 级文件或长时间连续传输。桌面拖放使用 WinForms 模拟事件测试，右键注册、托盘隐藏及恢复、收发历史目录打开已在本机验证。

## 从源码启动

在 Windows x64 上使用 Git 和 PowerShell 7。初次构建从微软和 NuGet 下载项目内依赖，解压前验证 SHA-512。需要离线构建时，可在根目录放入匹配版本的 sdk.zip 和 bc.zip。

```powershell
git clone --recurse-submodules https://github.com/skeleton9/harmony-win.git
Set-Location harmony-win
.\setup.ps1
.\build.ps1
.\app\HarmonyWin.exe
```

如果克隆时未指定子模块，请先执行 `git submodule update --init --recursive`。项目引用的 LumiShare.Core 及衍生工作须遵守 [上游许可](upstream/LICENSE) 的限制和传递条款。

## 构建与复测

测试文件不随源码提交。运行界面和回环测试前，使用 Python 3.11 以上版本、Pillow 及带 libx264 的 ffmpeg 执行 `python validation/make_fixtures.py`，生成样例及本次校验清单。测试会使用约 400 MiB 本地空间。

- 本机 SDK 10.0.405 在 .sdk 中，BouncyCastle.Cryptography 2.7.0 在 .bc，协议源码为 [LumiShare.Core](https://github.com/zhubowen-bot/huawei-share-windows) 657b09645fab4c0f2fbb69481a3ff622f700f59e。仅编译协议、发现、身份及传输部分，使用自行绘制的应用图标。许可见 upstream/LICENSE 和 .bc/LICENSE.md。
- 在 PowerShell 中执行 .\build.ps1 -Out candidate 进行离线发布。退出桌面版后使用 .\build.ps1 发布到 app。执行 .\package.ps1 生成包含桌面运行时的便携包，输出 ZIP 已存在时需先移走旧包。打包采用文件白名单，排除日志、身份和收件。
- .\validation\ui\smoke.ps1 验证 iPhone 协商、拖放、去重、托盘等。.\validation\loop.ps1 调用同一桌面程序集，用两个独立身份对三份样例进行往返校验，并检查 TCP、开场、邀约的顺序。临时文件在 state 下。
- .\validation\check_receiver_stages.ps1 检查构建时生成的接收器。构建时在 obj 中的副本加入 iPhone 收件处理和阶段通知，保留子模块原文。上游版本改变时若无法唯一匹配插入点，构建会报错。
- .\validation\send_completion.ps1 在本机回环中模拟设备确认后断连、回执丢失和确认不完整等情况，核对两端状态与文件哈希。加 -Baseline 可复现 v0.1.17 重复应答导致的误报。发送端适配同样只修改 obj 里的副本。
- `./validation/apple_loop.ps1` 和 `./validation/apple_loop.ps1 -Unmarked` 分别模拟带有和未带有 Apple 包名标记的发送端，校验握手、预览通道与文件内容。
- .\validation\verify.ps1 默认在“下载”目录下的 harmony-win-received 内按字节数及 SHA-256 匹配样例。验证自定义目录或旧版收件时通过 -ReceivedPath 指定对应文件夹。复测建议传入 -Since 参数排除旧文件。
