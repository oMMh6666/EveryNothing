# EveryNothing 修复记录

按时间倒序排列，最新的修复放在最上面。

## 2026-12-20：搜索框光标继续下移到垂直居中 — 版本 1.1.4.0

**问题**

- 1.1.3.0 关闭 `AutoSize` 后文字下缘不再裁切，但原生单行 EDIT 的插入光标仍从控件顶部开始绘制，视觉上仍贴近搜索框上边框。

**原因**

- WinForms 单行 `TextBox` 即使撑满高度，原生 EDIT 仍把编辑行（光标高度约等于字体行高）放在客户区顶部，多出的高度全部留在底部，并不会自动垂直居中。

**修复**

- `src/MainForm.cs`
  - 新增 `LayoutSearchBox()`：根据 `search.PreferredHeight + Dpi.Scale(2)` 计算编辑行高度，并把剩余空间通过 `searchBox.Padding` 的上下内边距按约 1:1 分配，使编辑行（光标和文字）在搜索框内垂直居中并略偏下，上下各保留 1~2px 边框留白。
  - `searchBox.Resize`、`ApplyDpiMetrics`、`UpdateCategoryIcon` 统一调用该方法重新布局；字体为点值随 DPI 自动放大、`PreferredHeight` 随字体度量变化，配合 `Dpi.Scale` 在 125%/150%/200% 缩放下保持居中且不裁切。
- 版本号更新为 `1.1.4.0`。

**验证**

- 构建后文件版本/产品版本为 `1.1.4.0`。
- 96 DPI 实测：搜索输入框高度 19px，位于搜索框内第 3px 起始处（上下内边距 3px/2px），光标与文字整体较 1.1.3.0 下移 2px，距上边框 2px；输入 `gjpqy 123` 文字完整、底部未裁切。

## 2026-12-20：修复搜索框文字/光标上偏与下缘裁切 — 版本 1.1.3.0

**问题**

- 搜索文本输入框内，光标和文字整体偏上，字符底部会被裁掉几个像素。

**原因**

- `search` 是单行 WinForms `TextBox`，默认 `AutoSize=true`，其高度被锁定为字体首选高度（96 DPI 下实际只有 17px），即使设置 `Dock=Fill` 也不会撑满搜索框内层（22px）。
- 原生单行 EDIT 在这个过矮的 17px 高度内绘制文字时，上边距占去约 5px，下边距只剩约 1px，导致字符下缘/光标被裁切；同时外层 `searchPanel` 上内边距 4px、下内边距 2px，整体也向下偏置。

**修复**

- `src/MainForm.cs`
  - `search.AutoSize = false`，保留 `Dock = DockStyle.Fill`，让单行输入框按 `searchBox` 内层实际高度撑满；原生单行 EDIT 会在可用高度内垂直居中绘制文字和光标，不再被固定 17px 高度裁切。
  - `searchPanel` 的上下内边距改为对称的 `Dpi.Scale(3)`（原为 4/2），使搜索框整体在搜索栏内垂直居中。
  - 所有尺寸仍通过 `Dpi.Scale(...)` 按实际 DPI 换算；输入框字体为点值随 DPI 自动放大，`AutoSize=false` 后 125%/150%/200% 下文本框高度随父容器同步放大（约为 22×缩放系数），始终高于约 17×缩放系数的字体行高，保持垂直居中且不裁切。
- 版本号更新为 `1.1.3.0`。

**验证**

- 构建后文件版本/产品版本为 `1.1.3.0`。
- 96 DPI 实测：搜索框内 EDIT 高度由 17px 变为 22px，输入带下伸笔画的 `gjpqy 123` 后，文字上下留白均衡，底部不再裁切，光标与文字垂直居中。

## 2026-12-20：修复双击文件夹结果却启动同名程序 — 版本 1.1.2.0

**问题**

- 搜索 `litesmb` 时第 1 项是文件夹 `D:\DSH\SMB\LiteSMB`，双击后没有打开文件夹，反而启动了同目录下的 `LiteSMB.exe`。

**原因**

- 索引中目录节点的路径（`FileIndex.GetPath`）不带末尾反斜杠，单条结果打开时统一走 `Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })`。
- 当目录 `D:\DSH\SMB\LiteSMB` 与同名程序 `D:\DSH\SMB\LiteSMB.exe` 并存时，Windows ShellExecute 对无扩展名的路径会优先解析为同名 `.exe`，于是启动了程序而不是打开文件夹。

**修复**

- `src/MainForm.cs` 的 `OpenSelected`：单条结果若 `index.IsDir(n)` 为真，改为显式调用 `explorer.exe "<目录路径>"` 打开文件夹；文件仍走 ShellExecute 打开。
- 版本号更新为 `1.1.2.0`。

**验证**

