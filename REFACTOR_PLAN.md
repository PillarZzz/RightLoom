# 右枢 · RightLoom 2.0 — 架构与视觉交互重构方案（REFACTOR_PLAN.md）

> **复盘触发原因**：在真实 Windows 11 宿主机（含 Copilot、百度网盘、腾讯 ima、Bandizip、福昕 PDF、ASUS GlideX、PowerToys、PyCharm、Tailscale 等真实环境）实测 v1 后，暴露了四大核心产品问题，因此按 `DEVELOPMENT_STANDARDS.md` 第 6.1 节开展深度重构。

---

## 1. v1 实测暴露的四大核心问题

1. **展示内容“看不懂、与真实右键对不上”**：v1 主页把注册表里的 `0HVContext`、`AABdzCtx`、`EPP`、`CirrusShellEx`、`YunShellExt`、`{A5AF131F-...}`、`WorkFolders` 等底层键名直接倒给用户，而用户真实右键看到的是「上传至ima知识库」「上传到百度网盘」「添加到压缩文件 (Bandizip)」。
2. **漏掉 Win11 现代包扩展（`IExplorerCommand`）**：即使切换到经典右键菜单，Win11 仍会注入「询问 Copilot」「使用 ASUS GlideX 傳送」「在福昕高级PDF编辑器中转换成PDF」「使用 PixPin 贴图」「Unlock with File Locksmith」等 Packaged COM 扩展（其 `verb` 即 `{CLSID}`），v1 未识别也未纳入一键屏蔽。
3. **未体现“不同文件类型右键菜单不同”**：右键 `.txt`、`.png`、`.zip`、`.pdf`、文件夹弹出的菜单项和撞键完全不同（如 `.png` 多出「向右旋转(T)」与「剪切(T)」撞键，`.zip` 多出「全部解压缩(T)」「自动解压(S)」撞键），且不支持拖入任意文件实时解剖。
4. **UI 呈“方框套方框”的模板后台感**：灰绿沉闷配色 + 左侧导航/顶栏/列表/右侧满屏 1px 线框 + 清理与快捷键割裂成两页 + 用生硬文字按钮替代滑动开关。
5. **用户新增核心诉求**：把“程序员视角的底层注册表无用残留垃圾”收敛为一个**安全、可逆、透明的「一键清理安全残留」功能**。

---

## 2. 右枢 2.0 核心设计升级

### 2.1 引擎升级（Stage R1）
1. **单 CLSID 独立人话归因（Per-CLSID Attribution）**：
   - 在 `--probe` 独立 STA 子进程中，既执行完整 `IShellFolder::GetUIObjectOf` + `QueryContextMenu` 抓取**带真实分隔线（`IsSeparator`）和真实顺序**的完整菜单；
   - 又对当前目标关联的非微软 `ContextMenuHandlers` CLSID 逐个隔离实例化（`CoCreateInstance` → `IShellExtInit::Initialize` → `QueryContextMenu`，单个异常/崩溃隔离不影响全局），记录每个 CLSID 产出的真实中文文案集合；
   - 从而将真实菜单中的第三方无 verb 项（如「上传至ima知识库」「使用ima解读」「上传到百度网盘」）100% 精准归因到其 CLSID 与真实软件名，并标出“同扩展共关联 N 项”。
2. **Win11 现代扩展（`IExplorerCommand` CLSID）全支持**：
   - 识别 `--probe` 返回的 `{GUID}` 形式 Verb 为 `Win11ModernExtension`；
   - 反查 `CLSID\{GUID}` 与 `PackagedCom\ClassIndex\{GUID}` 尽量解析厂商/应用包名；
   - 支持直接通过 `HKCU\Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked` 免 UAC 一键屏蔽并纳入 `TransactionStore` 事务撤回！
3. **文件类型专属扫描 + 任意文件拖放解剖**：
   - 内置高频预设类型：`文本 .txt`、`图片 .png`、`压缩包 .zip`、`PDF .pdf`、`文件夹`、`目录空白`、`桌面`、`驱动器`；
   - 支持拖入或选择电脑中**任意真实文件/文件夹**；
   - 新增 `FileTypeScanner`：针对目标文件后缀 `.ext` 额外扫描 `HKCR\.ext` → `ProgID`、`SystemFileAssociations\.ext` 及 `PerceivedType` 下的 `shell` 与 `shellex\ContextMenuHandlers`，使后缀专属项（如「向右旋转」「设为桌面背景」「全部解压缩」）可与真实菜单精确对齐并支持隐藏/改键/移入 Shift。
