using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;

namespace InGameModManager
{
    /// <summary>表示 Mods 根目录下单个可开关的 Mod 文件夹包。</summary>
    public sealed class ModPackageItem
    {
        public string FolderName { get; set; } = string.Empty;
        public string BaseFolderName { get; set; } = string.Empty;
        public string FullPath { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string SubTitle { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public int SubModCount { get; set; }

        public HashSet<string> ProvidedIds { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> RequiredDependencyIds { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool IsEnabledOnDisk { get; set; }
        public bool DesiredEnabled { get; set; }

        public bool IsProtected { get; set; }
        public bool IsSystemMod { get; set; }
        public bool IsFramework { get; set; }

        public bool HasPendingChange => !IsProtected && DesiredEnabled != IsEnabledOnDisk;
    }

    /// <summary>负责扫描 Mods 目录、解析清单、映射中文友好名称及依赖检查。</summary>
    public static class ModCatalog
    {
        private sealed class KnownModMeta
        {
            public string Name { get; }
            public string Description { get; }

            public KnownModMeta(string name, string description)
            {
                Name = name;
                Description = description;
            }
        }

        private static readonly Dictionary<string, KnownModMeta> BuiltInMeta =
            new Dictionary<string, KnownModMeta>(StringComparer.OrdinalIgnoreCase)
            {
                ["Pathoschild.ContentPatcher"] = new KnownModMeta(
                    "Content Patcher（内容前置框架）",
                    "几乎所有外观、立绘、地图与剧情包都依赖它动态替换游戏资源。"
                ),
                ["spacechase0.SpaceCore"] = new KnownModMeta(
                    "SpaceCore（核心前置框架）",
                    "许多大型扩展与功能模组必需的底层核心框架。"
                ),
                ["spacechase0.GenericModConfigMenu"] = new KnownModMeta(
                    "通用 Mod 配置菜单（GMCM）",
                    "在游戏主界面或设置底部提供图形化的各 Mod 参数调整面板。"
                ),
                ["Annosz.UiInfoSuite2"] = new KnownModMeta(
                    "UI2 信息面板",
                    "显示每日运势、经验条、作物成熟时间、NPC 地图位置与动物提醒等。"
                ),
                ["barteke22.FishingInfoOverlays"] = new KnownModMeta(
                    "钓鱼覆盖信息",
                    "手持鱼竿/蟹笼时实时显示当前水域可钓鱼种、概率及小游戏鱼类图标。"
                ),
                ["Pathoschild.LookupAnything"] = new KnownModMeta(
                    "查找一切（F1 百科）",
                    "鼠标悬停在任意物品、NPC、作物或建筑上按 F1 即可查询详细信息与喜好。"
                ),
                ["Pathoschild.ChestsAnywhere"] = new KnownModMeta(
                    "宝箱随处可见",
                    "在任意地点按 B 打开全球箱子界面，支持分类管理、重命名与远程存取。"
                ),
                ["Platonymous.Portraiture"] = new KnownModMeta(
                    "Portraiture（高清立绘切换器）",
                    "对话时按 P 键可在多套立绘包之间无缝切换。"
                ),
                ["Frank.InGameModManager"] = new KnownModMeta(
                    "Mod 开关管理器（本 Mod）",
                    "提供游戏内按 F8 打开全 Mod 开关管理面板、依赖检查及退出自动应用。"
                ),
                ["SMAPI.ConsoleCommands"] = new KnownModMeta(
                    "SMAPI 控制台命令（系统）",
                    "SMAPI 内置控制台调试命令支持。"
                ),
                ["SMAPI.SaveBackup"] = new KnownModMeta(
                    "SMAPI 自动存档备份（系统）",
                    "SMAPI 内置每日首次启动自动备份全部存档到 save-backups 目录。"
                )
            };

        private static readonly HashSet<string> SystemIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SMAPI.ConsoleCommands",
            "SMAPI.SaveBackup"
        };

        private static readonly HashSet<string> FrameworkIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Pathoschild.ContentPatcher",
            "spacechase0.SpaceCore",
            "spacechase0.GenericModConfigMenu"
        };

        /// <summary>扫描 Mods 根目录并返回排序后的 Mod 包列表。</summary>
        public static List<ModPackageItem> ScanMods(string modsDir, string selfModDir, IMonitor monitor)
        {
            var result = new List<ModPackageItem>();
            if (string.IsNullOrWhiteSpace(modsDir) || !Directory.Exists(modsDir))
                return result;

            Dictionary<string, string> customNames = LoadCustomNames(selfModDir, monitor);

            foreach (string dir in Directory.GetDirectories(modsDir))
            {
                string folderName = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(folderName))
                    continue;

                // 忽略临时或特殊非 Mod 目录（仅以点开头的如果是 Mod 目录则仍需扫描其内部 manifest.json）
                List<string> manifestFiles = FindManifestFiles(dir, maxDepth: 3);
                if (manifestFiles.Count == 0)
                    continue;

                var item = new ModPackageItem
                {
                    FolderName = folderName,
                    BaseFolderName = folderName.TrimStart('.'),
                    FullPath = dir,
                    IsEnabledOnDisk = !folderName.StartsWith(".", StringComparison.Ordinal),
                    SubModCount = manifestFiles.Count
                };
                item.DesiredEnabled = item.IsEnabledOnDisk;

                string primaryName = item.BaseFolderName;
                string primaryVersion = "";
                string primaryAuthor = "";
                string primaryDescription = "";
                string primaryId = "";

                foreach (string mf in manifestFiles)
                {
                    try
                    {
                        string raw = File.ReadAllText(mf);
                        JObject obj = JObject.Parse(raw);

                        string uid = obj["UniqueID"]?.ToString() ?? obj["UniqueId"]?.ToString() ?? string.Empty;
                        string name = obj["Name"]?.ToString() ?? string.Empty;
                        string ver = obj["Version"]?.ToString() ?? string.Empty;
                        string author = obj["Author"]?.ToString() ?? string.Empty;
                        string desc = obj["Description"]?.ToString() ?? string.Empty;

                        if (!string.IsNullOrWhiteSpace(uid))
                            item.ProvidedIds.Add(uid);

                        // 选一个主代表信息（优先有内置中文映射的或顶层的）
                        bool preferThis = string.IsNullOrEmpty(primaryId)
                            || (!BuiltInMeta.ContainsKey(primaryId) && BuiltInMeta.ContainsKey(uid))
                            || (string.Equals(Path.GetDirectoryName(mf), dir, StringComparison.OrdinalIgnoreCase) && !BuiltInMeta.ContainsKey(primaryId));

                        if (preferThis)
                        {
                            primaryId = uid;
                            if (!string.IsNullOrWhiteSpace(name)) primaryName = name;
                            if (!string.IsNullOrWhiteSpace(ver)) primaryVersion = ver;
                            if (!string.IsNullOrWhiteSpace(author)) primaryAuthor = author;
                            if (!string.IsNullOrWhiteSpace(desc)) primaryDescription = desc;
                        }

                        // 收集 ContentPackFor 前置
                        if (obj["ContentPackFor"] is JObject cpf)
                        {
                            string cpId = cpf["UniqueID"]?.ToString() ?? cpf["UniqueId"]?.ToString();
                            if (!string.IsNullOrWhiteSpace(cpId))
                                item.RequiredDependencyIds.Add(cpId);
                        }

                        // 收集强依赖 Dependencies
                        if (obj["Dependencies"] is JArray deps)
                        {
                            foreach (JToken depToken in deps)
                            {
                                if (depToken is not JObject depObj)
                                    continue;

                                bool isRequired = depObj["IsRequired"] == null || depObj["IsRequired"]!.Value<bool>();
                                if (!isRequired)
                                    continue;

                                string depId = depObj["UniqueID"]?.ToString() ?? depObj["UniqueId"]?.ToString();
                                if (!string.IsNullOrWhiteSpace(depId))
                                    item.RequiredDependencyIds.Add(depId);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        monitor.Log($"解析清单失败，已跳过 {mf}: {ex.Message}", LogLevel.Warn);
                    }
                }

                // 剔除同一个顶层文件夹内部的自依赖（例如多子模块整合包内部依赖）
                item.RequiredDependencyIds.ExceptWith(item.ProvidedIds);

                item.Version = primaryVersion;
                item.Author = primaryAuthor;
                item.IsProtected = item.ProvidedIds.Contains("Frank.InGameModManager");
                item.IsSystemMod = item.ProvidedIds.Any(id => SystemIds.Contains(id));
                item.IsFramework = item.ProvidedIds.Any(id => FrameworkIds.Contains(id));

                // 应用中文友好名称和简介
                string mappedName = null;
                string mappedDesc = null;

                foreach (string id in item.ProvidedIds)
                {
                    if (customNames.TryGetValue(id, out string cn))
                    {
                        mappedName = cn;
                        break;
                    }
                }
                if (mappedName == null && customNames.TryGetValue(item.BaseFolderName, out string folderCn))
                    mappedName = folderCn;

                foreach (string id in item.ProvidedIds)
                {
                    if (BuiltInMeta.TryGetValue(id, out KnownModMeta meta))
                    {
                        mappedName ??= meta.Name;
                        mappedDesc ??= meta.Description;
                        break;
                    }
                }

                item.DisplayName = mappedName ?? primaryName;
                item.Description = mappedDesc ?? primaryDescription;

                string verPart = string.IsNullOrWhiteSpace(item.Version) ? "" : $" v{item.Version}";
                string subPart = item.SubModCount > 1 ? $" · {item.SubModCount} 个子模块" : "";
                item.SubTitle = $"{item.BaseFolderName}{verPart}{subPart}";

                result.Add(item);
            }

            // 排序：保护/框架优先？按实用排序：普通 Mod 在前，前置框架和系统在后，各自按中文显示名排序
            return result
                .OrderBy(m => m.IsProtected ? 2 : (m.IsSystemMod ? 3 : (m.IsFramework ? 1 : 0)))
                .ThenBy(m => m.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static Dictionary<string, string> LoadCustomNames(string selfModDir, IMonitor monitor)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(selfModDir))
                return dict;

            string path = Path.Combine(selfModDir, "mod_names_zh.json");
            if (!File.Exists(path))
                return dict;

            try
            {
                JObject obj = JObject.Parse(File.ReadAllText(path));
                foreach (JProperty prop in obj.Properties())
                {
                    string val = prop.Value?.ToString();
                    if (!string.IsNullOrWhiteSpace(val))
                        dict[prop.Name] = val;
                }
            }
            catch (Exception ex)
            {
                monitor.Log($"读取 mod_names_zh.json 失败: {ex.Message}", LogLevel.Warn);
            }

            return dict;
        }

        private static List<string> FindManifestFiles(string rootDir, int maxDepth)
        {
            var files = new List<string>();
            CollectManifestsRecursive(rootDir, 0, maxDepth, files);
            return files;
        }

        private static void CollectManifestsRecursive(string dir, int depth, int maxDepth, List<string> files)
        {
            string manifestPath = Path.Combine(dir, "manifest.json");
            if (File.Exists(manifestPath))
            {
                files.Add(manifestPath);
                return;
            }

            if (depth >= maxDepth)
                return;

            foreach (string sub in Directory.GetDirectories(dir))
            {
                string subName = Path.GetFileName(sub);
                if (string.IsNullOrEmpty(subName) || subName.StartsWith(".", StringComparison.Ordinal))
                    continue;
                CollectManifestsRecursive(sub, depth + 1, maxDepth, files);
            }
        }

        /// <summary>获取当前设置为启用、但强依赖前置未被启用的缺失前置名称列表。</summary>
        public static List<string> GetMissingDependencies(ModPackageItem item, IReadOnlyList<ModPackageItem> allItems)
        {
            var missing = new List<string>();
            if (!item.DesiredEnabled || item.RequiredDependencyIds.Count == 0)
                return missing;

            var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModPackageItem other in allItems)
            {
                if (other.DesiredEnabled)
                    activeIds.UnionWith(other.ProvidedIds);
            }

            foreach (string reqId in item.RequiredDependencyIds)
            {
                if (activeIds.Contains(reqId))
                    continue;

                ModPackageItem provider = allItems.FirstOrDefault(m => m.ProvidedIds.Contains(reqId));
                if (provider != null)
                    missing.Add(provider.DisplayName);
                else if (BuiltInMeta.TryGetValue(reqId, out KnownModMeta meta))
                    missing.Add(meta.Name);
                else
                    missing.Add(reqId);
            }

            return missing.Distinct().ToList();
        }

        /// <summary>获取当前仍处于启用状态、但强依赖此 Mod 的其他 Mod 名称列表（当此项被取消勾选时给出警告）。</summary>
        public static List<string> GetAffectedDependents(ModPackageItem item, IReadOnlyList<ModPackageItem> allItems)
        {
            var dependents = new List<string>();
            if (item.DesiredEnabled || item.ProvidedIds.Count == 0)
                return dependents;

            foreach (ModPackageItem other in allItems)
            {
                if (other == item || !other.DesiredEnabled)
                    continue;

                if (other.RequiredDependencyIds.Any(req => item.ProvidedIds.Contains(req)))
                    dependents.Add(other.DisplayName);
            }

            return dependents;
        }

        /// <summary>当用户启用某个 Mod 时，自动联动启用其当前已安装但处于禁用状态的强依赖前置，返回被自动启用的前置名。</summary>
        public static List<string> EnableDependenciesRecursively(ModPackageItem target, IReadOnlyList<ModPackageItem> allItems)
        {
            var autoEnabled = new List<string>();
            var visited = new HashSet<ModPackageItem> { target };
            var queue = new Queue<ModPackageItem>();
            queue.Enqueue(target);

            while (queue.Count > 0)
            {
                ModPackageItem current = queue.Dequeue();
                foreach (string reqId in current.RequiredDependencyIds)
                {
                    ModPackageItem provider = allItems.FirstOrDefault(m => m.ProvidedIds.Contains(reqId));
                    if (provider == null || !visited.Add(provider))
                        continue;

                    if (!provider.DesiredEnabled)
                    {
                        provider.DesiredEnabled = true;
                        autoEnabled.Add(provider.DisplayName);
                    }
                    queue.Enqueue(provider);
                }
            }

            return autoEnabled;
        }
    }
}
