# 右枢 · RightLoom — 项目规划书（PLAN.md）

> **全局工程基线**：本项目严格遵守上级目录 [DEVELOPMENT_STANDARDS.md](../DEVELOPMENT_STANDARDS.md) 的全部开发、架构、安全、构建与测试规范。  
> **目标系统**：Windows 11（专精经典右键菜单模式，免 UAC 优先、零 Explorer 注入、零第三方 NuGet 依赖）。

---

## 1. 产品定位与品牌标识

- **双语名称**：`右枢 · RightLoom`
  - `App.DisplayName` = `"右枢"`
  - `App.EnglishName` = `"RightLoom"`
  - `App.FullTitle` = `"右枢 · RightLoom"`
  - 可执行文件：`build/RightLoom.exe`（单文件原生 `.NET Framework 4.8 + WPF` 交付，系统内置 `csc.exe /langversion:5` 编译）。
- **核心解决的两大痛点**：
  1. **流氓软件清理与防复活**：各类国产/第三方软件在右键菜单注册大量静态项与动态 COM 扩展（`ShellEx`），导致菜单冗长、右键卡顿，且删除 `HKLM` 后软件更新又会复活。
  2. **右键 A–Z 自定义快捷键工作台（核心差异化）**：Windows 原生助记键（`&F` 等）一旦与系统内置项或第三方项撞键，按下字母只会循环高亮而无法秒触发。本工具提供离屏真实菜单探测 + A–Z 键位矩阵 + 一键消冲突 + 毫秒级无窗口动作执行器（如右键按 `F` 直接复制无引号路径，且支持多选合并）。
- **同源矢量图标（`AppMark`）**：在 `Theme.xaml` 中以极简几何风格绘制“右键菜单列表 + 高亮快捷键徽章”矢量图，`build.py` 超采样生成多尺寸 `.ico` 嵌入 `RightLoom.exe`。

---

## 2. 单文件多模式架构（一档四用）

为严格遵守单文件交付原则且确保安全隔离，`RightLoom.exe` 在 `Program.Main(string[] args)` 中按命令行参数分发四种运行模式：

1. **默认模式（无参数）**：启动 WPF 桌面工作台（带按当前用户 SID 隔离的单实例 `Mutex`，二次启动唤醒已有主窗）。
2. **极速执行模式（`--run <actionId> [--pipe <name>] <path>`）**：
   - 在 `Main()` 中**不初始化 WPF `Application`、不加载 XAML**，直接走极简 STA 路径执行内置动作或自定义命令；
   - 支持 **50ms Named Pipe 多选聚合**：当用户多选多个文件右键触发同一动作时，首个进程成为 Leader 监听管道收集后续进程传来的路径，去重排序后一次性写入剪贴板（如换行拼接无引号路径），全程无黑框、毫秒级完成。
3. **离屏探测模式（`--probe <scope> <targetPath>`）**：
   - 独立短生命周期 STA 子进程，调用 `SHParseDisplayName` → `IShellFolder::GetUIObjectOf(..., IID_IContextMenu)` → `CreatePopupMenu` → `IContextMenu::QueryContextMenu`；
   - 遍历真实内存 `HMENU`（包括 Explorer 硬编码的系统内置项与第三方 `ShellEx` 动态项）并输出 JSON 到标准输出（或临时文件）后立即退出，彻底隔离劣质第三方 COM DLL 崩溃风险。
4. **视觉验收模式（`--preview <outputDir>`）**：
   - 加载精心构造的拟真示例数据，不读取/修改真实注册表，自动渲染全套核心场景 PNG 截图供 `tests/run.py` 与视觉审查使用。

---

## 3. 界面布局线框图（去惯性工作台设计）

核心阅读/操作动作：**“按场景扫视菜单构成与 A–Z 键位状态 → 一键清理/收纳/消冲突 → 即时验证结果”**。  
采用**通高左导航 + 主工作区 + 联动右侧详情抽屉**三栏现代工作台（支持浅色 / 深色 / 跟随系统、Win11 DWM 圆角、全局清零 `MessageBox.Show`）：

