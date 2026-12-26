# SakuraTranslator

在 Unity 游戏中边玩边翻译日文对白。XUnity.AutoTranslator 提取游戏文字，SakuraTranslator 匹配术语、调用模型，再把中文交回游戏显示。支持 Mono 和 IL2CPP。

**[下载 v0.4.0 完整包](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.4.0/SakuraTranslator-0.4.0.zip)** · [更新说明与校验文件](https://github.com/fkiliver/SakuraTranslator/releases/tag/v0.4.0) · [安装图解](https://github.com/fkiliver/SakuraTranslator/wiki/部署流程) · [常见问题](https://github.com/fkiliver/SakuraTranslator/wiki/常见问题)

完整包内含两种 DLL 和离线配置助手。请另备 [XUnity.AutoTranslator](https://github.com/bbepis/XUnity.AutoTranslator/releases) 和兼容 Chat Completions 的模型服务。如果手上是 MTool 导出的 `ManualTransFile.json` 或 Translator++ 工程，请用 [RPGMaker 翻译工作台](https://github.com/fkiliver/RPGMaker_LLM_Translator)。

![离线配置助手，可导入游戏 INI，在左侧设置模型与术语，在右侧预览配置](https://raw.githubusercontent.com/fkiliver/SakuraTranslator/master/docs/configurator.png)

## 用配置助手开始

1. **选好 DLL**。按 [XUnity 安装教程](https://github.com/fkiliver/SakuraTranslator/wiki/XUnity.AutoTranslator安装教程) 确认游戏使用 Mono 还是 IL2CPP。解压完整包，从对应的 `Mono/` 或 `IL2CPP/` 目录中取出 `SakuraTranslate.dll`，放入下表的 DLL 目录。**只安装一份**。
2. **备份 INI**。已有配置时先退出游戏并备份。初次安装时启动一次游戏，让 XUnity 生成配置后退出。
3. **启动模型**。已有模型服务可直接使用其完整地址和模型 ID。使用 [llama.cpp](https://github.com/ggml-org/llama.cpp/blob/master/tools/server/README.md) 时，把示例中的文件名换成本地 GGUF 路径。
   ```sh
   llama-server -m "Galtransl-v4-4B-2601-Q5_K_S.gguf" --alias galtransl --host 127.0.0.1 --port 8080 -c 4096
   ```
4. **配置连接**。在解压目录双击 `configurator/index.html`，点 **导入 INI**，选择上一步备份的配置文件。在 **模型连接** 里核对安装方式。按上述命令启动时，选 GalTransl v4，地址填 `http://127.0.0.1:8080/v1/chat/completions`，模型 ID 填 `galtransl`。
5. **验证第一句**。点 **导出配置**，把下载的副本放回下表的配置路径。重启游戏，触发一条未翻译过的对白。模型服务应收到请求，随后游戏显示中文。配置助手只在本地编辑文件，完成后可以关闭。

| 安装方式 | DLL 目录（相对游戏根目录） | 配置文件 |
| --- | --- | --- |
| BepInEx | `BepInEx/plugins/XUnity.AutoTranslator/Translators/` | `BepInEx/config/AutoTranslatorConfig.ini` |
| ReiPatcher | `游戏名_Data/Managed/Translators/` | `AutoTranslator/Config.ini` |

### 从旧版升级

- 先把旧版 Sakura DLL 移出 `Translators` 再放入新版。单独下载的 IL2CPP 文件名为 `SakuraTranslate_IL2CPP.dll`，完整包中同一份文件名为 `IL2CPP/SakuraTranslate.dll`。
- **导入 INI 后重新核对模型**。新建配置默认使用 GalTransl v4 和 `galtransl`。导入的文件如果缺少模板或 `ApiModel`，助手会沿用旧默认值 Sakura 1.0 或 `sukinishiro`。切换模板后仍需手动核对模型 ID。
- 助手会更新 `[Service]` 中的 `Endpoint`、`[General]` 中的语言和 `[Sakura]` 中的已知选项。若只想使用本地服务，请另行确认已有的 `FallbackEndpoint` 为空。旧词典改用 `DictMode=MatchOriginalText` 或 `Full` 启用。
- 助手可导入 UTF-8 和带 BOM 的 UTF-16，统一导出 UTF-8。**复制片段** 只复制相关设置。替换完整文件请使用 **导出配置**。请勿公开分享整个 INI。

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
ApiModel=galtransl
ModelName=GalTransl
ModelVersion=4
UseApiKey=False
RequestTimeoutSeconds=60
MaxTokensMode=Static
StaticMaxTokens=512
DynamicMaxTokensMultiplier=1.5
DictMode=MatchOriginalText
Dict={"想太":["想太","男主人公"],"ダイヤ":"戴亚"}
FixDegeneration=True
MaxConcurrency=1
HistorySize=0
TraditionalChinese=False
EnableShortDelay=False
DisableSpamChecks=False
TemperatureOverride=
TopPOverride=
Debug=False
```

| ModelName | ModelVersion | 请求格式 |
| --- | --- | --- |
| Sakura | 0.9、0.10、1.0 | 原有模板，0.9 不提供术语 |
| Sakura | [2.0beta1](https://huggingface.co/SakuraLLM/Sakura-14B-Qwen3-v2.0beta1-GGUF) | 省略 system，历史使用成对的原文与译文 |
| GalTransl | 2.6 | 旧版流畅风格 |
| GalTransl | 3、[3.7](https://huggingface.co/SakuraLLM/Sakura-GalTransl-7B-v3.7)、[3.8](https://huggingface.co/SakuraLLM/Sakura-GalTransl-14B-v3.8)、[4](https://huggingface.co/SakuraLLM/GalTransl-v4-4B-2601) | 共用 v3 格式，历史采用上一轮译文 |

未识别的 GalTransl 版本回退到 v3，其他未识别模板回退到 Sakura 1.0。模型权重请从各自模型卡获取，并注意其许可条件。

### 翻译与性能

- `DictMode` 可选 None（默认关闭）、Full、MatchOriginalText。后者只发送原文命中的词条。值支持 `"译文"`、`["译文"]`、`["译文","备注"]`。字典会按 `原文->译文 #备注` 拼接。助手的 **术语表** 页面可导入或导出与 [RPGMaker 工作台](https://github.com/fkiliver/RPGMaker_LLM_Translator) 通用的 `glossary.json`。
- `HistorySize` 默认为 0，可设 1 至 10。仅在单并发的 GalTransl 3 / 4 或 Sakura 2 模式下使用，记录带「」或『』的成功对白，忽略无引号的菜单，间隔超过两分钟后清空。带引号的 UI 仍可能被识别为对白。人物或场景切换频繁时可设为 0。
- `TraditionalChinese=True` 在 Windows 上用系统字形映射转换新译文，发送给模型的上文仍为简体。该选项不处理地区用词和字体缺字。
- `Static` 模式使用固定 token 上限，`Dynamic` 模式取原文长度乘动态倍数后向上取整，最低为 10。缺少 `usage` 也可读取译文。以 `finish_reason=length` 判断截断，缺少原因时才参考已用 token 数。启用 `FixDegeneration` 后会增加 0.2 的频率惩罚重试一次，仍截断则报错，不把半句写入缓存。默认关闭重试。
- `TemperatureOverride` 可设 0 至 2，`TopPOverride` 可设 0 至 1。留空使用模板默认值，Sakura 为 0.1 / 0.3，GalTransl 2.6 为 0.2 / 0.8，GalTransl 3 / 4 为 0.3 / 0.8。
- `MaxConcurrency` 默认 1，范围 1 至 128。并发能力由服务端决定。仅建议在本地服务尝试 `EnableShortDelay=True`（延迟 0.1 秒）或 `DisableSpamChecks=True`。如出现 UI 不翻译，先恢复两项为 False。
- `RequestTimeoutSeconds` 为整条请求含重试的时间预算，范围 1 至 120 秒。I/O 不在 Unity 更新循环内同步等待。认证服务可设 `UseApiKey=True`，在启动游戏前向进程提供 `SAKURA_API_KEY` 环境变量。开启后将发送 Bearer 密钥，请确认地址可信。使用远程服务会发送原文、匹配词条和已启用的对话上文。

## 定位问题

遇到旧译文、模型拒绝请求或字体缺字，可按 [Wiki 排查清单](https://github.com/fkiliver/SakuraTranslator/wiki/常见问题) 逐步检查。

- **有模型日志却无译文**。检查 `BepInEx/Translation/zh/Text/_AutoGeneratedTranslations.txt` 或 `AutoTranslator/Translation/zh/Text/` 是否已有译文。没有结果时检查模型 ID、URL、访问权限与超时。服务应返回非流式 `choices[0].message.content`。启用 `Debug` 可看字符数、用时与重试次数。插件不会记录密钥或原始响应。
- **已有译文却显示方框**。先按 [XUnity 字体指南](https://github.com/bbepis/XUnity.AutoTranslator#font-overriding) 尝试在 `[Behaviour]` 配置 `FallbackFontTextMeshPro` 或 `OverrideFontTextMeshPro`。一些游戏还需设置 `OverrideFont`。可从 [XUnity 5.6.4](https://github.com/bbepis/XUnity.AutoTranslator/releases/tag/v5.6.4) 的 TMP_Font_AssetBundles 获取简中字体资源。不同游戏的 TMP 版本及字体覆盖范围会影响结果。
- **部分文字丢失或分段异常**。检查 `MaxCharactersPerTranslation` 和 `IgnoreWhitespaceInDialogue`。另有 [CustomEndpoint 进阶示例](https://github.com/fkiliver/SakuraTranslator/blob/master/CustomEndpoint.md) 使用独立 Python 后端。

## 开发与验证

使用 .NET 10 SDK、Node.js 24，从源码仓库根目录运行。保留 5.4.4 开发库作为编译基线，游戏端不需要安装 .NET 10 SDK 或 Node.js。

```powershell
dotnet build SakuraTranslate.sln -c Release
dotnet build SakuraTranslate.sln -c IL2CPPRelease
dotnet run --project tests/SakuraIntegration.csproj -c Release --property:PluginDir=../SakuraTranslate/bin/Release/net3.5 --property:XUnityDir=../Libraries/XUnity.AutoTranslator-Developer-5.4.4
dotnet run --project tests/SakuraIntegration.csproj
node --test tests/ini.test.js
```

DLL 分别位于 `SakuraTranslate/bin/Release/net3.5/` 和 `SakuraTranslate/bin/IL2CPPRelease/net6.0/`。集成测试用 .NET 10 测试宿主和本机模拟 HTTP 服务加载产物。可以用 `--property:XUnityDir=绝对路径` 指向另一版本的对应 Developer 目录。测试不能替代真实游戏加载、字体显示与模型质量检查。
