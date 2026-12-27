# SakuraTranslator

在 Unity 游戏中边玩边翻译日文对白。XUnity.AutoTranslator 提取游戏文字，SakuraTranslator 匹配术语、调用模型，再把中文交回游戏显示。支持 Mono 和 IL2CPP。

**[下载 v0.6.0 完整包](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.6.0/SakuraTranslator-0.6.0.zip)** · [更新说明与校验文件](https://github.com/fkiliver/SakuraTranslator/releases/tag/v0.6.0) · [安装图解](https://github.com/fkiliver/SakuraTranslator/wiki/部署流程) · [常见问题](https://github.com/fkiliver/SakuraTranslator/wiki/常见问题)

> **开发预览 v0.7.0-preview.2**　Windows 助手可在 [工程库](docs/projects.md) 扫描 Unity 游戏，分别保存翻译策略、词表和校对进度，检查缓存变化。接入模型、预览插件安装、撤销及源码启动见 [游戏接入指南](docs/game-setup.md)。上方下载链接仍对应已发布的 v0.6.0。

![Unity 工程库、接入状态和缓存校对进度](docs/projects.png)

**v0.6.0**　可以[从缓存中整理专名](#从译文提取专名)、合并两份词表，并让插件[保留已汉化的菜单](#保留已汉化的菜单)。[连接排查](#定位问题)也能帮你区分请求超时和服务提前断开。

想先试试？解压完整包，双击 `configurator/index.html`，打开 **译文校对 → 体验示例**。离线体验无需启动游戏或模型。

快速导航　[专名锁定与剧情上文](#锁定人名与保留上文)、[离线校对与补丁合并](#从旧译文开始校对)、[日志诊断](#定位问题)和[共用模型预设](#模型协议与共用预设)。

v0.6.0 完整包内含两种 DLL 和离线配置助手。请另备 [XUnity.AutoTranslator](https://github.com/bbepis/XUnity.AutoTranslator/releases) 和模型服务。默认使用 Chat Completions。如果手上是 MTool 导出的 `ManualTransFile.json` 或 Translator++ 工程，请用 [RPGMaker 翻译工作台](https://github.com/fkiliver/RPGMaker_LLM_Translator)。

![离线配置助手，可导入游戏 INI，在左侧设置模型与术语，在右侧预览配置](docs/configurator.png)

## 用配置助手开始

1. **选好 DLL**。按 [XUnity 安装教程](https://github.com/fkiliver/SakuraTranslator/wiki/XUnity.AutoTranslator安装教程) 确认游戏使用 Mono 还是 IL2CPP。解压完整包，从对应的 `Mono/` 或 `IL2CPP/` 目录中取出 `SakuraTranslate.dll`，放入下表的 DLL 目录。**只安装一份**。
2. **备份 INI**。已有配置时先退出游戏并备份。初次安装时启动一次游戏，让 XUnity 生成配置后退出。
3. **启动模型**。已有模型服务可直接使用其完整地址和模型 ID。使用 [llama.cpp](https://github.com/ggml-org/llama.cpp/blob/master/tools/server/README.md) 时，把示例中的文件名换成本地 GGUF 路径。
   ```sh
   llama-server -m "Galtransl-v4-4B-2601-Q5_K_S.gguf" --alias galtransl --host 127.0.0.1 --port 8080 -c 4096
   ```
4. **配置连接**。在解压目录双击 `configurator/index.html`，点 **导入 INI**，选择上一步备份的配置文件。在 **策略与词表** 核对安装方式，然后打开 **模型接口**（v0.6.0 对应 **模型连接**）。按上述命令启动时，选 GalTransl v4，地址填 `http://127.0.0.1:8080/v1/chat/completions`，模型 ID 填 `galtransl`。
5. **验证第一句**。点 **导出配置**，把下载的副本放回下表的配置路径。重启游戏，触发一条未翻译过的对白。模型服务应收到请求，随后游戏显示中文。配置助手只在本地编辑文件，完成后可以关闭。

| 安装方式 | DLL 目录（相对游戏根目录） | 配置文件 |
| --- | --- | --- |
| BepInEx | `BepInEx/plugins/XUnity.AutoTranslator/Translators/` | `BepInEx/config/AutoTranslatorConfig.ini` |
| ReiPatcher | `游戏名_Data/Managed/Translators/` | `AutoTranslator/Config.ini` |

### 从旧版升级

从 v0.5.1 或更早版本升级时，先退出游戏，备份配置、词表和译文缓存。请一起更新对应的 DLL 和配置助手。导入原有 INI 后，确认「保护游戏文本」已开启（`ProtectGameText=True`）。「异常时重试一次」可按需开启。已有缓存不会自动重译，建议用一句未缓存的对白验证。旧译文里的错误可用[校对补丁](#从旧译文开始校对)修正。

- 先把旧版 Sakura DLL 移出 `Translators` 再放入新版。单独下载的 IL2CPP 文件名为 `SakuraTranslate_IL2CPP.dll`，完整包中同一份文件名为 `IL2CPP/SakuraTranslate.dll`。
- **导入 INI 后重新核对模型**。新建配置默认使用 GalTransl v4 和 `galtransl`。导入的文件如果缺少模板或 `ApiModel`，助手会沿用旧默认值 Sakura 1.0 或 `sukinishiro`。切换模板后仍需手动核对模型 ID。
- 助手会更新 `[Service]` 中的 `Endpoint`、`[General]` 中的语言和 `[Sakura]` 中的已知选项。若只想使用本地服务，请另行确认已有的 `FallbackEndpoint` 为空。旧词典改用 `DictMode=MatchOriginalText` 或 `Full` 启用。
- 助手可导入 UTF-8 和带 BOM 的 UTF-16，统一导出 UTF-8。**复制片段** 只复制相关设置。替换完整文件请使用 **导出配置**。请勿公开分享整个 INI。

## 锁定人名与保留上文

在 **术语表** 导入 [示例词表](docs/story-terms.json)，选「仅匹配原文的词条」。星乃和ミカ会按指定译名还原，半角的 ﾐｶ 也能命中。重叠词优先匹配「月光草」。建议只锁定写法固定的人名和道具名，把需要结合语境的词留作普通提示。繁体输出也会保留手工指定的字形。

![词表中锁定两个角色和一种药材](docs/story-names.png)

在 **翻译策略** 打开「保护游戏文本」，把对白历史设为 3，选择「智能剧情」。遇到 `#scene 2` 或「第二章」等明确标记会清空历史。并行请求只参考已经完成的译文，不能保证紧邻的上一句已返回。插件无法从无标记文本判断游戏是否切换地图。若剧情顺序混乱，可把并发调成 1，或把历史设为 0。

智能剧情会利用姓名框识别「うん」等短答，只保留可见的原译文对。常见存读档确认框不会带入下一句。空白行和明确的章节标记可分隔场景。开启 **保护游戏文本** 后，日文函数 `音声("オリオ")`、链式调用和嵌套反引号插值会按原样还原。普通的 `装備(武器)` 仍可翻译。

## 从译文提取专名

1. 打开 **译文校对 → 体验示例 → 提取专名**，查看说话人或出现在多条原文中的片假名。脚本参数、姓名框参数和路径不会被当作人名。检查例句，排除普通词和同名角色。
2. 示例中「ミカ」有「美嘉」「米卡」两种译名。点击需要的译名，或输入新译名。勾选 **锁定** 可以固定写法，默认只提示。点 **加入词表**，保留已有词条。
3. 在 **策略与词表 → 术语表** 导出并保存词表。检查词典模式与路径，再导出配置。整个扫描过程都在本机完成。词表只影响送往插件的新请求，缓存中的旧译可通过[校对补丁](#从旧译文开始校对)调整。

![从本地缓存中核对美嘉和米卡两种写法](docs/term-review.png)

**合并另一份词表**　在 **策略与词表 → 术语表** 点 **合并词表**，可与 RPGMaker 工作台交换 JSON。新增项默认勾选。译名、备注或锁定状态不同都会列为冲突，逐条勾选后才替换。全半角只有一种对应关系时保留当前原名写法，有多种对应时会跳过并列出。翻页和筛选会保留选择，合并不改变词条发送方式。请导出词表或配置来保存。**导入词表** 则用于整表替换。

先备份自己的词表。导入[示例词表](docs/story-terms.json)，再合并[补充词表](docs/examples/extra-terms.json)。默认只新增「ルナ」「薬草」，保留「ミカ → 美嘉」的锁定。展开跳过的条目可查看「ｼﾛ / シロ」这组相互冲突的写法。

![合并两份词表时对照译名与锁定状态，默认只勾选两条新增词](docs/term-merge.png)

## 保留已汉化的菜单

部分日文游戏已有中文菜单。在 **配置助手 → 翻译策略 → 保留已汉化的菜单原文** 里一行写一个完整标签。「追加常用简中菜单」会合并示例，可逐行删除。对应的 INI 写法如下。

```ini
[Sakura]
KeepOriginal=["设置","开始游戏","玩法说明"]
```

默认清单为空。忽略首尾空白后按整条、区分大小写匹配，命中时保留输入的空白和字形，不调用模型，不执行术语替换或繁体转换，也不加入上文。**不会修改 XUnity 已有缓存**。请避免加入日语里也常见的「防御」等词。同一文字在剧情中出现也会命中，句中仅包含该词则不命中。可参考 [XUnity 的日语识别范围](https://github.com/bbepis/XUnity.AutoTranslator/blob/v5.6.4/src/XUnity.AutoTranslator.Plugin.Core/Utilities/LanguageHelper.cs#L165-L180)。

![在翻译策略中逐行添加已汉化的菜单标签](docs/keep-original.png)

## 从旧译文开始校对

预览版从 **游戏接入 → 校对该游戏译文** 进入时，已校条目和手工修改会自动保存到当前游戏的工程。进度统计最近读取的缓存，游戏中还可能出现未缓存的对白。遇到底稿变化，可以逐条决定沿用工程稿或保留新缓存。

可以在 **译文校对** 或 **日志诊断** 点击 **体验示例**，不需要启动游戏或模型。校对和日志分析在浏览器本地完成。

1. 退出游戏并备份 `Translation/zh/Text/`。打开 **译文校对**，选择其中的 `_AutoGeneratedTranslations.txt`，筛选 **需复核**。示例第二行漏掉了购买数量，改成 `要买 {0} 本魔法书吗？` 即可保留变量。
2. 已有本工具导出的补丁时，可先点 **合并旧补丁**。助手核对完整原文、控制符与换行，保留本次手工编辑，逐条支持 **还原**。请保留旧补丁备份，未匹配的条目不会出现在新补丁中。
3. 点 **导出校对补丁**，将 `SakuraCorrections.txt` 放在自动翻译文件旁，重启游戏核对。保留原自动翻译文件。如需回退，移走新补丁并恢复原备份。可对照 [XUnity 手工译文说明](https://github.com/bbepis/XUnity.AutoTranslator#manual-translations)。

只导出与当前缓存不同的有效修改。格式错误需要修正或还原，残留假名是人工复核提示。跳过重复原文、正则和无效记录，遇到场景范围或条件指令会停止导入。请勿将此工具用作通用规则文件编辑器。

![校对魔法书店的示例，找回丢失的数量占位符](docs/proof.png)

校对时可筛选 **数字或百分比变化**、**对白引号变化** 和 **句首称呼需核对**。全半角数量、千分位和脚本参数不会造成数字变化提示。把「20% 优惠」译成「打八折」也可能提示，请结合语义判断。选择每行参考字数后，**超出参考行宽** 会标出最长行。两个半角约计一字，动态变量和字号未计入。提示不会阻止导出或改写换行。

在 **策略与词表 → 术语表** 导入[示例词表](docs/story-terms.json)，再在 **译文校对** 中打开[十条缓存样例](docs/examples/review-cache.txt)，把参考行宽设为 12 字。第 5 条的「打八折」可按语义保留。第 8 条的姓名框参数需要改回原文，在编辑框填入 `\N<係員>嗯`，文件的反斜杠转义由助手处理。

## 模型协议与共用预设

| `[Sakura]` 的 `ApiProtocol` | `Endpoint` 常用结尾 | 返回内容 |
| --- | --- | --- |
| `ChatCompletions`（默认） | `/v1/chat/completions` | `choices[0].message.content` |
| `Responses` | `/v1/responses` | 已完成的助手消息中的 `output_text` |

只在上游明确支持 [Responses](https://developers.openai.com/api/docs/guides/migrate-to-responses) 时切换。插件使用非流式请求并设置 `store=false`，只附带本地配置允许的上文，不发送温度、Top P 或频率惩罚。输出上限包含推理用量。未完成、拒绝、工具调用和混入思考标签的响应会被拦截。远程服务的实际数据处理规则请查阅提供方说明。

在 **模型接口** 展开共用预设，可导入或导出 `model-profile.json`。支持 GalTransl 3.7 / 3.8 / 4 或 Sakura 1.0 / 2.0 beta 1。填入采样参数后导出 v2 格式。要与 [RPGMaker 工作台 v0.7.0](https://github.com/fkiliver/RPGMaker_LLM_Translator/releases/tag/v0.7.0) 共用，请清空温度和 Top P，以导出 v1。导入前确认地址，导入后按需重新开启密钥。含查询参数或额外路径的网关需手动设置。

## 手动配置

下例对应上面的启动命令。请在已有分组中修改同名键，避免重复创建分组。`ModelName` 与 `ModelVersion` 选择提示模板，`ApiModel` 填服务端的模型 ID，可从支持 `GET /v1/models` 的服务查询。切换模板不会下载或加载模型。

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

- `ProtectGameText=True` 会在首次请求前隐藏带参数的游戏控制符、含日文的富文本属性和格式串、嵌套调用、模板插值、反引号和常见装饰符。例如 `\N<店主>\V[2]` 会在本机逐字还原，姓名框里的原名也会保留。无需为控制符编写词条。纯脚本跳过模型，模板里的可见日文仍可翻译。返回时校验 `{{A}}`、`{0:N0}`、`%1$d`、XUnity 标记、常见 Unity 富文本标签、换行和空行。繁体转换保留标签中的链接和图标名。启用 `FixDegeneration` 后，格式损坏时会将剩余标签也换成带编号的标记重试一次。仍然失败的译文不交给 XUnity 缓存，也不进入对白历史。这两个开关在助手新建配置时启用，旧 INI 缺少对应键时保持关闭。

- `DictMode` 可选 None（默认关闭）、Full、MatchOriginalText。后者只发送原文命中的词条。值支持 `"译文"`、`["译文"]`、`["译文","备注"]`。在助手中勾选 **锁定**，或写成 `{"星乃":["星野","角色","lock"]}`，可以让程序直接还原指定译名。匹配时忽略脚本和标签属性，优先长词，再根据精确写法区分全角与半角。普通字典会按 `原文->译文 #备注` 拼接。助手的 **术语表** 页面可导入或导出与 [RPGMaker 工作台](https://github.com/fkiliver/RPGMaker_LLM_Translator) 通用的 `glossary.json`。
- `HistorySize` 默认为 0，建议先用 3 句，最多 10 句。GalTransl 3 / 4 和 Sakura 2 可用。`HistoryMode=Dialogue` 只识别日式引号对白，`Smart` 也识别旁白，跳过短菜单。预览版的 `Story` 在此基础上按同场景的说话人和专名查找早先的相关对话。`HistoryChars` 限制原译合计字符数，只保留完整句对。章节标记或超过 `HistoryTimeoutSeconds` 秒的间隔会清空上文。并发时只按发起顺序选已完成的句子，若需要等到紧邻的上一句，设 `MaxConcurrency=1`。
- `TraditionalChinese=True` 在 Windows 上用系统字形映射转换新译文，发送给模型的上文仍为简体。该选项不处理地区用词和字体缺字。
- `Static` 模式使用固定 token 上限，`Dynamic` 模式取原文长度乘动态倍数后向上取整，最低为 10。Chat Completions 以 `finish_reason=length` 判断截断，缺少原因时才参考已用 token 数。启用 `FixDegeneration` 后可增加 0.2 的频率惩罚重试一次，与格式重试共用一次额度。Responses 返回 `incomplete` 时请先核对输出预算。
- `TemperatureOverride` 可设 0 至 2，`TopPOverride` 可设 0 至 1。留空使用模板默认值，Sakura 为 0.1 / 0.3，GalTransl 2.6 为 0.2 / 0.8，GalTransl 3 / 4 为 0.3 / 0.8。
- `MaxConcurrency` 默认 1，范围 1 至 128。并发能力由服务端决定。仅建议在本地服务尝试 `EnableShortDelay=True`（延迟 0.1 秒）或 `DisableSpamChecks=True`。如出现 UI 不翻译，先恢复两项为 False。
- `RequestTimeoutSeconds` 为整条请求含重试的时间预算，范围 1 至 120 秒。I/O 不在 Unity 更新循环内同步等待。认证服务可设 `UseApiKey=True`，在启动游戏前向进程提供 `SAKURA_API_KEY` 环境变量。开启后将发送 Bearer 密钥，请确认地址可信。使用远程服务会发送原文、匹配词条和已启用的对话上文。

## 定位问题

若日志显示 **请求超时**，插件在等待响应头或读取正文时已用完这一句的时间预算。收到一半的正文不会保存为译文。先确认模型已加载，再检查单条短句能否正常返回。若对端提前断开，请检查服务和转发连接，单纯放宽超时通常无效。

打开 **日志诊断**，选择 `BepInEx/LogOutput.log` 或 Unity 的 `Player.log`。可检查模型地址、认证、限流、超时、协议和格式保护等常见错误。**导出诊断摘要** 只列已知类别、次数、行号与建议，不附原始日志。未发现已知记录时请继续按 [Wiki 排查清单](https://github.com/fkiliver/SakuraTranslator/wiki/常见问题) 核实。

![日志诊断按问题分类并显示最近出现的行号](docs/diagnosis.png)

若诊断显示 Unity 文本挂钩失败，请先检查插件是否正常加载、运行环境和加载路径。仅当异常里同时出现相关调用栈和路径解码错误时，才会提示排查路径。单独出现 TMP 字体资源版本提示时，先核对游戏里是否缺字。日志本身无法证明画面正常或模型不可用。

- **有模型日志却无译文**。检查 `BepInEx/Translation/zh/Text/_AutoGeneratedTranslations.txt` 或 `AutoTranslator/Translation/zh/Text/` 是否已有译文。没有结果时检查模型 ID、协议、URL、访问权限与超时。启用 `Debug` 可看字符数、用时与重试次数。插件不会记录密钥或原始响应。
- **已有译文却显示方框**。先按 [XUnity 字体指南](https://github.com/bbepis/XUnity.AutoTranslator#font-overriding) 尝试在 `[Behaviour]` 配置 `FallbackFontTextMeshPro` 或 `OverrideFontTextMeshPro`。一些游戏还需设置 `OverrideFont`。可从 [XUnity 5.6.4](https://github.com/bbepis/XUnity.AutoTranslator/releases/tag/v5.6.4) 的 TMP_Font_AssetBundles 获取简中字体资源。不同游戏的 TMP 版本及字体覆盖范围会影响结果。
- **部分文字丢失或分段异常**。检查 `MaxCharactersPerTranslation` 和 `IgnoreWhitespaceInDialogue`。另有 [CustomEndpoint 进阶示例](https://github.com/fkiliver/SakuraTranslator/blob/master/CustomEndpoint.md) 使用独立 Python 后端。

## 构建与回归测试

在源码仓库根目录使用 .NET 10 SDK 和 Node.js 24 运行以下命令。编译基线为 XUnity 5.4.4。使用成品插件和离线助手无需安装这些开发工具。

```sh
dotnet build SakuraTranslate.sln -c Release
dotnet build SakuraTranslate.sln -c IL2CPPRelease
dotnet run --project tests/SakuraIntegration.csproj -c Release --property:PluginDir=../SakuraTranslate/bin/Release/net3.5 --property:XUnityDir=../Libraries/XUnity.AutoTranslator-Developer-5.4.4
dotnet run --project tests/SakuraIntegration.csproj
node --test tests/ini.test.js tests/inspection.test.js tests/model-profile.test.js tests/quality.test.js
```

DLL 分别位于 `SakuraTranslate/bin/Release/net3.5/` 和 `SakuraTranslate/bin/IL2CPPRelease/net6.0/`。集成测试用 .NET 10 测试宿主和本机模拟 HTTP 服务加载产物。可以用 `--property:XUnityDir=绝对路径` 指向另一版本的对应 Developer 目录。测试不能替代真实游戏加载、字体显示与模型质量检查。
