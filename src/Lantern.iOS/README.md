# 闪传 Lantern · iPhone 和 iPad

`Lantern.iOS.csproj` 是一个 iPhone 和 iPad 通用目标。它和 Windows、Android 共享配对、文件校验、聊天与测速代码，界面全部使用 UIKit 原生控制器，不打包网页资源。下拉回弹由系统列表绘制，文档和图片预览由 Quick Look 管理。iPad 使用系统标签栏，宽屏聊天保留会话列表。使用 Xcode 26 SDK 构建后，iOS 26、iPadOS 26 会为系统控件应用 Liquid Glass。

## 在 Mac 上构建

默认组合是 .NET SDK 10.0.401、对应的 iOS 工作负载和 Xcode 26.6。这个 Xcode 包含 iOS 26.5 SDK。先在仓库根目录确认 `dotnet --version`，并用 `xcode-select` 或 `DEVELOPER_DIR` 选中对应的 Xcode。部署目标为 iOS 和 iPadOS 17 或更新版本。

```sh
dotnet workload install ios --version 10.0.401
dotnet build src/Lantern.iOS/Lantern.iOS.csproj -c Debug -r iossimulator-arm64 -p:EnableCodeSigning=false
```

上面的命令适用于 Apple 芯片 Mac。Intel Mac 将运行时目标改为 `iossimulator-x64`。安装过相应早期工作负载、并且使用 Xcode 26.0 的开发者，可以为模拟器或真机构建添加 `-p:LanternIosSdkVersion=26.0`。在切换版本时，先核对 [微软的 Xcode 与 .NET 工作负载对应关系](https://github.com/dotnet/macios/releases/tag/dotnet-10.0.1xx-xcode26.5-10318)。

真机调试使用 `ios-arm64`，由 Mac 上的开发签名和描述文件签名。项目内的 `ApplicationId` 用于源码标识，开发者可在本机通过 `-p:ApplicationId=…` 配置其团队拥有的标识。本项目通过 AltStore Classic 分发测试版。

## AltStore Classic 测试版

首次进入更新中心时，闪传同时读取 [Gitee 国内测试源](https://raw.giteeusercontent.com/altalatic/lantern-releases/raw/lantern-update-catalog/altstore-cn-beta.json) 和 [GitHub 国际测试源](https://raw.githubusercontent.com/altale0218/lantern-releases/lantern-update-catalog/altstore-beta.json)。两家服务会收到正常网络请求，闪传无需定位，也不发送设备名称或聊天记录。每条有效线路试读 3 次，每次最多读取 256 KiB，不落盘。两线共读取最多 1.5 MiB 样本，实际网络用量还包括清单、协议和缓冲开销。

优先选择版本较新、失败次数少的源，再比较订阅响应时间和考虑波动的预计下载耗时。速率包含连接和跳转开销，取成功样本的中位值（偶数取较低值）。波动是样本速率的标准差除以平均值。短时采样不能预测完整下载速度，HTTPS 请求失败率也不能代表底层丢包率。

请在常用网络下确认线路。确认前可重测或取消，确认后本机应用将记住该线路。需要更换时，在更新中心的「备用方式」中选「手动切换更新源」。新源校验失败时保留原线路。点击「打开 AltStore 添加源」并在 AltStore Classic 中确认，或复制链接在来源页添加。若已订阅，请选与现有订阅相同的线路。闪传不能代替用户管理 AltStore 中已有的订阅。保持 AltServer 可连接，使用原 Apple 账户重签。手动下载 IPA 是备用方式，校验后保存到“文件”。测试版与稳定版分开发布。

在 GitHub Actions 中手动运行 Apple device IPA and simulator checks 可构建未使用个人证书签名的通用设备包。设备构建使用 Release 与 ios-arm64，模拟器构建独立验证 iPhone 和 iPad 的首启、前后台切换和钥匙串读取。

## 连接和文件

更新中心默认从 AltStore Classic 测试源获取版本和更新日志。只有展开「备用方式」并点击下载后，闪传才会下载 IPA，核对文件大小及 SHA-256，保存到「文件」App 中的「我的 iPhone/iPad / 闪传 Lantern / Updates」。随后可在 AltStore 中选择该文件重新签名安装。

- 双方打开闪传并接入同一局域网。首次启动会自动浏览 Bonjour 服务。请在系统提示时允许本地网络访问，拒绝后请在系统设置中重新允许本地网络访问。iPhone、iPad 和 0.7.5 起的 Windows、Android 客户端可以通过同一项 Bonjour 服务交换发现地址。列表仍为空时，可以查看目标设备的局域网 IPv4 地址和端口，手动输入匹配码并在双方确认。
- 发现记录只提供连接地址。未配对的条目显示机型和设备短编号，旧版设备回退到平台和短编号，配对完成后显示已认证设备的名称。已记住的设备地址发生变化时，可使用「我的设备」中的手动连接，连接仍需通过已保存密钥验证。
- 接收文件在完成解密和完整性校验后保存到「文件」App 中的「我的 iPhone/iPad / 闪传 Lantern / Received」。聊天记录与设置位于私有容器，身份与密钥保存在本机钥匙串。接收过程中请保持 App 在前台。
- 使用系统文件选择器发送附件，接收、重试、多目标发送、设备聊天、记录管理和双向测速走共享逻辑。闪传内支持指定 Office 与文本格式预览，常用视频可生成系统缩略图，其它格式可尝试通过 Quick Look 打开。
- Apple 设备使用「文件」App 查看收到的内容，通过设置中的更新中心检查版本并交给 AltStore Classic 安装。Apple 项目当前无系统传输通知和后台常驻接收。

## 模拟器启动检查

在模拟器安装并打开应用，确认系统窗口显示传输界面，随后切到设置并返回。iPad 还要切换系统标签和分屏，确认原生导航与界面同步。启动失败时查看 Xcode 或 Console 的进程日志；若在窗口显示前退出，可先检查场景清单和 `SceneDelegate.Window`。

验证模拟器首启和密钥存储时，让 .NET iOS SDK 负责签名并嵌入权限。以下命令使用默认应用标识。若自行设置了 `ApplicationId`，两处标识都要对应调整。

```sh
entitlements="$(mktemp -d)/Lantern.Simulator.plist"
cat > "$entitlements" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>application-identifier</key>
  <string>com.lantern.transfer</string>
  <key>keychain-access-groups</key>
  <array><string>com.lantern.transfer</string></array>
</dict>
</plist>
PLIST
dotnet build src/Lantern.iOS/Lantern.iOS.csproj -c Debug -r iossimulator-arm64 \
  -p:EnableCodeSigning=true -p:CodesignKey=- -p:CodesignRequireProvisioningProfile=false \
  "-p:CodesignEntitlements=$entitlements"
```

出现 `errSecMissingEntitlement` 时，检查生成的 App 是否包含与其标识匹配的钥匙串权限。真机继续使用 Apple 开发签名和描述文件。[Apple 钥匙串访问文档](https://developer.apple.com/documentation/security/sharing-access-to-keychain-items-among-a-collection-of-apps)

## 真机验证

先在 iPhone 和 iPad 确认启动、深浅主题、字体大小和减少动态效果，检查 iPad 顶部标签、键盘避让、分屏及横竖屏。分别验证允许、拒绝和重新开放局域网访问，确认四类设备可双向发现，再走一次双方确认的配对流程。与 Windows、Android 双向发送图片、大文件和消息，比较文件 SHA-256，在「文件」App 查找接收文件。验证设备换网、退出再上线、手动连接、外部文件导入、视频缩略图、Quick Look、删除确认和重启后的密钥保留。
