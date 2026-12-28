# Sakura Studio 的 Unity 离线依赖

[v0.10.2 完整包](https://github.com/fkiliver/SakuraTranslator/releases/download/v0.10.2/SakuraStudio-v0.10.2-win-x64.zip)已配齐下列六份原始 ZIP。保留完整目录即可在接入时进行本地校验。游戏实际翻译仍需连接你自己的模型服务。

若使用单文件版，在桌面程序所在目录新建 `packages` 文件夹。按安装预览中列出的版本，下载对应 ZIP 并保留原名。全新安装需要一份匹配运行环境与位数的加载器包，以及一份匹配运行环境的 XUnity 包。识别到已有组件时可能只需其中一份，或无需下载。Sakura 插件已内置。

| 游戏 | 选择 BepInEx | 选择 XUnity |
| --- | --- | --- |
| Mono | 5.4.23.6 的 x86 或 x64 包 | 5.6.4 BepInEx |
| IL2CPP | 6 测试构建 BE 794 的 x86 或 x64 包 | 5.6.4 BepInEx IL2CPP |

## 对应版本与完整性校验

文件名链接指向上游下载地址。校验失败时请保留游戏现状，重新下载该文件。不要把其他版本改名后放入目录。

### Mono · x64

[BepInEx_win_x64_5.4.23.6.zip](https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip)　642,076 字节

SHA-256　`6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755`

### Mono · x86

[BepInEx_win_x86_5.4.23.6.zip](https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x86_5.4.23.6.zip)　641,457 字节

SHA-256　`a4024dafaca5d3784097e34b3c2921415030c0b461e52f30053ed8914be9622d`

### IL2CPP · x64

[BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip](https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip)　40,460,870 字节

SHA-256　`0db23e255f957d8c8e1eb5fa4c3a02487b14b9440eb2864abf30e9ec76ca1f60`

### IL2CPP · x86

[BepInEx-Unity.IL2CPP-win-x86-6.0.0-be.794+54792c7.zip](https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x86-6.0.0-be.794%2B54792c7.zip)　37,564,750 字节

SHA-256　`926a28ee84976c8c26a45a3dbc706f5ae8abdd019dd0ed6bd3f1beafc1e6bfdc`

### XUnity · Mono

[XUnity.AutoTranslator-BepInEx-5.6.4.zip](https://github.com/bbepis/XUnity.AutoTranslator/releases/download/v5.6.4/XUnity.AutoTranslator-BepInEx-5.6.4.zip)　760,364 字节

SHA-256　`95e242dc842f09ef1fda87c2d3092fcae5e79141c030f32b7a1fb570065865d7`

### XUnity · IL2CPP

[XUnity.AutoTranslator-BepInEx-IL2CPP-5.6.4.zip](https://github.com/bbepis/XUnity.AutoTranslator/releases/download/v5.6.4/XUnity.AutoTranslator-BepInEx-IL2CPP-5.6.4.zip)　764,228 字节

SHA-256　`0f3419c7c68bb0aa664bb594efeae15ad7c557e912f9d079f59d184282e7af6d`

可在桌面程序所在目录用 PowerShell 逐一核对。Sakura Studio 在准备安装时也会自动校验。

```powershell
Get-ChildItem -LiteralPath .\packages -File -Filter *.zip | Get-FileHash -Algorithm SHA256
```

[返回游戏接入指南](game-setup.md)
