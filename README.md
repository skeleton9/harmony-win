# 鸿传 HarmonyWin

Windows x64 桌面端，配合手机系统华为分享使用。

[下载 Windows x64 便携版](https://github.com/skeleton9/harmony-win/releases/latest) · [使用说明](使用说明.txt)

在 Release 页的 Assets 中下载 `HarmonyWin-0.1.7-x64.zip`，完整解压到可写目录后启动 `app\HarmonyWin.exe`。请保留 `app` 同级的 `.sdk` 目录，包内已包含所需的 .NET 桌面运行时。升级前请从托盘退出鸿传，保留原目录下的 `state` 和 `Received`。

## 功能与边界

- 关闭窗口保留托盘图标。单击托盘图标恢复，右键退出。没有配置开机自启。
- 文件拖放、多选、右键菜单都会先加入清单。菜单可在齿轮中开关，Windows 11 可在“显示更多选项”中找到“通过鸿传发送”。经典菜单一次多选受资源管理器自身限制，可拖入更多文件。
- 选择可接收设备后再点击发送。一个批次一次确认，支持取消。手机主动发送时电脑弹出确认窗口，需在 30 秒内确认。每次接收均需同意。
- 默认接收位置是 Windows“下载”目录下的 harmony-win-received。移动系统下载目录后，下次启动时默认位置会随之更新。旧版 Received 中的文件和历史记录保留在原处。
- 点击右上角齿轮或右键托盘图标，选择“更改接收文件夹”，浏览或输入可写的本地文件夹后保存。选择“恢复默认”后也需要保存。自定义路径保存在 state/inbox.txt，优先于默认位置，从下一次请求开始生效。磁盘离线时请重新连接或更改目录。
- 单击成功记录打开文件所在目录，单文件请求资源管理器选中文件。跨目录批次会显示路径菜单。失败记录显示原因。最近 60 条成功记录包含本地路径，保存在 state/history.json，点击行末“×”或按 Delete 移除单条，点击标题旁或齿轮菜单的“清空”并确认可移除已结束的记录。操作只写入历史列表，不删除文件，不中断传输。state/transfers.jsonl 只记录传输时间、方向、字节数和完成状态等诊断信息。请勿分发 state，其中包含设备私钥。
- 同一可信局域网下使用，不支持文件夹、断点续传或华为账号免确认。运行时显示的附近设备名仅作为提示。非华为官方产品。旧 CLI 入口 HarmonyWin.cmd 仅供调试，勿与桌面端同时启用。

## 验证

2026-12-27，联想 Windows 电脑与Mate 60 Pro使用原生华为分享。电脑通过已注册的资源管理器菜单命令把三份文件加入同一实例并发送，手机端确认收到。手机原样回传，桌面出现接收确认。15:46:07 发送完成，15:50:37 回传接收完成。两个时间包含人在手机上操作的间隔，不代表传输用时。每方向合计 134,882,746 字节。

| 文件 | 字节 | SHA-256 与逐字节比对 |
|---|---:|---|
| JPG | 412,548 | 一致 |
| MP4，720p，5 秒 | 252,470 | 一致 |
| ZIP，128 MiB | 134,217,728 | 一致 |

校验明细和测试样例仅保存在本机。实测后调整了设备刷新、列表布局和历史定位，收发协议不变。未测试 GB 级文件或长时间连续传输。桌面拖放使用 WinForms 模拟事件测试，右键注册、托盘隐藏及恢复、收发历史目录打开已在本机验证。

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
- .\validation\ui\smoke.ps1 验证拖放、去重、未选设备禁用发送、托盘等。 .\validation\loop.ps1 在PowerShell 7.6+ 里用两个独立身份对三份样例进行往返校验，临时文件在 state 下。
- .\validation\verify.ps1 默认在“下载”目录下的 harmony-win-received 内按字节数及 SHA-256 匹配样例。验证自定义目录或旧版收件时通过 -ReceivedPath 指定对应文件夹。复测建议传入 -Since 参数排除旧文件。
