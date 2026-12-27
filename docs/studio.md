# 游戏翻译助手 · 统一桌面工作台

> **智能助手**　按 Ctrl+7，先用内置示例练习提取术语、核对剧情记忆和修复变量。参阅[模型选择、交叉复查与工程问答](assistant.md)。

**v0.10.0 · Windows x64**　[完整包](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.0/SakuraStudio-v0.10.0-win-x64.zip) · [单文件版](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.0/SakuraStudio-v0.10.0-win-x64.exe) · [分步教程](https://github.com/fkiliver/SakuraTranslator/wiki)

解压整个目录，双击 **游戏翻译助手.exe**。打开后直接进入工程库。RPG Maker、MTool 和 Unity 使用同一个窗口，工程切换位于左上角，模型入口在右上角。无需安装 Python、开启本机网页或启动另一个助手。离线包请保留同层的 `packages` 文件夹。

## 先用智能助手处理四行对白

1. 按 **Ctrl+7** 打开助手示例，选择 **本地规则 → 综合检查 → 开始分析**。对照第 10 行的变量差异，试用 **写入所选** 和 **撤销写入**。
2. 若已有模型，打开 **分析模型**，选择能按提示输出 JSON 的通用模型。选 **指定行号**，从第 1 至 4 行开始，对照“米卡”和“美嘉”的来源。
3. 给出整理角色和地名的目标，点 **模型规划**。查看输入后开始分析。点 **复查结果** 可逐行核对不同译法。确认采纳后再写入。模型用量和未完成步骤可在 **任务历史** 中查看。

![智能助手分析任务](assistant-model.png)

## 第一次使用

1. **先试校对**。点右上角问号 → **打开内置示例**。表格中选一行，右侧修改译文。点 **导出 → 另存进度 JSON** 即可带走进度。此操作不需要模型。
2. **设置模型**。在左栏点 **模型接口**。可导入已有预设，或填入服务根地址、`/v1` 地址或完整接口后点 **获取列表**。使用 Sakura 14B 时，在 **更多** 里点 **填入 Sakura 14B 参数**。工作台会选用 Chat Completions、Sakura 2.0 beta 1、`sakura-14b-qwen3-v2.0beta1`、温度 0.1 和 Top P 0.3。请使用自己可访问的模型服务。
3. 点 **测试翻译**。连接测试只发送固定问候语“こんにちは”。翻译任务会把待译内容、启用的上文、术语和命中的剧情记忆发送至指定服务。确认地址和模型后点 **保存为默认**。默认设置只含地址、协议、模板、模型 ID 和采样参数。临时 API 密钥不会随预设保存。Responses 请求省略温度和 Top P。
4. **开始工程**。点 **扫描游戏库** 选择父目录，或将游戏目录、游戏 EXE 拖入工作台。扫描只识别并登记工程。双击列表中的游戏继续，已打开的工程可从顶部切换。单独拖入 JSON 或 TXT 会作为临时文件打开，请另存进度。

![独立模型接口页，地址为示例](studio-model.png)

![统一工程库，所示名称和进度为演示数据](studio-library.png)

## Unity

1. 从工程库打开游戏，核对 **游戏接入** 里的目录、运行环境、位数、加载器和接口。支持的自动安装路径使用匹配的 BepInEx 和 XUnity 依赖。已有兼容的 ReiPatcher 安装按检测结果处理。检测到混装或文件冲突时请先核对。
2. **翻译策略** 可调整剧情历史、控制符保护、文字组件与图片按钮。图片按钮映射适用于支持该功能的 Mono 游戏，需明确填写映射。可通过 **游戏接入 → 工具 → 从 INI 导入策略** 沿用旧配置。导入只更新本机工程，保留当前模型和密钥。
3. **预览改动** 会校验依赖并列出预计写入的文件。缺少离线依赖时会尝试获取对应官方包。退出游戏，核对目录和模型，再点 **确认安装**。插件直接连接模型，需密钥时由游戏进程读取 `SAKURA_API_KEY`。更改模型或策略后，重新预览并安装才会更新游戏。
4. 自行运行游戏，让插件生成译文。回到同一窗口点 **刷新缓存 → 校对译文**，修改后导出 **校对补丁 TXT**。新缓存和工程旧稿不一致时保留新缓存，不会把过期编辑直接盖上去。可在 **工具** 里检查日志。
5. **撤销接入** 只处理最近一次安装记录中的文件。已被游戏或手工修改的文件会阻止还原。先退出游戏，核对备份和变更再处理。

![Unity 接入页，目录及游戏为示例](studio-unity.png)

## 校对与保存

![从自动翻译缓存定位控制符问题](studio-cache.png)

- 原文里的术语标为绿色，控制符为紫色，缺失标记为橙色，多出或不完整的标记为红色。将光标放在译文中，点原文旁的标记菜单即可插入。替换前选中文字会覆盖选区。
- 可按控制符、专名、数字条件、假名、引号或行宽筛选。必须修正的内容会阻止导出相关补丁。可随时另存进度，再继续处理。
- **术语表 → 提取候选** 会列出可见专名。候选有多种既有译法时，可从右侧选择。导入词表时先看对照，每个冲突单独勾选。全角和半角有多种对应时跳过。**… → 按锁定词表统一说话人** 只预览可确认的句首标签。
- 批量替换、复用和合并都先预览。筛选不会取消之前的勾选，应用前请核对按钮上的总数。右侧编辑区下方的撤销按钮可撤回最近一次译文修改。
- 通过目录打开的工程自动保存，可从原工程继续上次的校对位置。出现版本冲突时请先另存进度，再点 **重新载入**。工程库底部可备份已提交的本机数据库。
- 程序沿用 `%LOCALAPPDATA%\SakuraRPGTools` 里的工程库和默认预设。`projects.sqlite3` 包含本机路径、备注、译文和策略，请勿公开分享。`studio-layout.json` 仅保存窗口大小、最大化状态和校对栏宽度。单独打开的临时文件不会自动覆盖原文件。

![词表冲突处理与逐条选择](studio-merge.png)

## 可选的 Translator++ 接口

只有点击 **Translator++ → 启动服务** 时才会在本机回环地址提供 API。将复制的地址交给 Translator++，使用完成后点停止。运行期间使用启动时的模型和词表，勾选使用工程资料时还会读取启动时的剧情记忆，修改设置后需要重启该服务。普通桌面操作无需启动它。仅在可信电脑上使用。

## 快捷键

| 操作 | 按键 |
| --- | --- |
| 打开 JSON 或 TXT、扫描游戏库 | Ctrl+O、Ctrl+Shift+O |
| 工程库、校对、术语、策略、模型、任务记录 | Ctrl+1 到 Ctrl+6 |
| 智能助手 | Ctrl+7 |
| 查找、查找替换 | Ctrl+F、Ctrl+H |
| 保存当前页、确认并下一条 | Ctrl+S、Ctrl+Enter |
| 下一处问题、上一条或下一条 | F8、Alt+↑ 或 Alt+↓ |
| 返回并放弃当前预览 | Esc |

## RPG Maker 与 MTool

打开 MV / MZ 或 MTool 工程后，**翻译校对** 页面会自动切换到游戏文本模式。文字提取、旧译复用、模型翻译与导出仍在同一个窗口里完成。目录打开的游戏可自动续译，单独打开的 JSON 则需手动另存进度。完整操作见配套仓库的[原生提取与旧译复用](https://github.com/fkiliver/RPGMaker_LLM_Translator/blob/v0.10.0/docs/game-setup.md)。

## 从源码运行与构建

[下载双仓源码包](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.0/SakuraStudio-v0.10.0-source.zip)，解压后可保留现成的目录名和相对位置。GitHub 自动生成的单仓源码包只包含其中一个项目。将 `RPGMaker_LLM_Translator` 和 `SakuraTranslator` 并排放置，双击任一仓库的 `start.cmd`。Windows 上首次启动需要 Python 3.12 或 uv，会在 RPG 仓库创建 `.venv-studio` 并安装依赖。若 Unity 源码不在相邻目录，可在运行 RPG 仓库入口前设置 `SAKURA_TRANSLATOR_ROOT`。

需要安装 Unity 插件或打包时，先在 SakuraTranslator 仓库用 .NET 10 SDK 构建插件。

```powershell
dotnet build SakuraTranslate.sln -c Release
dotnet build SakuraTranslate.sln -c IL2CPPRelease
```

在 RPGMaker_LLM_Translator 仓库根目录，使用 Windows x64 Python 3.12 执行以下步骤。

```powershell
python -m venv .venv-studio
$python = ".\.venv-studio\Scripts\python.exe"
& $python -m pip install -r studio\requirements.txt "pyinstaller>=6.15,<7" tzdata
& $python -X utf8 studio_main.py --verify
& $python -X utf8 -m unittest discover -s studio_tests -v
.\scripts\build-studio.ps1 -Python $python -Output .\dist\Studio -Verify
```

`--verify` 使用临时工程和示例数据。`--verify-bridge` 另在回环地址验证一次本机 API，使用锁定词条，不需要模型服务。`-Verify` 在打包后执行后者。启动实际窗口用 `python studio_main.py`，可在末尾附一个游戏目录、EXE、JSON 或 TXT 路径。

`-UnityRoot` 可以指定 Unity 源码目录。`-Packages` 接收含六份固定版本原始 ZIP 的文件夹，校验大小和 SHA-256 后再复制。请使用新输出目录。打包只包含一套桌面界面、两个引擎核心、配套 DLL、示例和运行依赖。Qt 及第三方许可文本在输出目录的 `licenses` 下。

旧版网页工作台、独立助手和命令行仍可按各自文档使用。新入口不会自动切换到这些旧界面。