```text
+---------------------------------------------------------------------------------------------------+
| [AppMark] 右枢 · RightLoom    [Win11 经典菜单: 已启用 ●]    [搜索 Ctrl+K]   [刷新 F5]  [主题]      |
+-----------------+---------------------------------------------------+-----------------------------+
| 工作区          |  场景切换: [所有文件] [文件夹] [目录空白] [桌面] [驱动器] |  详情与操作面板             |
|                 |---------------------------------------------------|                             |
| ● 菜单清理      |  [快捷筛选: 全部 | 活跃 | 已屏蔽 | Shift收纳 | COM] |  复制路径（无引号）          |
|   快捷键台      |                                                   |  作用域: 所有文件 (*)        |
|   动作库        |  +---------------------------------------------+  |  来源: HKCU 静态命令         |
|   快照巡检      |  | [F] 复制路径（无引号）   [内置极速]  [● 启用] |  |  快捷键: [ F ] (独占直达 ●)  |
|   操作历史      |  | [F] 添加到收藏夹         [系统静态]  [○ 已隐藏] |  |                             |
|                 |  | [COM] 某网盘上传扩展     [Baidu.dll] [○ 已屏蔽] |  |  冲突状态: 无冲突            |
|                 |  | [COM] 7-Zip Shell Ext   [7-zip.dll] [● 启用] |  |                             |
|                 |  | [S] 移至 Shift 收纳项   [第三方静态] [◐ Shift] |  |  快速操作:                   |
|                 |  +---------------------------------------------+  |  [修改快捷键] [移入Shift]    |
|                 |                                                   |  [隐藏/禁用]  [定位注册表]   |
|                 |  (切换至「快捷键台」时主区上半部展示 A-Z 键位矩阵)  |                             |
|                 |  [A][B][C][D][E][F●][G][H]...[Z]                 |  执行命令:                   |
|                 |   🟢独占直达  🔴键位冲突(点击一键消冲突)  ⚪空闲   |  RightLoom.exe --run ...    |
+-----------------+---------------------------------------------------+-----------------------------+
| 状态栏: 当前场景 24 项 · 已屏蔽 6 项流氓扩展 · 0 处键位冲突 · 最近快照 2026-11-27                   |
+---------------------------------------------------------------------------------------------------+
```

---

## 4. 核心注册表 / COM 治理规范

### 4.1 严格免 UAC 优先的 HKCU 覆写模型
所有注册表访问必须经由 `IRegistryGateway`（真实实现 `WindowsRegistryGateway` 支持 `RegistryView.Registry64`，并支持传入自定义 `RootPrefix` 让自动化测试在 `HKCU\Software\RightLoom.Test.<guid>` 下 100% 真实读写隔离，**绝不污染本机真实注册表**）。

1. **Win11 经典右键菜单开关**：
   - `HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32` 默认值设为 `""` → 启用经典菜单；还原删除对应键 → 恢复 Win11 新版菜单。
2. **静态菜单项（`<Scope>\shell\<Verb>`）无损治理**：
   - **隐藏（抗更新复活）**：在 `HKCU\Software\Classes\<Scope>\shell\<Verb>` 写入 `LegacyDisable = ""`（`REG_SZ`）。
   - **Shift 收纳**：写入 `Extended = ""`（`REG_SZ`），仅在按住 `Shift + 右键` 时出现。
   - **修改助记键 / 文案**：在 `HKCU\Software\Classes\<Scope>\shell\<Verb>` 写入 `MUIVerb = "<新文案>(&X)"`（保留原项 `command` 从 `HKLM` 继承，或当源项已在 `HKCU` 时直接原子更新）。
3. **动态 COM 扩展（`<Scope>\shellex\ContextMenuHandlers\<Name>`）无损屏蔽**：
   - 在 `HKCU\Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked` 写入值名 `"{CLSID}"`，类型为 `REG_SZ`，值为 `"RightLoom: <FriendlyName>"`。
   - 取消屏蔽时删除该值即可无损恢复；通过 `FileVersionInfo` 读取 `InprocServer32` 对应 DLL 的 `ProductName` / `CompanyName` / `FileDescription` 实现厂商识别。
4. **标题与助记键解析**：
   - 标题优先级：`MUIVerb` → `(Default)` → 键名。
   - `@dll,-id` 间接资源通过 `shlwapi.dll!SHLoadIndirectString` 解析真实中文文本。
   - 助记键解析规则：忽略转义的 `&&`，提取首个单 `&` 后的 ASCII 字母或数字（统一大写 `A-Z` / `0-9`）。

