# SkyVEx

**光遇资源可视化便捷导出**（Convenient Visualization and Export of Sky: Children of the Light Assets）

《光·遇》资源导出工具（可视化界面）— 地图与模型几何（OBJ）、纹理（PNG）、音频（WAV）。

[中文](./README-zh.md) | [English](./README.md)

## 下载

| 版本 | 下载 | 运行要求 |
| --- | --- | --- |
| **2.0.0** | [Windows x64 便携包](https://github.com/LangHingA/SkyVEx/releases/download/v2.0.0/SkyVEx-2.0.0-windows-x64.zip) | 内含 .NET。扫描和部分地图导出需要 `PATH` 中有 Python。 |
| **旧版 1.0.2** | [Windows 独立版 EXE](https://github.com/LangHingA/SkyVEx/releases/download/v1.0.2/SkyVEx.exe) | 无需另装 Python。 |

[2.0.0 发布说明](https://github.com/LangHingA/SkyVEx/releases/tag/v2.0.0)

也可以通过 npm 安装桌面版，运行以下命令启动。

```sh
npm install -g skyvex@2.0.0
skyvex
```

## SkyVEx 2.0.0

SkyVEx 可以浏览本地《光·遇》资源，将地图和模型导出为 OBJ，将 KTX 贴图导出为 PNG，将 FMOD 流式音频导出为 WAV。

- 扫描游戏资源目录，或打开含有受支持资源的 APK／ZIP。
- 按地形、模型、贴图和音频查看资源，支持搜索、多选导出和整组导出。
- 导出前可旋转查看 3D 模型、预览贴图或试听音频。
- 扫描关卡标记类名，逐类选择需要导出的标记。
- 在内置 C# 和外部 Python 解析组件之间切换，在设置页测试所选解析器，并查看控制台结果。

### 界面预览

| 地形预览 | 模型预览 |
| --- | --- |
| [![地形预览](./docs/v2/terrain.png)](./docs/v2/terrain.png) | [![模型预览](./docs/v2/models.png)](./docs/v2/models.png) |

| 贴图预览 | 音频试听 |
| --- | --- |
| [![贴图预览](./docs/v2/textures.png)](./docs/v2/textures.png) | [![音频试听](./docs/v2/audio.png)](./docs/v2/audio.png) |

| C# 内置解析器 | Python 外部模块 |
| --- | --- |
| [![C# 内置解析器](./docs/v2/settings-csharp.png)](./docs/v2/settings-csharp.png) | [![Python 外部模块](./docs/v2/settings-python.png)](./docs/v2/settings-python.png) |

### 快速开始

1. 完整解压便携包，运行文件夹中的 `SkyVEx.Desktop.exe`。
2. 选择游戏或资源目录后点击「扫描」，也可以通过「APK / ZIP」选择压缩包。
3. 点击名称预览，勾选要导出的资源。确认右侧的待导出数量，选择导出目录并点击「导出」。再次启动时会恢复游戏目录和导出目录。

### 批量选择

- 滚动时，当前分组固定在列表顶部。点击组名可折叠，右侧复选框切换整组，包含被搜索隐藏的资源。「全选 / 全不选」只作用于当前分类和筛选条件下的结果。
- **Ctrl** 点选，**Shift** 连选，**Ctrl + Shift** 追加范围。切换分类后保留勾选，导出时会处理所有已勾选的资源。

### 语言和环境

首次启动跟随系统语言。点击右上角星星，在指令控制台输入 `/lg cn` 或 `/lg en` 切换并保存语言，也可用 `/language Chinese` 或 `/language English`。输入 `help` 查看命令。

本版用 Python 3.12 进行了验证。软件会自动从系统 `PATH` 查找 Python。如果在 Python 模式下使用旧版地形或贴图解码器，可以按需安装以下依赖：

```bash
python -m pip install lz4 Pillow texture2ddecoder
```

### 解析模块

点击右上角星星打开设置。「C#」模式提供内置解析器。「Python」模式可以管理外部脚本。可浏览选择模块目录，或把可信且兼容的 `.py` 组件和依赖放进可执行文件旁的 `tool/scripts`，然后刷新、选择并测试模块。

有些 `Objects.level.bin` 只包含物体摆放和程序化地形参数。遇到这类文件时，软件会根据现有数据预览引用模型、标记位置或近似地形体积。

## 旧版 1.0.2

旧版仍可从[1.0.2 发布页](https://github.com/LangHingA/SkyVEx/releases/tag/v1.0.2) 下载，也可以通过 npm 安装：

```bash
npm install -g skyvex@1.0.2
skyvex
```

如需从源码运行旧版 GUI，请使用 Python 3.8+，先安装 `tool/scripts/requirements.txt` 中的依赖，再运行 `python tool/scripts/gui.py`。

### 旧版截图

| 地形 + 3D 预览 | 模型库 |
| --- | --- |
| ![地形](./docs/ui-terrain.png) | ![模型](./docs/ui-models.png) |

| 图片预览 | 音频标签 |
| --- | --- |
| ![纹理](./docs/ui-textures.png) | ![音频](./docs/ui-audio.png) |

## 开发工具命令

```bash
cd tool/scripts
python bintojson.py Objects.level.bin                        # bin → json
python Sky_Bstbake.py --unpack BstBaked.meshes --export-obj  # 仅地形（上游工具）
```

完整地图和模型导出可在桌面版或旧版界面中操作。两者都调用 `exporter.py` 的场景导出流程。

## 文件结构

`desktop/` 存放 Avalonia 界面和 C# 解析器，`tool/scripts/desktop_bridge.py` 连接桌面版与 Python 模块。

```
SkyVEx.exe                         # Windows 启动器（由 SkyVEx.py 构建）
SkyVEx.py                          # 启动器入口脚本
│
tool/scripts/
│  [原创 — LANGHINGA]
├── gui.py                     # 可视化界面 & 纹理管线
├── exporter.py                # 地图 → OBJ/MTL 组装引擎
├── backends.py                # 可插拔后端注册层
├── mesh_parser.py             # 纯 Python .mesh 解析器（全版本）
├── preview3d.py               # OpenGL 3D 预览面板
├── bintojson.py               # TGCL .bin → dict/JSON 解析器（格式参考 Miau）
│
│  [第三方 — 原样，详见各文件头]
├── Sky_Bstbake.py             # 地形 .meshes 解码器 — ThatSkyOldServer/SkyBstbake (MIT)
├── meshes2obj_json.py         # 可选备用 .meshes 后端 — 县小威 移植自 that-sky-project (LGPL-2.1)
└── _meshopt/
    └── lib/
        └── meshoptimizer.dll  # zeux/meshoptimizer (MIT)，自行编译
```

每个脚本文件头部都写有归属头。第三方许可明细见 [NOTICE](./NOTICE)。

## 第三方文件

两个第三方源文件均**原样**取自各自上游仓库（仅在顶部加了 SkyVEx 归属头注释）：

| 文件 | 上游 | 许可 |
|------|------|------|
| `Sky_Bstbake.py` | [ThatSkyOldServer/SkyBstbake](https://github.com/ThatSkyOldServer/SkyBstbake) — checion (雨人) & Heriel (落秋) | MIT |
| `meshes2obj_json.py` | 县小威 — 移植自 [that-sky-project](https://github.com/that-sky-project/that-sky-level) | LGPL-2.1 |

`meshoptimizer.dll` 由 [zeux/meshoptimizer](https://github.com/zeux/meshoptimizer)
(MIT) 官方源码编译。

## 导出内容

| 数据 | 说明 |
|------|------|
| 地形 | 地面网格按材质 ID 拆分，共享 MTL 材质表，顶点着色 + AO |
| 模型（地图内） | 场景物体，已按实例应用变换矩阵，X/Z 轴翻转适配 Blender |
| 模型（独立） | 单个 `.mesh` 模型导出为 OBJ，包含 UV |
| 标记 | 交互点位置的小八面体标记（可选），按类名着色 |
| 纹理 | PNG 文件 + `map_Kd` 材质引用（可选） |
| 音频 | 每个选中的音库条目导出为 WAV |

## 工作原理（格式详解）

以下格式说明以原有 Python 实现为参考。桌面版中的 C# 解析器读取相同的资源格式。

SkyVEx 读三类文件，全部从原始字节手工解析；下面的布局是通过分析还原、并对照公开
参考（仅字节布局，不含任何第三方解析代码）交叉验证过的。

### `.mesh` — 独立模型（`mesh_parser.py`）

`.mesh` 文件开头 `0x00` 处是一个 32 位**版本号**。支持 `0x17`–`0x20`，用同一套
解析器统一处理，分两大类：

**非压缩（`0x17`–`0x1D`）。** 顶点/法线/UV/索引块位于头部之后的固定偏移。位置为
3× `float32`（16 字节步长），UV 为 `float32` 对，索引为 `uint32`。头部有两种变体：
`≤0x19` 通过扫描第一个 `0x01` 标记字节来定位顶点数，`0x1A`–`0x1D` 则从固定偏移读取。

**压缩（`0x1E`–`0x20`）。** 文件主体是一整个 **LZ4** 块。正确找到它是关键：

1. `0x48` 处是 `animated` 标志。
2. **挂点标记（attach-point markers）** — `0x4A` 处一个 `uint32` **数量**，后面跟
   这么多条固定 **112 字节** 的记录。它们是命名的绑定锚点（例如斗篷的
   `Capestar_Marker_1..5`，配饰靠它挂到身体上）。绝大多数模型数量为 `0`，斗篷通常是 `5`。
3. 于是 LZ4 载荷真正的起点是 `payload_off = 0x4E + 数量 * 112`（`≥0x20`）。
   过去写死 `0x4E`（当作从来没有标记）正是少数斗篷模型解析失败的原因。
4. 载荷头是三个 `int32`：`is_compressed`、`compressed_size`、`uncompressed_size`，
   据此把块 LZ4 解压到指定大小。

解压后的缓冲里，几何数据可能以**压缩打包**形式存储以省空间 —— 这正是文件名里那些
标志位在告诉你的：

| 标志 | 含义 | SkyVEx 如何解码 |
|------|------|-----------------|
| `ZipPos` | 位置为 10-bit **量化**（一个 `uint32` 把 X/Y/Z 各压进 10 bit） | 按网格 AABB 反量化回 `float32` |
| `ZipUvs` | UV 为 16-bit **量化** | 按每个网格的 UV 最小/最大值反量化 |
| `StripNorm` | 法线被丢弃以省空间 | 跳过，由建模软件重算 |
| `StripAnim` / `CompOcc` | 动画/遮挡数据被剥离或压实 | 遍历缓冲时处理 |

带动画的模型后面还跟骨骼权重（每顶点 4 索引 + 4 权重）和内嵌骨架。

### `.meshes` — 地形/地图块（`backends.py`、`Sky_Bstbake.py`）

`.meshes` 是一个 `LVL0` 容器：4 字节魔数、`0x04` 处一个 `uint32` `file_version`，
再是一张命名的 4 字符**段（segment）**表（`DESC`、`LOD0`、`GEO0`、`METR`），每段带
偏移和长度。两个互补后端读取两个不同的段：

- **`LOD0`（默认，BstBake）** — LZ4 压缩的*烘焙*地形，由 `Sky_Bstbake.py` 按 patch
  拆分。它带**材质颜色**，所以驱动了彩色地形预览和按材质导出。版本门槛：`≥55` 有
  `METR`，`≥57` 有 `GEO0`，`≥60` 有额外字段。
- **`GEO0`（可选，meshopt）** — 用 meshoptimizer 顶点编码的几何，由原生
  `meshoptimizer.dll` 或纯 Python 的 `meshes2obj_json.py` 解码。版本 `0x3C`/`0x3D`，
  无顶点颜色。

### 纹理（`gui.py`）

KTX 纹理按其 `glInternalFormat` 读取，按块压缩格式（BC1 / BC3 / BC4 / BC5 / BC6H /
BC7）经 `texture2ddecoder` 解码，做 BGRA→RGBA 通道交换，导出为 PNG，并在 MTL 里写入
对应的 `map_Kd`。

### `.bin` — 场景/物体摆放（`bintojson.py`）

TGCL `.bin` 文件列出物体实例（含每实例变换）和交互标记。`bintojson.py` 遍历这个结构，
供导出器摆放地图内模型、生成标记。

### 支持版本一览

| 类型 | 版本 | 说明 |
|------|------|------|
| `.mesh` | `0x17`–`0x20` | 非压缩 `0x17`–`0x1D`，LZ4 `0x1E`–`0x20`，含 `ZipPos`/`ZipUvs` 与挂点标记 |
| `.meshes` LOD0 | `file_version ≥ 55` | 烘焙地形，带材质颜色 |
| `.meshes` GEO0 | `0x3C` / `0x3D` | meshopt 几何，无颜色 |

## 从源码构建

安装 .NET 9 SDK，在仓库根目录构建 Avalonia 桌面版：

```bash
dotnet build desktop/SkyVEx.Desktop.csproj -c Release
```

如需生成内含 .NET 运行时的 Windows x64 程序目录：

```bash
dotnet publish desktop/SkyVEx.Desktop.csproj -c Release -r win-x64 --self-contained true
```

### 构建旧版 EXE


发布的 `SkyVEx.exe` 是**独立单文件包**（目标机器无需安装 Python），用
[PyInstaller](https://pyinstaller.org/) 从 `SkyVEx.spec` 构建：

```bash
pip install pyinstaller
pyinstaller --noconfirm --clean SkyVEx.spec
```

该 spec 以 `tool/scripts/gui.py` 为入口，把同目录脚本、`meshoptimizer.dll`、图标和
许可证文件作为数据一起打包，这样冻结后的 `SCRIPT_DIR`（`sys._MEIPASS`）就能在运行时
按路径导入它们。输出为 `dist/SkyVEx.exe`。

另有一个轻量替代：源码启动器 `SkyVEx.py`，它只是用外部 Python 拉起 `gui.py` —— 用
`pyinstaller --onefile --noconsole --icon=icon.ico --name SkyVEx SkyVEx.py` 构建，但
这种版本仍需目标机器装有 Python。

## 常见问题

| 问题 | 处理方法 |
| --- | --- |
| 桌面版找不到 Python | 在新终端运行 `python --version`。如果命令不可用，将 Python 加入 `PATH` 后重启 SkyVEx。 |
| 外部解析器没有出现在列表里 | 切到 Python 模式，点「打开模块目录」确认脚本位置，再刷新列表。 |
| 模块可以加载但预览失败 | 选择对应类型的资源后测试模块，结果可在设置页的指令控制台查看。 |
| 扫描不到资源 | 选择含有 `.meshes`、`.mesh`、`.ktx` 或 `.streams.bank` 等资源的目录或压缩包。 |
| Python 解码器缺依赖 | 按「快速开始」中的命令安装对应的地形或贴图解码依赖。 |

## 致谢

- **GUI、导出引擎、`.bin`/`.mesh` 解析器、3D 预览、纹理管线、后端系统** — LANGHINGA（本项目原创代码）。
- **地形解码器** `Sky_Bstbake.py` — checion (雨人) & Heriel (落秋)，[ThatSkyOldServer/SkyBstbake](https://github.com/ThatSkyOldServer/SkyBstbake) (MIT)。
- **可选 `.meshes` 后端** `meshes2obj_json.py` — 县小威 (XiaoWei)，移植自 [that-sky-project](https://github.com/that-sky-project/that-sky-level) (LGPL-2.1)。
- **C# 贴图解码库** [BCnEncoder.NET](https://github.com/Nominom/BCnEncoder.NET) — Nomi Lakkala。
- **音频解码器** `vgmstream-cli` — [vgmstream](https://github.com/vgmstream/vgmstream)。
- **原生解码库** `meshoptimizer.dll` — [Arseny Kapoulkine (zeux)](https://github.com/zeux/meshoptimizer) (MIT)。
- **格式参考（公开字节布局，非代码）：** Miau — [Sky-.bin-reader](https://github.com/Miau0x1/Sky-.bin-reader)；kfhammond — [SkyModelViewer](https://github.com/kfhammond/SkyModelViewer)。

## 许可证

SkyVEx 自身代码以 **MIT 许可证** 发布 — 见 [LICENSE](./LICENSE)。

`meshes2obj_json.py` 以 **LGPL-2.1** 发布（仅该文件）— 详见文件头，完整许可证
全文见 [licenses/LGPL-2.1.txt](./licenses/LGPL-2.1.txt)。第三方组件
保留各自原始许可，见 [NOTICE](./NOTICE)。
