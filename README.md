# EveryNothing

**像 Everything 一样好用的 Windows 极速文件名搜索工具 —— 针对网络盘（SMB 映射盘 / UNC 路径）优化，原生深色模式，菜单栏一键按文件类型过滤。**

思路参考 [fsearch](https://github.com/cboxdoerfer/fsearch)（Linux 下轻量、秒搜的桌面搜索工具）与 [Everything](https://www.voidtools.com/)，在 Windows 上用 C# / .NET Framework 从零实现：绿色目录版（`EveryNothing.exe` + `Hooks\` 原生钩子组件 + `config.json`），不装任何东西，不要管理员权限，解压即用。**v2.0 新增「资源管理器追踪」：自动跟随资源管理器目录，打开/保存/选择文件夹等标准系统对话框时全自动定位到最后位置或 EveryNothing 当前选中的文件。**

![Windows](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-0078D6)
![.NET](https://img.shields.io/badge/.NET%20Framework-4.6.2%2B-512BD4)
![License](https://img.shields.io/badge/license-MIT-green)

---

## 目录

- [界面截图](#界面截图)
- [为什么选它](#为什么选它)
- [速度实测](#速度实测)
- [下载与快速开始](#下载与快速开始)
- [使用说明](#使用说明)
  - [搜索语法](#搜索语法)
  - [菜单栏分类过滤](#菜单栏分类过滤)
  - [资源管理器追踪](#资源管理器追踪)
  - [列与列头菜单](#列与列头菜单)
  - [过滤规则](#过滤规则)
  - [快捷键](#快捷键)
  - [托盘与单实例](#托盘与单实例)
- [配置文件](#配置文件)
  - [EveryNothing.ini](#everynothingini)
  - [config.json](#configjson)
  - [线程设置建议值](#线程设置建议值)
- [运行时文件与数据格式](#运行时文件与数据格式)
- [从源码构建](#从源码构建)
- [已知限制](#已知限制)
- [问题排查（debug 日志）](#问题排查debug-日志)
- [开源协议](#开源协议)

---

## 界面截图

深色模式（自动跟随系统）：

![深色模式](docs/screenshots/dark_main.png)

浅色模式：

![浅色模式](docs/screenshots/light_main.png)

菜单栏右侧的「文档 / 图片 / 视频 / 音频 / 代码 / 压缩包 / 其他」分类过滤，点一下立刻在结果中再次收敛；启用后搜索框最前面会出现漏斗图标提示当前处于分类筛选状态：

![分类过滤](docs/screenshots/light_category.png)

列头右键菜单：自适应栏目大小、自动调整列宽以及 13 个可选列（与 Everything 一致）：

![列头菜单](docs/screenshots/dark_header_menu.png)

---

## 为什么选它

| | EveryNothing | Everything（正式版） |
| --- | --- | --- |
| 单目录绿色版 | ✅ 主程序 + `Hooks\` 原生组件 + `config.json`，无需安装 | ✅ |
| 资源管理器追踪 | ✅ 自动跟随资源管理器目录；打开/保存/选择文件夹等标准对话框全自动定位，无需点按钮 | ❌ |
| 深色模式 | ✅ 深色 / 浅色自动跟随系统（标题栏、菜单、列头、列表、滚动条、对话框全覆盖） | ❌ 正式版无原生深色主题 |
| 按文件类型过滤 | ✅ 菜单栏右侧直接点「文档 / 图片 / 视频 / 音频 / 代码 / 压缩包 / 其他」，一键切换，搜索框带漏斗图标提示 | ❌ 需手打 `ext:` 语法 |
| 网络盘（SMB 映射盘 / UNC） | ✅ 专门优化：多线程扫描、增量刷新，本机磁盘变化实时同步 | 一般 |
| 百万级列表滚动 | ✅ 虚拟列表（`LVS_OWNERDATA`），只渲染可见的 ~30 行，523 万条拖动滚动条不卡 | ✅ |
| 列头菜单 | ✅ 自适应栏目大小 / 自动调整列宽 / 13 列勾选 | ✅ |
| 搜索语法 | ✅ 子串 / 通配符 / `file:` / `folder:` / `ext:` / 排除 / 路径与文件名混写 | ✅ |
| 文件类型分类可自定义 | ✅ 工具 → 编辑分类筛选（`config.json`） | ❌ |
| 单实例 + 托盘常驻 | ✅ 按程序所在目录独立单实例；关闭收进托盘，左键/任务栏图标恢复窗口，右键托盘弹菜单 | ✅ |
| 界面风格 | 与 Everything 完全一致的布局：菜单栏 + 搜索框 + 可勾选列 + 状态栏 | ✅ |

其他亮点：

- **资源管理器追踪**：工具菜单开启后，自动跟踪最后可用的资源管理器目录；在打开/保存文件、现代/旧式选择文件夹等标准系统对话框中自动定位——如果打开对话框前正聚焦在 EveryNothing 并选中了文件/文件夹，则定位到该选中位置，否则定位到最后资源管理器目录。
- **配置热加载**：`config.json` 修改保存后自动重新载入分类菜单，无需重启；不同目录的 EveryNothing 拷贝独立运行、各自读取同目录配置。
- **搜索框就是普通文本框**：`Ctrl+A` 全选、`Ctrl+C/X/V/Z`、右键菜单、中文输入法全部原生行为；`Alt+D` 一键定位搜索框；点击搜索框第一次进入时自动全选，之后点击就是正常定位光标。
- **路径和文件名混写自动识别**：词里带 `\` 就按路径匹配，否则按文件名匹配，例如 `W:\采购部 *.pdf` 无需引号。
- **自绘滚动条**：深色 / 浅色模式下都是统一的圆角胶囊样式，不会出现系统原生细线闪烁。
- **本机变化实时同步**：本地盘通过文件系统监视（FileSystemWatcher）+ 内存补丁即时更新索引；程序不激活时按间隔把补丁合并写回索引文件。
- **不卡顿**：搜索过程中状态栏实时显示结果数量，不闪「搜索中…」；清空搜索不会顶部空白，也不会因刷新把滚动位置弹回顶部。
- **拖拽到其他程序**：在结果列表中单选或多选条目，直接拖到资源管理器、聊天窗口、Office 等支持文件拖放的程序；拖放类型为标准文件（`FileDrop` / `CF_HDROP`），一次性传入所有选中的文件或文件夹。
- **高 DPI 适配**：150% / 200% 缩放下界面和设置对话框不会挤在一起。

---

## 速度实测

测试机：Intel Ultra 5 225（10 核）/ 16 GB，索引目录 `C:\;D:\;E:\;W:\;Y:\;F:\`（其中 `W:\`、`Y:\` 为 SMB 映射网络盘），**真实索引 5,236,471 条**（约 383 MB 二进制索引文件，常驻内存约 1.2 GB）。

命令模式冷启动（先加载整份 523 万条索引，再执行**当此进程第一次查询**，含一次性构建过滤掩码）：

| 查询 | 命中 | 搜索耗时 |
| --- | --- | --- |
| `*.pdf` | 281,538 | 291 ms |
| `file:pdf` | 287,055 | 325 ms |
| `C:\Windows *.dll` | 45,006 | 420 ms |
| `docu` | 10,177 | 341 ms |
| `folder:采购部` | 16 | 192 ms |

界面内边打边搜（去抖约 110 ms，后续查询省去首次掩码构建）与上表同量级，输入即出结果。

其他实测数据：

| 项目 | 结果 |
| --- | --- |
| `W:\` 5.6 TB 网络盘从零全量扫描（1,145,732 项 / 176,274 个目录，14 线程） | 620 秒（10.3 分钟） |
| 增量刷新（只重新枚举有变化的目录，其余子树直接复用） | 0.3 秒 |
| 600 万条合成索引，搜索一个关键词 | 50~70 ms |
| 600 万条，按名称排序 / 按大小或日期排序 | 2.5 s / 0.5 s（结果按需缓存，不重复排） |
| 拖动滚动条整屏换页重绘（只渲染可见的 30 行） | 24~29 ms（约 40 fps） |
| 搜索到 0 条 → 清空搜索框 | 顶部 30 行立即完整显示，无空白 |
| 启动到窗口出现 | 约 200 ms（索引随后在后台加载，状态栏显示「加载数据库…」） |
| 索引体积 | 约 73 字节/项（523 万项 ≈ 366 MB） |

> 结论：在 500 万条级别的索引上，搜索、排序、滚动刷新都在**百毫秒以内**，体感「输入即出结果」，不输 Everything。

---

## 下载与快速开始

1. 到 [Releases](../../releases) 下载最新版 `EveryNothing.zip`，解压到任意可写目录（例如 `D:\Tools\EveryNothing\`）。压缩包内包含 `EveryNothing.exe`、`Hooks\` 原生组件目录和默认 `config.json`（不包含本机路径、索引和缓存等运行配置）。
2. 双击 `EveryNothing.exe` 运行（Win10 / Win11 x64 自带 .NET Framework 4.6.2+，无需安装任何运行时）。
3. 首次启动会自动建索引：状态栏显示「更新数据库…」和扫描进度，**边扫描边把已索引结果逐步显示到列表**，不会长时间空白等待。
   - 无配置时默认索引根只保留 `C:\`（存在时），不会自动加入 `W:\` 或用户目录。
   - 在 **工具 → 选项** 里增删索引目录，支持网络盘符（`W:\`）和 UNC 路径（`\\server\share\`）；添加目录使用现代 `IFileOpenDialog` 选择框。
4. 扫完即可在搜索框输入关键词；之后每 15 分钟自动做一次**增量刷新**（只扫变化目录，零点几秒），本地盘上的增删改通过文件系统监视实时同步到索引。

生成的运行文件（都在 exe 同目录，均不需要手工管理）：

| 文件 | 说明 |
| --- | --- |
| `EveryNothing.exe` | 主程序（命令行也支持 `--scan` / `--query` / `--synth`） |
| `Hooks\` | 资源管理器追踪原生组件（32/64 位 DLL 与宿主 exe，发布包附带） |
| `EveryNothing.ini` | 配置文件，首次运行自动生成，可手工编辑（重启生效） |
| `EveryNothing.idx` | 本地索引文件（二进制格式 `EVIDX005`），约 73 字节/项 |
| `EveryNothing.icons` | exe 图标缓存（按修改时间自动失效） |
| `config.json` | 文件类型分类配置（首次运行自动生成内置分类） |
| `debug\` | 出错时生成的诊断日志目录（平时不存在） |

---

## 使用说明

### 搜索语法

| 输入 | 含义 |
| --- | --- |
| `合同 2024` | 同时包含（AND） |
| `"项目 计划"` | 精确短语 |
| `ext:pdf;docx` 或 `*.pdf` | 按扩展名（多个用 `;` `,` `|` 或空格分隔） |
| `财务\2024` | 路径中依次包含这两层（中间可隔若干层目录） |
| `!草稿` 或 `-草稿` | 排除名称含该词的文件 |
| `*报告*2024*` | 通配符 `*` `?` |
| `file:` / `file:pdf` | 只搜**文件**（可直接跟条件：`file:pdf` = 只搜文件且名称含 pdf） |
| `folder:` / `folder:采购部` | 只搜**文件夹**（同上可跟条件） |
| `W:\采购部 *.pdf` | **路径与文件名混写**：含 `\`（或 `/`）的词按路径匹配，其余词按文件名匹配，自动判断，无需引号 |
| `W:\采购部\*.pdf` | **整段路径通配**：最后一段含 `*`/`?` 时匹配节点自身名，前面各段匹配祖先目录 |
| `C:\Windows\ *.exe` | **盘符开头 = 从根严格匹配**：路径必须以 `C:\Windows\` 开头；`C:\Windows` 可匹配 `C:\Windows Kits\`，`C:\Windows\` 只匹配名为 `Windows` 的目录 |
| `\Windows\ *.exe` | **不带盘符 = 路径中的任意位置**：路径中包含 `\Windows\` 即可（不会匹配 `\Windows Kits\`） |
| `\Windows *.exe` | 不带结尾 `\` 时可以匹配 `\Windows Kits\` 这种以该词开头的目录名 |
| `采购部 *.pdf file:` | 自由组合，如“只要文件” + “路径含采购部” + “pdf” |

说明：一个词是路径还是文件名只看它**是否含有 `\`**（或 `/`）；路径词按目录名分段匹配，目录名边界会按词的写法对齐（词首带 `\` 需从目录名开头匹配，词尾带 `\` 或后面还有分段时需匹配到目录名结尾），分段之间仍允许隔着若干层目录（例如 `财务部\2024` 能命中 `D:\...\财务部\2024\预算.xlsx`）；以盘符+冒号开头（如 `C:\Windows\`）时必须从索引根、也就是路径开头开始严格逐段匹配。

### 菜单栏分类过滤

菜单栏最右侧固定有 7 个分类项：**文档、图片、视频、音频、代码、压缩包、其他**（顺序和格式来自 `config.json`）。

- 点一下某个分类（如「文档」），菜单项高亮 + 搜索框最前面出现漏斗图标，结果中只保留该类文件；再点一次取消。
- 每次只能选一个分类；和搜索词叠加生效（例如输入 `report` 再点「文档」= 只要文档类里的 report）。
- 内置分类已经写好常见扩展名：
  - **文档**：`*.doc;*.docx;*.docm;*.dot;*.dotx;*.txt;*.rtf;*.odt;*.wps;*.wpt;*.pdf;*.ofd;*.xls;*.xlsx;*.xlsm;*.xlsb;*.csv;*.et;*.ppt;*.pptx;*.pptm;*.pps;*.ppsx;*.dps;*.md;*.markdown;*.epub;*.mobi;*.azw3;*.tex`
  - **图片**：`*.jpg;*.jpeg;*.jfif;*.png;*.gif;*.bmp;*.tif;*.tiff;*.webp;*.ico;*.svg;*.psd;*.psb;*.ai;*.cdr;*.eps;*.raw;*.cr2;*.cr3;*.nef;*.arw;*.dng;*.orf;*.rw2;*.heic;*.heif;*.avif;*.tga;*.xcf;*.sketch`
  - **视频**：`*.mp4;*.m4v;*.mkv;*.avi;*.mov;*.wmv;*.flv;*.f4v;*.rm;*.rmvb;*.mpg;*.mpeg;*.ts;*.m2ts;*.mts;*.3gp;*.3g2;*.webm;*.vob;*.ogv;*.asf;*.divx;*.mxf;*.m4s`
  - **音频**：`*.mp3;*.wav;*.flac;*.ape;*.aac;*.ogg;*.oga;*.wma;*.m4a;*.m4b;*.opus;*.alac;*.aiff;*.aif;*.amr;*.ac3;*.dts;*.mid;*.midi;*.mka;*.dsf;*.dff;*.wv`
  - **代码**：`*.cs;*.java;*.c;*.cc;*.cpp;*.cxx;*.h;*.hh;*.hpp;*.hxx;*.inl;*.m;*.mm;*.swift;*.go;*.rs;*.py;*.pyw;*.pyi;*.rb;*.php;*.js;*.jsx;*.ts;*.tsx;*.mjs;*.cjs;*.vue;*.svelte;*.html;*.htm;*.css;*.scss;*.sass;*.less;*.xml;*.json;*.jsonc;*.yaml;*.yml;*.toml;*.ini;*.cfg;*.conf;*.properties;*.sql;*.sh;*.bash;*.zsh;*.bat;*.cmd;*.ps1;*.psm1;*.psd1;*.lua;*.pl;*.pm;*.r;*.scala;*.kt;*.kts;*.groovy;*.gradle;*.dart;*.vb;*.fs;*.csproj;*.sln;*.vbproj;*.fsproj;*.asm;*.s;*.v;*.sv;*.vhd;*.vhdl;*.cmake;*.mk;*.proto;*.thrift;*.graphql;*.dockerfile`
  - **压缩包**：`*.zip;*.zipx;*.rar;*.7z;*.tar;*.gz;*.tgz;*.bz2;*.tbz;*.tbz2;*.xz;*.txz;*.zst;*.lz4;*.lzma;*.lz;*.z;*.cab;*.arj;*.lzh;*.lha;*.ace;*.iso;*.jar;*.war`
  - **其他**：不属于以上分类的全部文件
- **工具 → 编辑分类筛选…**：左侧列表单选分类，可用按钮上下移动调整菜单顺序；右侧多行文本框填写分号分隔的通配符；保存时自动去重并排序，写回 `config.json` 并立刻刷新菜单。也可以直接手工编辑 `config.json`，保存后程序会自动热加载并刷新菜单，无需重启。

### 资源管理器追踪

**工具 → 资源管理器追踪** 是 v2.0 新增的全自动路径追踪功能，菜单位于「工具」下拉菜单最下方并用分隔线隔开，**默认不启用**，勾选后立即生效。

启用后程序会：

1. 持续跟踪最后可用的资源管理器定位目录（通过 ShellWindows COM 获取当前/最后活动的资源管理器窗口路径；资源管理器窗口关闭后保留最后路径）。
2. 自动监视系统标准对话框（打开文件 `OpenFileDialog`、保存文件 `SaveFileDialog`、现代 `IFileOpenDialog` 选择文件夹、旧式 `FolderBrowserDialog` 选择文件夹），对话框出现时自动导航，**不需要点击任何按钮或右键**。
3. 定位规则：
   - 如果打开对话框之前前台窗口是 **EveryNothing**，并且结果列表中聚焦（选中）了某个文件夹或文件 → 直接定位到该位置（文件则定位到其父目录并选中该文件）。
   - 如果 EveryNothing 收在系统托盘中、前台是资源管理器或其他程序 → 定位到最后可用的资源管理器目录。
   - 在 EveryNothing 中切换选中项或资源管理器切换目录时，追踪位置实时更新。
4. 定位通过 `Hooks\` 下的原生 Hook 组件（`EveryNothingHookHost32/64.exe` + `EveryNothingHook32/64.dll`）直接操作对话框导航（如 `IShellBrowser::BrowseObject`），自动按目标对话框位数使用 32/64 位组件；原生导航不可用时回退到 UI Automation 兼容路径。

> 注意：请保持 `EveryNothing.exe` 同目录下存在 `Hooks\` 文件夹；不要单独只拷走 exe。若删除或改名 `Hooks\`，资源管理器追踪的自动定位能力会失效。

### 列与列头菜单

默认显示 4 列：**名称、路径、大小、修改时间**。点任意列头按该列升/降序排序（列头显示 ▲/▼）。

在列头上右键弹出菜单（与 Everything 相同）：

- **自适应栏目大小(S)** —— 按当前结果内容 + 列头文字一次性算好每列宽度（立即执行一次，不是选项）
- **自动调整列宽(A)　Ctrl+Num +** —— 勾选后每次搜索结果变化都自动重算列宽；再按一次取消
- 分隔线
- 13 个列勾选项（勾上显示、去掉隐藏，至少保留一列）：
  `名称 / 路径 / 大小 / 扩展名 / 类型 / 修改时间 / 创建时间 / 访问时间 / 属性 / 最近修改时间 / 运行次数 / 最近打开时间 / 文件列表名`

显示列与列宽会写回 `EveryNothing.ini`，下次启动保持。

> 说明：索引里记录的是 NTFS 的四项元数据（大小、修改时间、创建时间、访问时间）与属性字节。
> “最近修改时间”列当前与“修改时间”同值；“运行次数 / 最近打开时间 / 文件列表名”是 Everything 特有的字段，本工具保留列位以便布局一致，内容为空。

### 过滤规则

**工具 → 选项 → 过滤**：不显示的文件/文件夹名称，多个通配符用 `;` 分隔，默认 `*.lnk;~*.*`（排除快捷方式 `.lnk` 和 Office 临时文件 `~$xxx.docx` 之类以 `~` 开头带点的名字）。

- 过滤项不进入搜索结果，但仍计入索引总数（状态栏中间「索引已更新：N 项」是索引条目总数，左侧「N 个对象」是过滤后的当前结果数）。
- 注意 `~*.*` 只匹配名字以 `~` 开头的项目，**不会**过滤带「隐藏」属性但没有 `~` 前缀的文件。

### 快捷键

| 按键 | 作用 |
| --- | --- |
| 直接输入 | 边打边搜（约 110 ms 去抖，百万级百毫秒内出结果） |
| `Alt+D` | 定位并全选搜索框 |
| `Enter` | 打开 |
| `Ctrl+Enter` | 在资源管理器中定位（打开路径） |
| `Ctrl+A` / `Ctrl+C` | 结果列表全选 / 复制完整路径（焦点在搜索框时 `Ctrl+A` 全选搜索文字） |
| `Ctrl+Shift+C` | 复制文件名 |
| `Ctrl+Num +` | 切换「自动调整列宽」 |
| `F5` | 立即全量重建索引 |
| `Esc` | 清空搜索框 |
| `Del` | 删除到回收站（有确认） |

### 托盘与单实例

- **单实例（按目录区分）**：互斥体和唤醒事件按程序所在目录的路径哈希命名，同一目录只允许一个实例（再次启动会唤醒已运行实例，即使它藏在托盘里）；不同目录的拷贝互不影响，各自使用同目录的 `config.json` 与索引文件。
- **关闭 = 收进系统托盘**：点右上角 × / Alt+F4 只隐藏窗口不退出（同时保存列宽、窗口位置）。只有托盘右键「退出」或 文件 → 退出 才真正退出。
- 隐藏到托盘时会按间隔把内存中的实时补丁合并写入索引文件（程序处于前台使用时不写，避免干扰滚动）。

### 状态栏

- 左：当前结果数（`N 个对象`）或选中数
- 中：`索引已更新：N 项  月-日 时:分`（或启动加载时显示「加载数据库…」/ 扫描时显示「更新数据库…」）

---

## 配置文件

### EveryNothing.ini

```ini
[EveryNothing]
; 要建立索引的目录，多个用分号 ; 分隔，支持网络盘符和 UNC 路径
roots=C:\
; 自动增量刷新间隔（分钟），0 = 只手工刷新
refresh_minutes=15
; 启动时自动刷新一次
scan_on_start=1
; 扫描并发线程数，0 = 自动（网络路径自动提高并发）
scan_threads=0
; 搜索/排序线程数，0 = 自动（= CPU 逻辑核心数）
search_threads=0
; 搜索时是否默认把每个词都当作匹配完整路径（0 = 只匹配文件名）
match_path=0
; 资源管理器追踪（1 = 启用，默认 0 不启用）
explorer_track=0
; 排序列 ID 与方向（0 名称 1 路径 2 大小 3 扩展名 4 类型 5 修改时间 6 创建时间
; 7 访问时间 8 属性 9 最近修改时间 10 运行次数 11 最近打开时间 12 文件列表名）
sort_by=0
sort_desc=0
show_statusbar=1
; 不显示的文件/文件夹名过滤规则，多个通配符用分号 ; 分隔
filter=*.lnk;~*.*
; 显示的列 ID（逗号分隔，按显示顺序）
columns=0,1,2,5
; 13 个列的宽度（像素，按列 ID 顺序）
widths=257,446,71,70,140,121,150,150,90,150,70,150,160
maximized=0
window=120,80,1080,700
; 1 = 把扫描/实时补丁/删除等动作写入 debug\debug.log（排查索引不同步用，平时保持 0）
debug_trace=0
```

> 界面主题没有配置项：始终自动跟随系统的深色/浅色设置。

### config.json

```json
{
  "_说明": "文件类型分类配置：数组顺序即菜单栏顺序；patterns 为分号 ; 分隔的通配符（不区分大小写）；可在 工具→编辑分类筛选 中修改，或手工改本文件后自动生效。其他 的 patterns 留空表示不属于其余分类的全部文件。",
  "categories": [
    { "name": "文档", "patterns": "*.doc;*.docx;...;*.xlsx" },
    { "name": "图片", "patterns": "*.jpg;*.png;...;*.xcf" },
    { "name": "视频", "patterns": "*.mp4;*.mkv;...;*.wmv" },
    { "name": "音频", "patterns": "*.mp3;*.wav;...;*.wv" },
    { "name": "代码", "patterns": "*.cs;*.java;...;*.zsh" },
    { "name": "压缩包", "patterns": "*.zip;*.zipx;*.rar;*.7z;*.tar;*.gz;*.tgz;*.bz2;*.tbz;*.tbz2;*.xz;*.txz;*.zst;*.lz4;*.lzma;*.lz;*.z;*.cab;*.arj;*.lzh;*.lha;*.ace;*.iso;*.jar;*.war" },
    { "name": "其他", "patterns": "" }
  ]
}
```

完整的内置默认内容见仓库里的 [config.json](config.json)（首次运行若缺失也会自动生成同样的默认配置）。运行中手工修改并保存 `config.json` 后，程序会在约 1 秒内自动重新读取分类并重建菜单栏分类项，无需重启；若分类列表解析失败会回退到内置默认分类。

### 线程设置建议值

**结论：`scan_threads` 留 `0`（自动 = CPU 逻辑核心数 + 4，10 核 → 14），正好是最优值。**

同一棵 5.6 TB 网络盘（1,145,726 项 / 176,274 个目录）全量扫描三组对照：

| `scan_threads` | 全量扫描耗时 | 折算吞吐 |
| --- | --- | --- |
| 8 | 720 秒 | 245 目录/秒 |
| **14（自动）** | **620 秒** | **284 目录/秒** |
| 32 | 677 秒 | 260 目录/秒 |

- 网络盘建议 8~16 线程，本地盘 8~16；**并发不是越大越好**，32 线程反而比 14 线程慢约 9%。
- `search_threads` 建议留 `0`（自动 = CPU 逻辑核心数）：搜索是纯内存计算，超过物理核心数没有收益。

---

## 运行时文件与数据格式

程序运行时会在 **`EveryNothing.exe` 所在目录**（即实际工作目录，便携式，不写注册表和 AppData）读写以下文件。`EveryNothing.idx`、`EveryNothing.icons`、`EveryNothing.ini`、`config.json` 这四个核心运行文件说明如下：

| 文件 | 是否自动生成 | 能否在界面中编辑 | 能否手动编辑 | 删除后的影响 |
| --- | --- | --- | --- | --- |
| `EveryNothing.idx` | 自动：扫描/刷新/实时补丁落盘时生成并整体重写 | 仅可查看/重建：选项里显示索引条目数与文件大小，`F5` 重新扫描 | ❌ 二进制索引，不支持手工编辑 | 安全：下次启动会自动全量扫描重建（耗时取决于索引规模） |
| `EveryNothing.icons` | 自动：列表显示 exe 图标时按需提取并缓存 | ❌ 无界面 | ❌ 二进制缓存，不支持手工编辑 | 安全：删掉后首次显示 exe 时重新提取图标 |
| `EveryNothing.ini` | 半自动：缺失时使用内置默认值，首次保存配置（点「选项→确定」或关闭程序）时生成/写回 | ✅ 「工具 → 选项」可改索引目录、刷新间隔、线程数、启动刷新、默认匹配路径、显示状态栏、过滤规则；列显示/列宽/排序/窗口位置由界面操作自动记录 | ✅ 纯文本 INI，可手工修改，**重启程序生效** | 安全：下次启动恢复内置默认配置，关闭时重新生成 |
| `config.json` | 自动：首次运行若缺失则按内置分类写出默认文件 | ✅ 「工具 → 编辑分类筛选」可增删改分类和通配符，保存即写回 | ✅ UTF-8 JSON，可手工修改，**运行中修改保存后自动热加载生效，无需重启** | 安全：下次启动重新生成默认分类 |

> 写盘采用“先写 `*.tmp` 再替换”的方式，所以正常运行时偶尔看到 `EveryNothing.idx.tmp` / `EveryNothing.icons.tmp` 属于正常现象；程序异常退出时可能残留临时文件，可直接删除。`debug\debug.log` 和 `EveryNothing-error.log` 只在开启调试追踪或发生异常时产生，也都可以随时删除。

### EveryNothing.idx 格式（`EVIDX005`）

自动生成的二进制索引文件，保存全量目录树的扁平数组（所有节点按“先父后子”的顺序排列，用 `Parent` 下标串成树，不存完整路径字符串）。所有整数为小端序；字符串采用 `BinaryWriter.Write(string)` 编码（7-bit 变长字节长度 + UTF-8 字节）。

| 顺序 | 内容 | 类型/长度 |
| --- | --- | --- |
| 1 | 魔数 `EVIDX005`（ASCII） | 8 字节 |
| 2 | 节点总数 `count` | int32 |
| 3 | 索引生成时间 `ScannedAt`（本地 `DateTime.Ticks`） | int64 |
| 4 | 索引根目录数量 `rootCount` | int32 |
| 5 | 根目录列表（如 `C:\`、`W:\`、`\\server\share\`），逐项为 7-bit 长度 + UTF-8 字符串 | 变长 |
| 6 | 墓碑掩码：`count` 个字节，`1` = 该节点已删除/不参与搜索（实时补丁产生，全量重建后清零） | count 字节 |
| 7 | 节点记录 × `count`，每条依次为：`Flags`（byte，bit0=目录）、`Parent`（int32，根为 -1）、`Size`（int64）、`MTime`（int64）、`CTime`（int64）、`ATime`（int64，均为原始 FILETIME，UTC 100ns）、`Attr`（uint32，`FILE_ATTRIBUTE_*` 属性位）、`Name`（7-bit 长度 + UTF-8） | 变长 × count |
| 8 | 按名称升序排好的节点顺序表：`count` 个节点下标（int32），启动时直接复用，免去重新排序 | count × 4 字节 |

说明：索引只保存文件名/路径结构与文件属性，不保存文件内容；格式带魔数版本号，若读到不认识的旧版本魔数会忽略文件并自动重新扫描；不支持手工编辑，需要刷新直接删除该文件或按 `F5` 重建。

### EveryNothing.icons 格式（`EVICON01`）

自动生成的 exe 真实图标缓存，避免每次启动都从每个 exe 重新提取图标。键为 exe 完整路径，值包含其修改时间与 16×16 PNG；exe 被替换导致修改时间变化时会自动重新提取并覆盖旧项。缓存最多保留 4000 项，每新增 8 项以及程序退出时自动写盘。

| 顺序 | 内容 | 类型/长度 |
| --- | --- | --- |
| 1 | 魔数 `EVICON01`（ASCII） | 8 字节 |
| 2 | 条目数 `count` | int32 |
| 3 | 条目 × `count`，每条依次为：`Path`（7-bit 长度 + UTF-8 完整路径）、`MTime`（int64，原始 FILETIME，用于判断 exe 是否变更）、`PngLength`（int32）、`PngData`（`PngLength` 字节，16×16 32bpp ARGB 的 PNG 数据） | 变长 × count |

说明：纯缓存文件，不参与搜索；格式不支持手工编辑，删除后会自动重新提取生成。

### EveryNothing.ini 格式

UTF-8 纯文本 INI，只有一个 `[EveryNothing]` 节，每行 `键=值`，`;` 开头为注释。全部键及含义见上文 [EveryNothing.ini](#everynothingini)；其中「工具 → 选项」可编辑 `roots`、`refresh_minutes`、`scan_on_start`、`scan_threads`、`search_threads`、`match_path`、`show_statusbar`、`filter`，`explorer_track` 由「工具 → 资源管理器追踪」菜单勾选维护，其余 `sort_by`、`sort_desc`、`columns`、`widths`、`maximized`、`window`、`debug_trace` 由界面操作或手工编辑维护。程序启动时读取，运行中不会热加载手工修改，改完请重启。

### config.json 格式

UTF-8（无 BOM）JSON，仅包含菜单栏文件类型分类配置：顶层 `categories` 数组顺序即菜单栏显示顺序，每项为 `{ "name": "分类名", "patterns": "分号 ; 分隔的通配符" }`（不区分大小写，也兼容 `patterns` 写成字符串数组）；内置的「其他」分类 `patterns` 留空表示“不属于其余分类的全部文件”。完整默认内容见仓库 [config.json](config.json)，界面入口为「工具 → 编辑分类筛选」。缺失或解析失败时会回退到内置默认分类并重新生成。程序运行期间每 500ms 检查同目录 `config.json` 的修改时间和大小，连续两次稳定后自动重新加载并重建菜单栏分类项。

---

## 从源码构建

```
src\             C# 源码（.NET Framework 4.6.2 / C# 7.3，WinForms + Win32 P/Invoke，无第三方依赖）
native\          资源管理器追踪用的 32/64 位原生 Hook 源码与构建脚本（C++）
build.ps1        一键构建脚本（PowerShell）
config.json      默认文件类型分类配置
```

```powershell
pwsh -NoProfile -File .\build.ps1
```

`build.ps1` 会：

1. 如果 `_build\app.ico` 不存在，用代码（System.Drawing）现画一个 16~256 全尺寸的蓝色放大镜图标；
2. 定位 Roslyn `csc.exe`（VS 2022 或更高）或退回系统自带 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`；
3. 调用 `native\build_native.ps1` 用 Visual Studio C++ 工具链构建 32/64 位原生 Hook 组件到 `Hooks\`（`EveryNothingHook32/64.dll`、`EveryNothingHookHost32/64.exe`）；
4. 以 `/target:winexe /platform:x64 /optimize+` 编译所有 `src\*.cs` 并嵌入图标与 manifest，输出 `EveryNothing.exe`（约 260 KB）。

发布压缩包时至少需要包含 `EveryNothing.exe`、`Hooks\` 整个目录和 `config.json`；不要打包 `EveryNothing.ini`、`EveryNothing.idx`、`EveryNothing.icons`、`debug\` 等本机配置/缓存文件。

模块划分：

| 文件 | 职责 |
| --- | --- |
| `Program.cs` | 入口、按目录区分的单实例互斥体、托盘唤醒事件、命令模式（`--scan` / `--query` / `--synth`） |
| `MainForm.cs` | 主界面、菜单、列表虚拟模式、列头自绘与菜单、自绘滚动条覆盖层、托盘、实时补丁、搜索调度、配置热加载 |
| `Model.cs` | 索引数据结构（平行数组 + 父指针）与 `EVIDX005` 二进制读写 |
| `Scanner.cs` | `FindFirstFileExW` + `FIND_FIRST_EX_LARGE_FETCH` 多线程扫描、增量刷新（子树复用）、扫描中渐进快照 |
| `Query.cs` | 搜索语法编译、`file:`/`folder:`/通配符/路径链匹配、过滤掩码/分类掩码、并行搜索与排序 |
| `LivePatch.cs` | 内存实时补丁（新增/删除/改名），墓碑标记 |
| `LocalWatcher.cs` | 本地盘 FileSystemWatcher → 实时补丁 |
| `Config.cs` | `EveryNothing.ini` 与 `config.json` 读写、默认分类、分类热加载 |
| `OptionsForm.cs` / `CategoriesForm.cs` | 选项对话框 / 编辑分类筛选对话框 |
| `ModernFolderPicker.cs` | 现代 `IFileOpenDialog` 文件夹选择框（选项里添加索引目录使用） |
| `ExplorerTrack.cs` / `DialogNav.cs` / `NativeHookBridge.cs` | 资源管理器追踪服务、标准对话框识别与定位、原生 Hook 桥接 |
| `Native.cs` / `Win32Ex.cs` / `Theme.cs` / `Dpi.cs` / `IconCache.cs` / `DebugDiag.cs` | Win32 封装、主题配色与深色化、DPI 缩放、exe 图标缓存、异常诊断日志 |
| `native\EveryNothingHook.cpp` / `native\EveryNothingHookHost.cpp` | 32/64 位原生 Hook DLL 与宿主进程，用于在系统文件对话框中直接导航定位 |

命令模式（便于脚本/压测）：

```powershell
EveryNothing.exe --query "file:pdf"          # 用现有索引执行一次查询并打印命中数与耗时
EveryNothing.exe --scan                      # 命令行全量/增量扫描并保存索引
EveryNothing.exe --synth 6000000             # 生成 600 万条合成索引做搜索基准
```

---

## 已知限制

- 只索引**文件名和属性**，不索引文件内容。
- 跳过 junction / 符号链接（避免环路）。
- 目录时间戳在 NTFS / SMB 上只在“子项增删改名”时变化；如果某文件只是内容或大小变了而目录没动，增量刷新不会发现它，需要时按 `F5` 全量重建（本地盘由 FileSystemWatcher 实时补丁覆盖，不受此限制）。
- 网络盘离线时程序继续使用上次的索引文件（打开/定位会失败）。
- 「最近修改时间 / 运行次数 / 最近打开时间 / 文件列表名」4 列无真实数据来源（见上文说明）。
- 实时补丁产生的墓碑（已删除标记）计入索引总数，全量重建后清零。
- 资源管理器追踪只针对系统标准文件/文件夹对话框（`OpenFileDialog`、`SaveFileDialog`、现代 `IFileOpenDialog` 文件夹选择、旧式 `FolderBrowserDialog`）；非标准自绘对话框不在监控范围内，且依赖同目录 `Hooks\` 原生组件。
- 资源管理器追踪默认关闭，需在「工具 → 资源管理器追踪」手动勾选启用。

---

## 问题排查（debug 日志）

程序捕获未处理异常并写入 exe 同目录的 `debug\`：

- `debug\debug.log`：概要（异常类型、消息、堆栈、来源模块、版本、索引状态等，单文件超过 2 MB 自动轮转为 `debug.old.log`）
- `debug\err_*.txt`：出错瞬间的详细状态快照（当前查询、索引根目录、实时补丁/监听状态、窗口与列表状态等）
- `EveryNothing.ini` 里设 `debug_trace=1` 可额外把扫描、实时补丁、删除等关键动作追加到 `debug\debug.log`（平时保持 0）

遇到问题时把 `debug\` 目录打包附在 issue 里即可。

---

## 开源协议

[MIT](LICENSE) © 2026 oMMh6666

参考项目：[fsearch](https://github.com/cboxdoerfer/fsearch)、[Everything](https://www.voidtools.com/)（仅作灵感与界面布局参考，无任何代码/资源复用）。