### 4.2 原子事务与快照数据结构
数据目录（遵循便携优先原则：若 `.exe` 同级存在 `portable.mode` 则存同级 `data/`，否则存 `%LocalAppData%\RightLoom\`）：
- `settings.json`：主题、上次场景、偏好项、最近巡检时间。
- `actions.json`：用户配置的自定义/内置快捷动作清单（ID、标题、快捷键、作用域列表、内置动作类型或自定义命令模板、是否允许多选、图标路径）。
- `transactions.json`：原子写入历史日志，每条事务记录 `TransactionId`、`TimestampUtc`、`Summary`、`RegistryOps[]`（含写前 `KeyExisted`、`ValueExisted`、`OriginalKind`、`OriginalRawData`、`NewData`），支持精确单步撤销与全量撤销，并做写后核对（Read-After-Write Verification）。
- `snapshot.json`：用户保存的菜单基线快照，用于“一键巡检”发现新冒出来的流氓软件菜单项。
- **兼容迁移旧版迁移包**：自动识别 `HKCU\Software\Classes\*\shell\CopyPathNoQuotes` 与 `%LocalAppData%\CopyPathNoQuotes.Transfer`，提供一键平滑升级为 `RightLoom.exe --run copy-path-no-quotes`（并保留原子回滚记录）。

### 4.3 内置极速动作库（`ActionRunner`）
全部通过 `RightLoom.exe --run <action> "%1"` 触发（支持 Named Pipe 50ms 多选聚合）：
- `copy-path-no-quotes`：复制路径（无引号），多选按 `\r\n` 换行拼接；
- `copy-path-slash`：复制正斜杠路径（`\` → `/`）；
- `copy-file-name`：仅复制文件名（含扩展名）；
- `copy-file-stem`：仅复制文件名（不含扩展名）；
- `copy-sha256`：计算文件 SHA256（大文件支持流式读取）并写入剪贴板；
- `open-wt` / `custom-cmd`：在目录打开 Windows Terminal 或运行用户自定义命令行模板（`{path}`、`{dir}`、`{name}`、`{ext}`）。

---

## 5. 分阶段开发与验收计划（Phased Execution）

每个 Phase 必须独立通过 `python build.py`（`/langversion:5` 零错误零警告）和 `python tests/run.py`（私有桌面 + 私有剪贴板 + 沙箱注册表隔离验收）。

### Phase 1：工程底座、事务存储与极速 Runner
- 建立 `build.py`（含 `Theme.xaml` 同源 `AppMark` 图标生成与原子替换）、`app.manifest`、`.editorconfig`、`Look.cs`、`Theme.xaml`、`ModalDialog.cs`、`App.cs`。
- 实现 `RegistryGateway`（支持真实 `HKCU`/`HKLM` 与测试沙箱前缀隔离）、`TransactionStore`（原子落盘、写前快照、写后核对、精准回滚、用户 SID `Mutex`）。
- 实现 `ActionRunner`（`--run` 无窗口快速通道、STA 剪贴板重试写入、Named Pipe 50ms 多选聚合、全部内置动作）与 `LegacyMigration`（识别旧版 `CopyPathNoQuotes`）。
- **门禁**：`tests/run.py` 跑通 `TransactionChecks`、`RunnerChecks`（在私有剪贴板上验证单选与多选无引号路径/正斜杠/文件名/SHA256 复制）。

### Phase 2：注册表扫描引擎、无损清理与 Win11 经典菜单管理
- 实现 `RegistryScanner`（5 大经典场景 + `SHLoadIndirectString` 解析 + `ClsidResolver` / DLL 厂商识别）。
- 实现 `OverrideEngine`（`LegacyDisable` 隐藏、`Extended` Shift 收纳、`MUIVerb` 助记键修改、`Shell Extensions\Blocked` COM 屏蔽、`ClassicMenuService` 经典菜单开关 + `SHChangeNotify` 温和刷新）。
- 实现主窗口外壳 `MainWindow.cs`、左导航 `SidebarView.cs`、菜单清理视图 `CleanerView.cs` 与联动右侧详情栏 `DetailPane.cs`（严格遵守局部增量刷新，不重建整表、不丢滚动位置）。
- **门禁**：`ScannerChecks` + `OverrideChecks`（在沙箱注册表下完整验证 HKCU 覆写、Shift 收纳、Blocked 屏蔽、经典菜单开关与一键撤销）+ 成品 `.exe` 私有桌面启动退出烟雾测试。

### Phase 3：离屏探针（`--probe`）与 A–Z 快捷键工作台 + 动作库 UI
- 实现 `MenuProbe`（`--probe` 模式，通过 `IShellFolder` + `IContextMenu::QueryContextMenu` 离屏抓取真实菜单项与助记键，主进程带 3 秒超时与崩溃降级兜底）。
- 实现 `MnemonicParser`、`HotkeyMatrixBuilder`、`ConflictResolver`（对齐离屏真实项与注册表源码，输出 A–Z 26 键状态：空闲 / 独占直达 / 冲突）。
- 实现 `HotkeyStudioView.cs`（含自定义 `KeyboardMatrixControl.cs` A–Z 键位矩阵、点击撞键一键隐藏/改键/Shift 收纳/屏蔽 COM）与 `ActionsView.cs`（内置动作库勾选绑键 + 自定义命令编辑器 + 旧版迁移包平滑导入）。
- **门禁**：`HotkeyChecks` + `ProbeChecks`（在私有桌面验证对真实临时文件/文件夹的离屏探测、冲突检测与一键消冲突闭环）。

### Phase 4：快照防复活巡检、跨机导出与视觉精修验收
- 实现 `SnapshotGuard`（保存菜单基线快照、比对新增陌生项并一键批量屏蔽）、`HistoryView.cs`（事务历史与一键单步/全量撤销）、`ProfileExporter`（导出/导入 JSON 配置迁移包）。
- 实现 `--preview <dir>` 预览模式，生成 6 张高保真核心场景截图（浅色清理页、深色清理页、A–Z 快捷键台与冲突解决、动作库页、快照巡检页、操作历史与弹窗），由 `tests/run.py --visual-review` 自动校验尺寸与完整性。
- 完成 `README.md` 与文档收尾。
- **门禁**：全量 `build.py` + `tests/run.py` + `tests/run.py --visual-review` 全绿，指挥官逐张目检 PNG 截图并修补视觉/交互瑕疵。
