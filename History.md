# EveryNothing 修复记录

按时间倒序排列，最新的修复放在最上面。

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