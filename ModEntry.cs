using System;
using System.IO;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;

namespace InGameModManager
{
    /// <summary>SMAPI 模组入口：负责配置加载、GMCM 注册、热键呼出面板与控制台指令。</summary>
    public sealed class ModEntry : Mod
    {
        private ModConfig _config = new ModConfig();
        private string _modsDir = string.Empty;

        public override void Entry(IModHelper helper)
        {
            _config = helper.ReadConfig<ModConfig>();
            _modsDir = Directory.GetParent(helper.DirectoryPath)?.FullName
                ?? Path.Combine(Constants.GamePath, "Mods");

            helper.Events.GameLoop.GameLaunched += OnGameLaunched;
            helper.Events.Input.ButtonPressed += OnButtonPressed;

            helper.ConsoleCommands.Add(
                "modmgr",
                "打开或列出当前游戏内 Mod 开关管理器状态。用法：modmgr [list]",
                OnConsoleCommand
            );
        }

        private void OnGameLaunched(object sender, GameLaunchedEventArgs e)
        {
            var gmcm = Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu");
            if (gmcm == null)
                return;

            gmcm.Register(
                mod: ModManifest,
                reset: () => _config = new ModConfig(),
                save: () => Helper.WriteConfig(_config)
            );

            gmcm.AddSectionTitle(
                mod: ModManifest,
                text: () => "Mod 开关管理器设置"
            );

            gmcm.AddParagraph(
                mod: ModManifest,
                text: () => "在游戏主界面或游玩时按快捷键（默认 F8）即可打开全中文 Mod 开关列表；" +
                            "因 Windows 会锁定已加载的 Mod 文件，保存的开关变更会在退出游戏时自动应用，或直接点“保存并重启”。"
            );

            gmcm.AddKeybindList(
                mod: ModManifest,
                getValue: () => _config.ToggleMenuKey,
                setValue: value => _config.ToggleMenuKey = value,
                name: () => "打开管理面板快捷键",
                tooltip: () => "在标题界面或游玩无弹窗时按下该快捷键打开/关闭 Mod 开关管理器。"
            );

            gmcm.AddBoolOption(
                mod: ModManifest,
                getValue: () => _config.RelaunchViaSteam,
                setValue: value => _config.RelaunchViaSteam = value,
                name: () => "通过 Steam 重启游戏",
                tooltip: () => "开启后“保存并重启”将拉起 Steam 启动游戏（保留成就与云存档）；关闭则直接启动 StardewModdingAPI.exe。"
            );

            gmcm.AddBoolOption(
                mod: ModManifest,
                getValue: () => _config.ShowSystemMods,
                setValue: value => _config.ShowSystemMods = value,
                name: () => "显示 SMAPI 系统模组",
                tooltip: () => "开启后会在列表中显示 ConsoleCommands、SaveBackup 以及本管理器自身。"
            );
        }

        private void OnButtonPressed(object sender, ButtonPressedEventArgs e)
        {
            if (Game1.keyboardDispatcher?.Subscriber != null)
                return;

            if (!_config.ToggleMenuKey.JustPressed())
                return;

            Helper.Input.SuppressActiveKeybinds(_config.ToggleMenuKey);

            // 若管理器窗口已经打开，则直接关闭
            if (Game1.activeClickableMenu is ModManagerMenu activeMgr)
            {
                activeMgr.CloseMenu();
                return;
            }
            if (Game1.activeClickableMenu is TitleMenu && TitleMenu.subMenu is ModManagerMenu titleMgr)
            {
                titleMgr.CloseMenu();
                return;
            }

            // 在标题主界面（无其他子菜单）呼出
            if (Game1.activeClickableMenu is TitleMenu && TitleMenu.subMenu == null)
            {
                Game1.playSound("bigSelect");
                TitleMenu.subMenu = new ModManagerMenu(_modsDir, Helper.DirectoryPath, _config, Monitor);
                return;
            }

            // 在游戏存档内（无其他阻挡弹窗）呼出
            if (Context.IsWorldReady && Game1.activeClickableMenu == null)
            {
                Game1.playSound("bigSelect");
                Game1.activeClickableMenu = new ModManagerMenu(_modsDir, Helper.DirectoryPath, _config, Monitor);
            }
        }

        private void OnConsoleCommand(string command, string[] args)
        {
            if (args.Length > 0 && string.Equals(args[0], "list", StringComparison.OrdinalIgnoreCase))
            {
                var items = ModCatalog.ScanMods(_modsDir, Helper.DirectoryPath, Monitor);
                Monitor.Log($"=== Mods 目录共扫描到 {items.Count} 个 Mod 包 ===", LogLevel.Info);
                foreach (ModPackageItem m in items)
                {
                    string state = m.IsEnabledOnDisk ? "启用" : "禁用";
                    Monitor.Log($"  [{state}] {m.DisplayName} ({m.FolderName})", LogLevel.Info);
                }
                return;
            }

            Monitor.Log($"按 {_config.ToggleMenuKey} 即可在游戏内打开 Mod 开关面板；输入 'modmgr list' 可在控制台查看列表。", LogLevel.Info);
        }
    }
}