- 构建后文件版本/产品版本为 `1.1.2.0`；验证存在同名目录与程序的场景下双击目录结果打开资源管理器文件夹而非启动同名程序。

## 2026-12-20：修复最小化刷新结果时 ListView.TopItem 空引用异常 — 版本 1.1.1.0

**问题**

- 程序运行较长时间、窗口最小化或处于后台时，实时补丁/扫描触发搜索结果刷新，报错弹窗出现 `System.NullReferenceException: 未将对象引用设置到对象的实例`。
- 错误报告 `E-20261219-195002-001.txt` 调用栈指向 `System.Windows.Forms.ListView.set_TopItem` → `EveryNothing.MainForm.ApplyResults`。

**原因**

- 结果少于 3000 项时会切换为非虚拟模式并逐行填充 `lv.Items`；保持滚动位置时调用 `lv.TopItem = lv.Items[newTop]`。
- 窗口最小化（`ClientSize=0×0`）或列表句柄刚重建时，`ListView.TopItem` 属性 setter 内部可能抛出 `NullReferenceException`，即使外部已经判断 `ListViewItem != null` 也无法阻止，未捕获导致 `Application.ThreadException` 弹窗。

**修复**

- `src/MainForm.cs`
  - `ApplyResults` 非虚拟模式定位顶部行时，对 `lv.Items[newTop]` 和 `lv.TopItem` 赋值整体增加异常保护；失败时回退 `LVM_ENSUREVISIBLE` 原生消息定位。
  - 虚拟模式/顶部与底部定位中的 `EnsureVisible`、`ClearSelection` 等界面操作补充异常保护，避免后台刷新或最小化期间因原生控件状态异常中断 UI 线程。
  - 窗口最小化/客户区为 0×0 时不再操作原生 `ListView`：`ApplyResults` 只更新结果集 `view` 和状态栏并标记待同步，窗口恢复后再由 `SyncPendingList` 重新填充列表并重绘，避免最小化期间填行出现“状态栏有对象数但列表空白”，同时避开 `ListView.set_TopItem` 空引用。
  - 审计 debug 目录其余 6 份 `E-20261218-*.txt` 崩溃报告（均为 v1.0.0 的 `MainForm.TypeName` 空引用）：`TypeName`、`CellText`、`GetIconIndex`、`CompiledQuery.GetExtension` 全面补齐空值与数组越界防御（`name ?? ""`、数组空引用检查、扩展名为空直接返回）。
- 文件版本 / 产品版本更新为 `1.1.1.0`。

**验证**

- 构建后文件版本/产品版本为 `1.1.1.0`。
- 最小化窗口后执行搜索并在后台实时补丁刷新结果（结果数从 1 项变为 2 项），程序保持运行、debug 目录未新增错误报告；恢复窗口后重新同步列表并重绘，列表正常显示 2 行，不出现空白。

## 2026-12-19：修复搜索时 *.lnk 过滤失效 + 支持结果拖放到其他程序 — 版本 1.1.0.0

**问题**

- 搜索 `pdf` 这类单词时，全局过滤规则 `*.lnk` 失效，结果中仍会出现 pdf 相关的 `.lnk` 快捷方式。

**原因**

- `src/Query.cs` 的过滤掩码（`ExcludedMask`）和分类掩码（`CategoryMask`）只按规则键判断是否可复用，没有检查掩码长度是否仍覆盖当前索引条目数。
- 实时补丁往索引尾部追加新节点后 `idx.Count` 增长、掩码长度小于条目数；此时简单单词查询的快速路径因 `maskOk = false` 直接跳过过滤检查，导致 `*.lnk` 等全局过滤完全不生效（走逐条 `Match` 的复杂查询不受影响，因此只在纯关键词搜索时暴露）。
- 分类掩码存在同样的长度过期问题。

**修复**

- `src/Query.cs`
  - `EnsureFilterMask` / `EnsureCategoryMask` 复用时增加 `mask.Length >= idx.Count` 校验，索引追加后自动重建掩码。
  - `Search` / `SearchOrdered` 直接使用 `Ensure*Mask` 返回的掩码并校验长度；当存在过滤规则但掩码不可用时禁用简单快速路径，回退到逐条 `Match`（内部会按规则兜底匹配），保证全局过滤和分类过滤始终生效。
- `src/MainForm.cs`
  - 列表新增 `ItemDrag` 处理：单选或多选结果后可直接拖拽到资源管理器、聊天窗口、Office 等程序；拖放数据为标准的 `DataFormats.FileDrop`（`CF_HDROP`）完整路径数组，一次性传入所有选中文件/文件夹，拖放效果为 Copy。
- `README.md`：补充拖拽说明，更新路径修复后的 `C:\Windows *.dll` 实测命中数与截图说明。

**验证**

