# EveryNothing 修复记录

按时间倒序排列，最新的修复放在最上面。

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