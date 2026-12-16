# Stardew In-Game Mod Manager

> 星露谷物语（Stardew Valley 1.6+ / SMAPI 4.0+）游戏内 Mod 开关管理器  
> An in-game SMAPI mod toggle manager for Stardew Valley 1.6+ with dependency guards and post-exit auto-apply.

## 功能特性

- **游戏内可视化开关面板**：在标题界面或存档中按下快捷键（默认 `F8`，可在配置或 GMCM 中修改，如改为 `F5` 等）打开管理器，按分组浏览所有已安装的顶层 Mod 文件夹。
- **SMAPI 标准 `.` 前缀无损启停**：通过给 `Mods/` 下的顶层 Mod 文件夹添加或移除英文句点前缀（`.ModFolder` ↔ `ModFolder`）实现启用/禁用，不删除文件、不改动各自 Mod 的配置与存档数据。
- **依赖关系防呆保护**：
  - 启用某个 Mod 时，若其必需前置（`Dependencies` / `ContentPackFor`）处于禁用状态，自动连带勾选启用。
  - 禁用或停用某个前置框架时，发出警告提示受影响的下游 Mod，避免重启报错。
- **退出自动应用 & 一键保存重启**：由于 SMAPI 运行期间会锁定已加载的 DLL 与资源，界面内修改的开关会写入待处理队列；点击“应用并关闭游戏”或正常退出游戏后，后台脚本 `apply_toggles.ps1` 会等待游戏进程退出并自动完成文件夹重命名，支持可选的一键重启游戏。
- **GMCM 集成**：已安装 Generic Mod Config Menu 时，可在游戏设置底部直接修改菜单快捷键。
- **可选本地中文别名映射（`mod_names_zh.json`）**：可在 Mod 目录放置一份本地 `mod_names_zh.json`（已被 `.gitignore` 忽略）覆盖任意 Mod 的显示名称：
  ```json
  {
    "Author.SomeModUniqueID": "自定义中文名称"
  }
  ```

## 运行环境要求

- **游戏版本**：Stardew Valley `1.6.0+`
- **Mod 加载器**：SMAPI `4.0.0+`
- **操作系统**：Windows（退出后台应用脚本 `apply_toggles.ps1` 基于 Windows PowerShell 执行）

## 安装使用

### 方式一：从源码构建并自动部署

1. 确保本机已安装 **Stardew Valley + SMAPI**，以及 **Visual Studio 2022 / Build Tools**（含 Roslyn 编译器 `csc.exe`，无需额外安装独立 .NET SDK，构建脚本会直接引用游戏目录内的 .NET 6 与 SMAPI 运行时程序集）。
2. 在项目根目录执行 PowerShell 脚本：
   ```powershell
   .\build.ps1
   ```
   `build.ps1` 会自动从 Steam 注册表与 `libraryfolders.vdf` 探测游戏目录，并通过 `vswhere.exe` 定位 `csc.exe`，编译产出 `bin\InGameModManager.dll` 并部署到 `<Stardew Valley>\Mods\InGameModManager\`（不会覆盖已有的 `config.json` 或 `mod_names_zh.json`）。
3. 如需手动指定路径或仅编译不部署：
   ```powershell
   .\build.ps1 -GameDir "X:\Path\To\Stardew Valley" -CscPath "X:\Path\To\csc.exe"
   .\build.ps1 -NoDeploy
   ```

### 方式二：手动安装已编译文件

将以下文件放入 `<Stardew Valley>\Mods\InGameModManager\`：
- `InGameModManager.dll`
- `manifest.json`
- `apply_toggles.ps1`

## 目录说明

- `ModEntry.cs`：SMAPI 入口、快捷键监听、GMCM 注册与退出钩子
- `ModManagerMenu.cs`：全屏分页开关 UI、筛选/批量操作、待生效提示与重启按钮
- `ModCatalog.cs`：扫描 `Mods/` 顶层目录、解析多子模块包、依赖分析与可选中文名加载
- `PendingApplyManager.cs`：管理 `pending_toggles.json` 队列并拉起后台应用脚本
- `apply_toggles.ps1`：等待游戏退出后执行文件夹 `.` 前缀重命名并按需重启 SMAPI
- `ModConfig.cs` / `IGenericModConfigMenuApi.cs`：配置项与 GMCM 接口定义
- `build.ps1`：跨机器自适应编译与部署脚本

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
