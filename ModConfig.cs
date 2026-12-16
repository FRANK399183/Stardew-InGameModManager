using StardewModdingAPI.Utilities;

namespace InGameModManager
{
    /// <summary>Mod 配置项（支持通过通用 Mod 配置菜单 GMCM 修改）。</summary>
    public sealed class ModConfig
    {
        /// <summary>打开/关闭游戏内 Mod 开关管理面板的快捷键。</summary>
        public KeybindList ToggleMenuKey { get; set; } = KeybindList.Parse("F8");

        /// <summary>点击“保存并重启”时是否优先通过 Steam 协议启动以保留 Steam 成就与云存档。</summary>
        public bool RelaunchViaSteam { get; set; } = true;

        /// <summary>是否在列表中显示 SMAPI 自带系统 Mod 与管理器自身。</summary>
        public bool ShowSystemMods { get; set; } = false;
    }
}
