# HarmonyWin 真机验证版

双击 HarmonyWin.cmd，在可信局域网运行。先按根目录 README 初始化子模块并运行 setup.ps1，命令行工具使用项目内的 .NET SDK。手机开启华为分享，设为所有人可见（10 分钟）。不用安装手机软件。

- 输入小写 l 回车查看近期发现的手机。核对名称与地址，输入编号发送随机测试文本。
- 要发自己的文件，先输入 f 和一个空格，将本地文件拖进终端并回车。输入 l 回车后选择编号，核对目标后输入 send。输入 t 切回测试文本。
- 从手机分享给 HarmonyWin-Lenovo 时，核对来源，在电脑输入 y 回车接收，n 拒绝。仅接收单文件，测试上限 32 MiB。命令行版接收到 Windows“下载”目录下的 harmony-win-received，不读取桌面版自定义路径。尽快确认，超时可重试。
- 输入 q 回车退出。state 包含本机身份私钥与测试文本，请勿分享。设备名不能证明身份。
- 在项目目录执行 HarmonyWin.cmd --test 可运行本机回环自测。

## 2026-12-27 实测

联想电脑通过 WLAN 与Mate 60 Pro 系统华为分享互传 HarmonyWin-5b882696.txt。15:33:04 电脑发送成功。首次回传会话超时，重试于 15:34:10 收到 60 字节。fc.exe /b 比对无差异，两端文件 SHA-256 均为 93DFC056A1CF7A34000DE06418B1CD4B6445D6175120463EEB69A20E5B967801。照片、视频、批量和大文件未做真机验证。

使用 [LumiShare.Core](https://github.com/zhubowen-bot/huawei-share-windows) 657b09645fab4c0f2fbb69481a3ff622f700f59e，许可见 upstream/LICENSE。仅使用核心库，未使用官方图标。依赖 BouncyCastle.Cryptography 2.7.0。