4. **安全无用注册表垃圾一键清理（`SafeJunkCleaner.cs`）**：
   - **严格界定 3 类 100% 安全的死链/幽灵垃圾**：
     1. `OrphanedStaticCommand`：静态 `shell\<Verb>\command` 指向本地固定磁盘上**已不存在**的程序文件（排除系统目录/PATH 命令/`DelegateExecute`/`SubCommands`）；
     2. `BrokenComHandler`：`shellex\ContextMenuHandlers` 对应 CLSID 的 `InprocServer32` DLL **已不存在或损坏（非有效 PE）**；
     3. `DanglingClsidHandler`：`ContextMenuHandlers` 引用的 CLSID 在 `HKLM` 与 `HKCU`（含 `PackagedCom`）均彻底不存在。
   - **安全红线**：永不碰 `%WINDIR%\System32` / 微软受保护系统项；永不把健康但当前未触发的扩展（如 `WorkFolders`、`Sharing`、`FileSyncEx`）判为垃圾；清理前逐条明示失效路径原因；**单笔 `TransactionStore` 原子事务执行（HKCU 隐藏/屏蔽或备份移除），随时一键 100% 撤回！**

### 2.2 视觉美学与「所见即所得」交互重塑（Stage R2）
1. **彻底去“GPT 后台味”的 Studio 视觉体系**：
   - **Warm Studio Light（浅色）**：画布 `#F7F8FA`、侧栏 `#F1F3F6`、纯白悬浮菜单卡片 `#FFFFFF`、极细边 `#E5E7EB`、深炭墨字 `#111827`、次级灰 `#6B7280`、唯一主强调 Win11 靛蓝 `#2563EB`（淡选中 `#EFF6FF`）、独占翠绿 `#16A34A` / `#ECFDF5`、冲突珊瑚红 `#DC2626` / `#FEF2F2`、Shift 琥珀 `#D97706` / `#FFFBEB`。
   - **Pure Obsidian Dark（深色）**：纯净石墨 `#0F1115` / `#14171D` / `#1A1E26`、细边 `#2A303C`、文字 `#F3F4F6` / `#9CA3AF`、靛蓝 `#60A5FA` / `#1E293B`、翠绿 `#4ADE80` / `#142B20`、珊瑚红 `#F87171` / `#331B1E`、琥珀 `#FBBF24` / `#312614`（彻底去除旧版暗绿底色）。
   - **同源 `AppMark` 升级**：深石墨底 + 柔和白菜单线条 + 靛蓝/亮青高亮 `F` 立体键帽。
   - **去方框化控件**：
     - 左侧 4 项无边框导航（选中项淡底 + 左侧 `3px` 圆角强调色竖条）；
     - 真正的胶囊滑动开关 `ToggleSwitch`（36×20 圆角轨道 + 圆形滑钮）；
     - 实体键盘帽 `Keycap`（带顶部微亮与底部 `2px` 立体厚度）；
     - 顶部柔和槽式分段切换条 `SegmentedBar` + 拖拽目标区；
     - “重启资源管理器”不再常驻占顶栏，仅在修改需要重启生效时滑出一条轻量提示条。
2. **精简 4 页结构（清理与快捷键合二为一！）**：
   - **Page 1 · 右键工作台（`LiveWorkbenchView`）**：
     - 顶部文件类型分段条（`.txt` / `.png` / `.zip` / `.pdf` / `文件夹` / `空白处` / `驱动器` + `+ 拖入/选文件`），整窗支持文件拖放；
     - 左侧 **WYSIWYG 真实右键菜单画布**：一张悬浮感纯白/石墨菜单卡片，严格还原真实顺序与真实水平分隔线，每行显示真实中文名 + 厂商副标 + 立体键帽 `[F]` + 胶囊 `ToggleSwitch`（系统硬编码不可关项以极淡“内置”标记，不放假开关）；底部可折叠展开“已隐藏/已屏蔽项（一键拨回恢复）”；
     - 右侧 **联动检视与 A–Z 键位雷达**：上半区 26 枚实体键帽实时显示当前文件类型的独占/冲突/空闲状态（点击红键直达冲突项），下半区显示选中项的完整操作（点选空闲字母改键 / 移入 Shift / 屏蔽整组关联扩展并明示同步隐藏的条目列表 / 展开底层技术路径）。
   - **Page 2 · 快捷动作（`ActionsView`）**：6 个内置极客动作 + 自定义命令 + 旧版 `CopyPathNoQuotes` 一键迁移（全面换装新 Studio 视觉与 ToggleSwitch/Keycap）。
   - **Page 3 · 清理与巡检（`GuardView`）**：
     - 顶部核心卡片：**一键清理安全注册表残留**（展示死链 EXE / 缺失或损坏 DLL / 悬挂 CLSID 数量与明细，一键原子清理、一键撤回）；
     - 下半区：**快照防复活巡检**（基线对比新增陌生项与复活项，一键批量拦截）。
   - **Page 4 · 历史与迁移（`HistoryView`）**：操作事务审计、单步/全量撤销、跨机 JSON 导入导出。

---

## 3. 验收门禁
- 严格维持 `.NET Framework 4.8 + WPF`、`csc.exe /langversion:5 /warnaserror+` 0 错误 0 警告、单文件 `build/RightLoom.exe`、零 NuGet 依赖、零 `MessageBox.Show`、单文件尽量 ≤ 500 行。
- 全量隔离测试（含新增 `LiveMenuChecks`、`SafeJunkChecks`）100% 通过。
- 成品 `--preview` 生成全新 7 张 `1280×800` 截图，由指挥官逐张像素级审查确认彻底告别“GPT 后台味”。
