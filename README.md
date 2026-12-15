# 拾句 · Windows 划词英语助手

Windows 10/11 x64 便携应用。全局划词、中英互译（自动识别方向）、提取值得记的英文语块、点单词查离线词典、DeepSeek 流式多轮追问、自然语音朗读，每次翻译和追问自动存进「记录」。

手机和平板用安卓版（`shiju-android`）：「拾」字悬浮球点一下定住屏幕，框出文字看图翻译，功能和电脑版对齐，两边共用一个生词本。

## 启动

从 [GitHub Releases](https://github.com/1685901916/shiju/releases/latest) 下载 Windows x64 便携压缩包，解压后运行 `SelectionAssistant.exe`。

需要桌面快捷方式和开机启动时，在固定的解压目录里双击 `Setup.cmd`：它会创建桌面、开始菜单快捷方式，并设置当前用户登录 Windows 后在托盘启动，无需管理员权限。也可在“模型与偏好”或托盘菜单里关闭开机启动。移动程序目录后请重新运行 `Setup.cmd` 更新快捷方式；删除程序前先关闭开机启动，再删除桌面和开始菜单里的快捷方式。

双击 `SelectionAssistant.exe`（开发目录内位于 `artifacts/win-x64`）。自包含发布，不需要另装 .NET 或管理员权限。首次打开“模型与偏好”，填写接口、模型和 API Key 后保存；保存不会发送模型请求。也可以点击右上角“看个示例”先体验交互，演示使用明确标记的预置文本，不联网。

## 使用

1. 在其他应用中选中文字，旁边出现“翻译”小按钮；点击后自动翻译。中文译成地道英文，英文（及其他外语）译成通顺中文，方向自动识别。
2. 译文下方列出 2–4 个“值得记的语块”（搭配、短语、句型 + 中文释义），每个语块都能单独朗读。朗读始终读英文那一侧，再点一次停止。
3. 用“讲讲用词 / 拆解语法 / 换种说法 / 用语块造句”或底部输入框继续追问。Enter 发送，Shift+Enter 换行；主窗口原文框里 Ctrl+Enter 翻译。
4. 每次翻译完成、每次追问回答完成，都会自动存进侧栏的“记录”：原文、译文、语块、来源窗口标题和问答都在。记录里可以搜索（含语块）、重新打开接着问、删除。
5. 浮窗右上角的图钉保持浮窗；未固定时切换到其他窗口或按 Esc 收起。右上角关闭主窗口后应用留在系统托盘，托盘菜单可退出。
6. 全局 `Alt+Shift+T` 主动读取选区；什么都没选中时，在鼠标旁弹出空白输入框，想知道一句话英文怎么说就直接打中文（打英文出中文）。`Alt+Shift+V` 显式读取并翻译剪贴板。也能直接在主窗口输入或粘贴。

## 模型配置

- DeepSeek 官方接口：`https://api.deepseek.com/chat/completions`，默认模型 `deepseek-flash`；想要更细致的译文可改为 `deepseek-v4-pro`。
- 兼容服务可填写完整 Chat Completions URL，或基础地址（如 `https://example.com/v1`），程序自动补 `/chat/completions`。
- API Key 使用当前 Windows 用户的 DPAPI 加密存储，不写入源码、普通日志或收藏。
- 默认只有点击按钮、快捷键、发送问题时才发起请求。“选中即翻译”可在偏好中开启，开启后会调用你配置的服务。
- 仅选中文字和该句的问答上下文会发送给配置的模型服务；不上传整篇文档，来源窗口标题只存在本地收藏中。
- 翻译或回答中可点击“停止”；切换到新原文会取消旧请求，避免结果混入新卡片。

## 查词与生词本

- 译文、AI 回答里的英文单词单击即可查词；原文框里双击单词；点语块查看整个语块。词卡显示音标、中文释义、词形变化、考试标签，变形词会给出原形释义；可以朗读、收藏，或让 AI 结合这句话讲解。
- 词典是内置的离线 ECDICT（MIT，约 77 万词条，与 PiliPlus 学习版同一份数据，去掉了英文释义以减小体积），查词不联网。
- 生词本在侧栏，可搜索、朗读、移出。记录格式与 PiliPlus 学习版 / PiliTube 相同：单词、词典条目、例句和来源（`contexts`）。
- 云同步：在“模型与偏好 → 生词本云同步”填写与 PiliPlus 相同的阿里云 OSS（Endpoint、Region、Bucket、AccessKey），三个应用共用 `piliplus/english-study/vocabulary-v1/` 下的生词本。每台设备只写自己的 `device-<ID>.json`，读取时合并所有设备：同一词以最新修改为准，删除记录防止旧设备把词带回来，例句合并去重。收藏先存本机（`vocabulary.json`），联网后自动补传；设备 ID 存在 `vocabulary-device.txt`，不随设置复制。

## 朗读

- 默认用微软 Edge 的自然语音（Ava、Andrew、Emma、Brian、Sonia、Ryan）：拾句在后台无界面地运行你电脑上已装的 Edge，通过网页标准的 Web Speech API 让 Edge 自己朗读，和任何网页在 Edge 里调用这些声音一样，不用账号、不用密钥。翻译完成后会提前启动 Edge，点朗读约 1 秒出声；空闲 10 分钟或退出拾句时关闭（约 150–250 MB 内存，用独立的空白配置，放在 `%LOCALAPPDATA%/SelectionAssistant/edge-voice`）。
- 没有 Edge 或 Edge 连不上时，改用免账号的在线发音：单词和短语用有道词典真人录音，句子用 Google 翻译朗读，连不上 Google 时用百度翻译。这些是非官方网页接口，可能变动，所以按顺序回退；播放过的音频缓存在 `audio-cache`。
- 语速三档（正常 / 稍慢 / 慢一点）；回退到在线发音时只有正常和慢速。
- Azure 神经语音（可选）：已有 Azure 账号可填自己“语音”资源的区域和密钥（F0 免费层每月 50 万字符），填了就优先使用。
- 断网时用 Windows 自带的英语语音兜底（自动避开中文系统默认的中文语音）。朗读时英文文本会发给所用的语音服务。

## 兼容性与数据

取词依赖目标应用提供 UI Automation TextPattern。Chrome、Edge、Word 等应用的不同版本、网页结构和权限可能影响选区可读性，需要在具体环境验证。图片、扫描 PDF、视频画面不支持 OCR；密码框不读取；普通权限应用不能读取某些管理员权限窗口。取不到时使用复制 + `Alt+Shift+V`。程序不会自动模拟 Ctrl+C 或修改剪贴板。

多屏浮窗按显示器工作区和 DPI 放置。选区上限 12,000 字符，单个问题上限 4,000 字符。模型服务需自行配置且可能计费。程序没有自动加载本机其他应用的凭据。

检查更新：在“模型与偏好”最下面的「关于」里点「检查更新」，才会联网查一次 GitHub 上的最新版本；有新版本就显示「去下载」，打开下载页。程序不会在后台自己检查，也不弹窗、不显示红点。更新时下载新的压缩包，用新的 `SelectionAssistant.exe` 替换旧的即可，设置和记录都保留。

数据目录：`%LOCALAPPDATA%\SelectionAssistant`。`settings.json` 保存接口、模型与加密密钥；`cards.json` 保存记录与对话（普通本地 JSON，便于备份）。损坏的记录文件不会被静默覆盖。卸载只需退出程序并移走便携文件；需要保留记录时备份数据目录。

## 构建和验证

需要 .NET 8 SDK（项目 `.dotnet` 目录存在时优先使用该 SDK）。

```powershell
./tools/build.ps1
```

测试套件覆盖端点校验、提示词边界（原文以可读文本放在 `<source>` 标签内）、翻译方向识别、译文/语块流式拆分、连续对话、SSE 中文流式解析、非流式兼容、HTTP 错误、断流/截断/空结果、取消与收藏持久化（含 v0.1 旧卡片兼容）。`tools/mock-service.py` 是本机 SSE 测试服务，按新格式返回中英两个方向的译文和语块；`tools/make-icon.ps1` 生成应用图标。

可使用 `--data-dir <绝对路径>` 隔离测试数据；`--demo` 启动离线示例；`--fixture` 打开跨进程取词测试文档；`--self-test --report <路径>` 验证 Windows 密钥加密、切换选句时的请求取消、停止追问后的问题恢复和完整对话，不联网。加 `--fixture-probe` 可校验另一个 `SelectionFixture.exe` 测试进程中的选区文字与坐标；`--diagnostics` 只记录取词状态、进程编号和字符数，不记录选中文字或密钥。

参考：[UI Automation GetSelection](https://learn.microsoft.com/en-us/dotnet/api/system.windows.automation.textpattern.getselection)、[DeepSeek Chat Completions](https://api-docs.deepseek.com/api/create-chat-completion/)。
