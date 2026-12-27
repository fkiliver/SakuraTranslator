# SakuraTranslator

翻译 Unity 游戏中的日文对白。XUnity.AutoTranslator 提取可见文本，配套插件在游戏中请求翻译。工作台可以读取翻译缓存，找出同名异译，并把审核过的专名和剧情记忆交给 Mono 或 IL2CPP 插件。

**[下载游戏翻译助手 v0.10.0 · Windows x64 完整包](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.0/SakuraStudio-v0.10.0-win-x64.zip)**　·　[单文件 EXE](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.0/SakuraStudio-v0.10.0-win-x64.exe)　·　[Release 与校验值](https://github.com/fkiliver/SakuraTranslator/releases/tag/v0.10.0)　·　[Wiki 教程](https://github.com/fkiliver/SakuraTranslator/wiki)

两个仓库提供同一款桌面程序，下载一份即可。完整解压到新目录，双击 **游戏翻译助手.exe**。保留 `packages` 可离线安装随包提供的 Unity 依赖。模型服务需另备。升级前请备份原工程、词表和译文。

## 三分钟体验智能助手

1. 按 **Ctrl+7**，点 **体验助手示例**。已有工程时，从右上角问号菜单点 **体验智能助手**。示例含 16 行虚构对白。
2. 选 **本地规则 → 综合检查**，点 **预览输入** 看范围，再点 **开始分析**。整个练习无需联网。
3. 打开 **审核建议**，核对 `ルナ → 露娜` 的出处，查看第 10 行被误改为 `\V[2]` 的变量，确认应恢复为 `\V[1]`。勾选认可的项，点 **写入所选**。继续修改前可点 **撤销写入**。
4. 到 **工程问答** 输入“「ミカ」说了什么？”，选右侧引用行核对原译文。

![审核术语和第 10 行控制符修复，右侧可查看依据](docs/assistant-review.png)

## 用缓存分析角色和剧情

**从 Unity 缓存整理人名**。打开已有工程，点 **刷新缓存**，或直接打开 XUnity 的 TXT 文件。新游戏还没有缓存时，先按下方步骤安装插件并触发一段对白。也可打开完整包的 `示例/review-cache.txt` 练习。

> 找出同一角色的不同译名，列出说话人和对应行号。区分称呼和血缘关系，遇到同名角色先保留备选。

审核后点 **写入所选**，先保存到工程。退出游戏，回到 **游戏接入 → 预览改动 → 确认安装**，新插件才会使用已更新的词表和剧情记忆。已有缓存不会自动重译，需要在校对页修正并导出补丁。

### 让模型按任务执行

1. **配好两个角色**。在 **模型接口** 配置翻译模型。若使用 Sakura 或 GalTransl，可在 **智能助手 → 分析模型 → 独立模型** 选支持指令与 JSON 的通用模型。可沿用翻译地址，临时密钥单独填写。点 **测试分析**。
2. **说明目标**。分析方式选 **分析模型**，把上面的要求写入任务目标，点 **模型规划**。核对工具和范围。可从每批 4 行、每轮 3 步、交叉复查 1 项开始。先看 **预览输入**，再确认发送。
3. **核对证据**。在 **已复查** 列表点 **复查结果**，对照其他行和备选译名。点 **补充疑点** 可再问一次。模型不会替你确认写入。想跑完所有步骤，请在写入前从 **任务历史** 继续执行。

![智能助手的任务目标、选区摘录和执行计划](docs/assistant-model.png)

[七张图看完整流程](docs/assistant.md) · [模型设置与复查示例](https://github.com/fkiliver/SakuraTranslator/wiki/智能助手) · [工程备份](docs/projects.md)

**发送范围**　模型规划只用目标和工程统计。分析、复查或问答会用到所选范围内的相关文本、命中的词条和剧情资料。只向可信服务提交有权处理的材料。任务记录保存在本机，可从 **任务历史** 删除。

![游戏接入页显示运行环境、模型、策略与待安装文件，路径为示例](docs/studio-unity.png)

## 第一次接入一款游戏

1. **选游戏**。先退出游戏并备份存档。在 **工程库** 拖入游戏 EXE 或包含它的文件夹。也可点 **扫描游戏库**，双击一款 Unity 游戏。扫描仅登记游戏，工作台不会替你运行它。
2. **连模型**。在 **模型接口** 填地址，点 **获取列表** 或手填模型 ID。用 Sakura 14B 时可点 **更多 → 填入 Sakura 14B 参数**。核对服务后点 **测试翻译**，看到固定问候语的译文后再点 **保存为默认**。
3. **配策略**。在 **术语表** 添加角色名，在 **翻译策略** 设置上文和文字组件。顶栏点 **返回接入**，核对运行时和目录。点 **预览改动** 检查将要写入的依赖、DLL 和 INI。确认游戏已退出，再点 **确认安装**。
4. **看效果**。自行启动游戏，触发一段未缓存的日文对白。插件直接连接模型，游戏运行时可关闭工作台。要继续校对，就在同一个工程里点 **刷新缓存**。修改模型和策略后须重新预览并确认安装，才能更新游戏中的设置。

**先练习校对**　从完整包的 `示例` 目录打开 `review-cache.txt`。第 8 条的姓名框被改成了 `\N<店员>`，选中这一段，用 **缺 1 个标记** 菜单插回 `\N<係員>`，再确认并导出校对补丁。练习过程无需启动游戏或模型。

![Unity 缓存校对，原文缺失标记与译文多出标记以不同颜色突出显示](docs/studio-cache.png)

## 按需求继续

| 你想做什么 | 从哪里开始 |
| --- | --- |
| 统一管理多款 Unity 和 RPG 游戏 | [扫描、归档、自动保存与备份](docs/projects.md) |
| 配置服务地址、采样、超时或密钥 | [模型接口与第一次使用](docs/studio.md#第一次使用) |
| 确认运行环境、安装目录或恢复旧版 | [安装与撤销](docs/game-setup.md) · [离线依赖清单](docs/official-packages.md) |
| 修正漏译的 TMP、3D 文字或图片菜单 | [文字组件与图片按钮](docs/game-setup.md#文字组件与图片按钮) |
| 锁定人名、保留已汉化菜单、控制剧情上文 | [术语与对白](https://github.com/fkiliver/SakuraTranslator/wiki/术语与对白) |
| 修复旧缓存、导出补丁、诊断日志 | [校对与诊断](https://github.com/fkiliver/SakuraTranslator/wiki/校对与诊断) · [常见问题](https://github.com/fkiliver/SakuraTranslator/wiki/常见问题) |
| 翻译 MV / MZ 或 MTool JSON | [同一工作台的 RPG 使用教程](https://github.com/fkiliver/RPGMaker_LLM_Translator/wiki) |

## 从旧版升级

- 用新目录解压，保留旧配置、词表、翻译文件和工程库的备份。旧版默认模型预设可继续读取，另存的 JSON 通过 **模型接口 → 导入预设** 加载。临时密钥请重新填写，游戏插件需要认证时从游戏进程读取 `SAKURA_API_KEY`。
- 打开已有游戏时先核对目录、模型和 **翻译策略**。可用 **游戏接入 → 工具 → 从 INI 导入策略** 读取旧设置。导入前会列出变更，模型地址和密钥不随 INI 导入。
- **撤销接入** 仅撤销最近一次安装涉及且未被再次修改的文件。已更新的配置通常可在 `.sakura-backups` 找到原件，详情见[恢复步骤](docs/game-setup.md#验证与撤销)。
- 运行时插件翻译时会提交游戏文本、启用的上文、词表与匹配的剧情资料。请核对服务归属，勿公开工程数据库或含密钥的配置。

## 手动安装 DLL

已装 XUnity 的用户可只下载对应的一份插件。先关闭游戏，备份旧插件，目标目录中只留一份 `SakuraTranslate.dll`。自动安装用户无需再复制 DLL。

| 游戏环境 | 下载 | 目标目录 |
| --- | --- | --- |
| Mono + BepInEx | [SakuraTranslate.dll](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.0/SakuraTranslate.dll) | `BepInEx/plugins/XUnity.AutoTranslator/Translators/` |
| IL2CPP + BepInEx | [SakuraTranslate_IL2CPP.dll](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.0/SakuraTranslate_IL2CPP.dll)，改名为 `SakuraTranslate.dll` | `BepInEx/plugins/XUnity.AutoTranslator/Translators/` |
| Mono + 已有 ReiPatcher | [SakuraTranslate.dll](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.0/SakuraTranslate.dll) | `游戏名_Data/Managed/Translators/` |

[手动安装 XUnity](https://github.com/fkiliver/SakuraTranslator/wiki/XUnity.AutoTranslator安装教程) · [配置和升级步骤](https://github.com/fkiliver/SakuraTranslator/wiki/部署流程)

## 手动配置

BepInEx 配置通常位于 `BepInEx/config/AutoTranslatorConfig.ini`，ReiPatcher 使用 `AutoTranslator/Config.ini`。请在已有分组中修改同名键，避免重复创建分组。`ModelName` 与 `ModelVersion` 选择提示模板，`ApiModel` 填服务端的模型 ID，可从支持 `GET /v1/models` 的服务查询。切换模板不会下载或加载模型。

```ini
[Service]
Endpoint=SakuraTranslate
FallbackEndpoint=

[General]
Language=zh
FromLanguage=ja

[Sakura]
Endpoint=http://127.0.0.1:8080/v1/chat/completions
ApiProtocol=ChatCompletions
ApiModel=galtransl
ModelName=GalTransl
ModelVersion=4
UseApiKey=False
RequestTimeoutSeconds=60
MaxTokensMode=Static
StaticMaxTokens=512
DynamicMaxTokensMultiplier=1.5
DictMode=MatchOriginalText
Dict={"星乃":["星野","药师","lock"],"森の入口":["森林入口","地名"]}
StoryNotes={"星乃":"星乃是镇上的药师。"}
ProtectGameText=True
FixDegeneration=True
MaxConcurrency=1
HistorySize=0
HistoryMode=Smart
HistoryChars=1024
HistoryTimeoutSeconds=120
TraditionalChinese=False
EnableShortDelay=False
DisableSpamChecks=False
TemperatureOverride=
TopPOverride=
Debug=False
```

| ModelName | ModelVersion | 请求格式 |
| --- | --- | --- |
| Sakura | 0.9、0.10、1.0 | 原有模板，0.9 仅支持本地锁定 |
| Sakura | [2.0beta1](https://huggingface.co/SakuraLLM/Sakura-14B-Qwen3-v2.0beta1-GGUF) | 省略 system，历史使用成对的原文与译文 |
| GalTransl | 2.6 | 旧版流畅风格 |
| GalTransl | 3、[3.7](https://huggingface.co/SakuraLLM/Sakura-GalTransl-7B-v3.7)、[3.8](https://huggingface.co/SakuraLLM/Sakura-GalTransl-14B-v3.8)、[4](https://huggingface.co/SakuraLLM/GalTransl-v4-4B-2601) | 共用 v3 格式，历史采用上一轮译文 |

未识别的 GalTransl 版本回退到 v3，其他未识别模板回退到 Sakura 1.0。模型权重请从各自模型卡获取，并注意其许可条件。

### 翻译与性能

- `ProtectGameText=True` 会在首次请求前隐藏带参数的游戏控制符、含日文的富文本属性和格式串、嵌套调用、模板插值、反引号和常见装饰符。例如 `\N<店主>\V[2]` 会在本机逐字还原，姓名框里的原名也会保留。无需为控制符编写词条。纯脚本跳过模型，模板里的可见日文仍可翻译。返回时校验 `{{A}}`、`{0:N0}`、`%1$d`、XUnity 标记、常见 Unity 富文本标签、换行和空行。繁体转换保留标签中的链接和图标名。启用 `FixDegeneration` 后，格式损坏时会将剩余标签也换成带编号的标记重试一次。仍然失败的译文不交给 XUnity 缓存，也不进入对白历史。工作台默认开启两项保护，手动升级旧 INI 时请逐项核对。

- `DictMode` 可选 None（默认关闭）、Full、MatchOriginalText。后者只发送原文命中的词条。值支持 `"译文"`、`["译文"]`、`["译文","备注"]`。在工作台勾选 **锁定译名**，或写成 `{"星乃":["星野","角色","lock"]}`，可以让程序直接还原指定译名。匹配时忽略脚本和标签属性，优先长词，再根据精确写法区分全角与半角。普通字典会按 `原文->译文 #备注` 拼接。工作台的 **术语表** 页面可导入或导出与 [RPGMaker 工作台](https://github.com/fkiliver/RPGMaker_LLM_Translator) 通用的 `glossary.json`。
- `HistorySize` 设为 0 可关闭上文，工作台的长剧情推荐值为 6 句，最多 10 句。GalTransl 3 / 4 和 Sakura 2 可用。`HistoryMode=Dialogue` 只识别日式引号对白，`Smart` 也识别旁白，跳过短菜单。`Story` 在此基础上按同场景的说话人和专名查找早先的相关对话。`HistoryChars` 限制原译合计字符数，只保留完整句对。章节标记或超过 `HistoryTimeoutSeconds` 秒的间隔会清空上文。并发时只按发起顺序选已完成的句子，若需要等到紧邻的上一句，设 `MaxConcurrency=1`。
- `TraditionalChinese=True` 在 Windows 上用系统字形映射转换新译文，发送给模型的上文仍为简体。该选项不处理地区用词和字体缺字。
- `Static` 模式使用固定 token 上限，`Dynamic` 模式取原文长度乘动态倍数后向上取整，最低为 10。Chat Completions 以 `finish_reason=length` 判断截断，缺少原因时才参考已用 token 数。启用 `FixDegeneration` 后可增加 0.2 的频率惩罚重试一次，与格式重试共用一次额度。Responses 返回 `incomplete` 时请先核对输出预算。
- `TemperatureOverride` 可设 0 至 2，`TopPOverride` 可设 0 至 1。留空使用模板默认值，Sakura 为 0.1 / 0.3，GalTransl 2.6 为 0.2 / 0.8，GalTransl 3 / 4 为 0.3 / 0.8。
- `MaxConcurrency` 默认 1，范围 1 至 128。并发能力由服务端决定。仅建议在本地服务尝试 `EnableShortDelay=True`（延迟 0.1 秒）或 `DisableSpamChecks=True`。如出现 UI 不翻译，先恢复两项为 False。
- `RequestTimeoutSeconds` 为整条请求含重试的时间预算，范围 1 至 120 秒。I/O 不在 Unity 更新循环内同步等待。认证服务可设 `UseApiKey=True`，在启动游戏前向进程提供 `SAKURA_API_KEY` 环境变量。开启后将发送 Bearer 密钥，请确认地址可信。使用远程服务会发送原文、匹配词条和已启用的对话上文。

## 定位问题

打开 **游戏接入 → 工具 → 检查游戏日志** 或 **另选日志文件**。诊断只在本机按已知错误分类计数。没有匹配的错误时，仍需结合新对白和实际画面核对。

若诊断显示 Unity 文本挂钩失败，请先检查插件是否正常加载、运行环境和加载路径。仅当异常里同时出现相关调用栈和路径解码错误时，才会提示排查路径。单独出现 TMP 字体资源版本提示时，先核对游戏里是否缺字。日志本身无法证明画面正常或模型不可用。

- **有模型日志却无译文**。检查 `BepInEx/Translation/zh/Text/_AutoGeneratedTranslations.txt` 或 `AutoTranslator/Translation/zh/Text/` 是否已有译文。没有结果时检查模型 ID、协议、URL、访问权限与超时。启用 `Debug` 可看字符数、用时与重试次数。插件不会记录密钥或原始响应。
- **已有译文却显示方框**。先按 [XUnity 字体指南](https://github.com/bbepis/XUnity.AutoTranslator#font-overriding) 尝试在 `[Behaviour]` 配置 `FallbackFontTextMeshPro` 或 `OverrideFontTextMeshPro`。一些游戏还需设置 `OverrideFont`。可从 [XUnity 5.6.4](https://github.com/bbepis/XUnity.AutoTranslator/releases/tag/v5.6.4) 的 TMP_Font_AssetBundles 获取简中字体资源。不同游戏的 TMP 版本及字体覆盖范围会影响结果。
- **部分文字丢失或分段异常**。检查 `MaxCharactersPerTranslation` 和 `IgnoreWhitespaceInDialogue`。另有 [CustomEndpoint 进阶示例](https://github.com/fkiliver/SakuraTranslator/blob/master/CustomEndpoint.md) 使用独立 Python 后端。

## 构建与回归测试

[下载配套双仓源码](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.0/SakuraStudio-v0.10.0-source.zip)，解压后双击任一仓库的 `start.cmd`。首次启动需要 Python 3.12 或 uv。只从 GitHub 的自动源码包取得一个仓库时，请再取 [RPGMaker_LLM_Translator v0.10.0](https://github.com/fkiliver/RPGMaker_LLM_Translator/tree/v0.10.0) 并将两个目录并排放置。详见[桌面版构建步骤](docs/studio.md#从源码运行与构建)。

在源码仓库根目录使用 .NET 10 SDK 和 Node.js 24 运行以下命令。编译基线为 XUnity 5.4.4。使用成品插件和桌面工作台无需安装这些开发工具。

```sh
dotnet build SakuraTranslate.sln -c Release
dotnet build SakuraTranslate.sln -c IL2CPPRelease
dotnet run --project tests/SakuraIntegration.csproj -c Release --property:PluginDir=../SakuraTranslate/bin/Release/net3.5 --property:XUnityDir=../Libraries/XUnity.AutoTranslator-Developer-5.4.4
dotnet run --project tests/SakuraIntegration.csproj
node --test tests/ini.test.js tests/inspection.test.js tests/model-profile.test.js tests/quality.test.js
```

DLL 分别位于 `SakuraTranslate/bin/Release/net3.5/` 和 `SakuraTranslate/bin/IL2CPPRelease/net6.0/`。集成测试用 .NET 10 测试宿主和本机模拟 HTTP 服务加载产物。可以用 `--property:XUnityDir=绝对路径` 指向另一版本的对应 Developer 目录。测试不能替代真实游戏加载、字体显示与模型质量检查。