- 构建后文件版本/产品版本为 `1.1.0.0`；实测 `C:\Windows *.exe` 命中 6,433 项、全部位于 `C:\Windows\` 下。
- 模拟实时补丁追加新条目后查询简单关键词：新建并已被实时索引的 `.txt` 文件正常显示 1 项，同名前缀的 `.lnk` 文件仍被全局过滤规则排除（0 项）。
- 拖放实测：多选 2 个结果拖到标准 WinForms 文件拖放目标窗口，收到 `FileDrop` 路径数组且包含全部 2 个文件；单选 1 个结果拖出同样正确收到 1 个文件路径。

## 2026-12-19：路径搜索边界修复（盘符开头严格匹配 / 路径词按目录名边界匹配）— 版本 1.0.1.0

> 版本规则：修复 BUG 递增倒数第 2 位（构建号，1.0.0.0 → 1.0.1.0）；用户未指定大版本的功能新增递增第 2 位（次版本号，1.0.x.x → 1.1.x.x）；指定大版本时递增第 1 位（主版本号）。

**问题**

- 在搜索框输入 `C:\Windows\ *.exe` 时，结果中出现 `C:\Program Files (x86)\Windows Kits\...` 下的 exe，不符合预期。
- 期望语义：
  - 路径词带「盘符 + 冒号」（如 `C:\Windows\`）时必须从路径开头严格匹配，只匹配 `C:\Windows\` 开头的路径；
  - 只有写成 `\Windows\` 这种不带盘符的路径词才匹配路径中间包含的部分（且只匹配目录名正好为 `Windows` 的层级，不应命中 `Windows Kits`）；
  - 写成 `\Windows`（不带结尾 `\`）时才应匹配 `\Windows Kits\` 这种以该词开头的目录名。

**原因**

`src/Query.cs` 中所有路径词都被拆成若干段后在祖先节点名称上逐段做子串匹配：`C:\Windows\` 被拆成 `C:` 和 `Windows`，`Windows` 作为子串命中了目录名 `Windows Kits`；同时因为没有区分词首/词尾是否带路径分隔符，`\Windows\` 与 `\Windows` 的行为也没有区别。

**修复**

- `src/Query.cs`
  - 新增 `CompiledQuery.AnchoredPath`：以「盘符 + 冒号」开头的路径词从索引根（如 `C:\`，也兼容索引根是子目录或 UNC 根的情况）开始逐段严格前缀匹配，支持 `/` 与 `\`、末尾通配符（如 `C:\Windows\*.exe`）和整段通配。
  - 新增 `CompiledQuery.PathChain` 边界标记（`LeadSep`/`TrailSep`）：不带盘符的路径词仍允许匹配路径任意位置及分段间跨目录，但按目录边界对齐——词首带分隔符需从目录名开头匹配，词尾带分隔符或后面还有分段时需匹配到目录名结尾。由此 `\Windows\` 只匹配目录名 `Windows`，`\Windows` 可匹配 `Windows Kits`。
  - 通配型路径词 `WildPath` 增加 `LeadSep` 边界并对祖先分段应用同样的目录名边界规则；根节点名称自带多段路径（UNC 根 / 非盘符根目录）时拆成虚拟分段匹配。
  - 更新 `CanNarrow` 增量收窄判断，加入 `AnchoredPaths` 并改用规范化 `Key` 比较路径条件，避免逐字输入时错误复用上一轮结果。
  - `IsSimpleSingleTerm` / `IsBaseQuery` / `IsEmpty` 纳入 `AnchoredPaths`。
- `README.md`：更新「搜索语法」说明，新增「运行时文件与数据格式」章节，补充 `EveryNothing.idx`、`EveryNothing.icons`、`EveryNothing.ini`、`config.json` 的生成方式、编辑入口与二进制/文本格式说明。
- `docs/screenshots/`：重新截取 README 中的四张界面截图，使用修复后的 `C:\Windows\ *.exe` / `C:\Windows\ *.dll` 查询，结果只包含 `C:\Windows\` 下的条目。

**验证**（基于真实索引，约 600 万条量级）

| 查询 | 修复后结果 |
| --- | --- |
| `C:\Windows\ *.exe` | 命中 6,433 项，全部位于 `C:\Windows\` 下，不再包含 `Windows Kits` 等目录 |
| `C:/Windows/ *.exe` | 命中 6,433 项，与反斜杠写法一致 |
| `\Windows\ *.exe` | 命中 11,328 项，仅路径中包含 `\Windows\` 的条目（如 `...\vfs\Windows\...`），不包含 `Windows Kits` |
| `\Windows *.exe` | 命中 12,335 项，包含 `C:\Program Files (x86)\Windows Kits\...` 这类目录 |
| `"C:\Program Files (x86)\Windows Kits\" *.exe` | 命中 649 项，引号内含空格的盘符路径可正常严格匹配 |