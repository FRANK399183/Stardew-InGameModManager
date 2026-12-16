using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;

namespace InGameModManager
{
    /// <summary>负责保存待生效开关清单并在游戏退出后由单个后台守护进程安全重命名文件夹。</summary>
    public static class PendingApplyManager
    {
        private static Process _watcherProcess;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private sealed class ToggleOperation
        {
            [JsonProperty("from")]
            public string From { get; set; } = string.Empty;

            [JsonProperty("to")]
            public string To { get; set; } = string.Empty;

            [JsonProperty("displayName")]
            public string DisplayName { get; set; } = string.Empty;

            [JsonProperty("enable")]
            public bool Enable { get; set; }
        }

        private sealed class PendingPayload
        {
            [JsonProperty("smapiPid")]
            public int SmapiPid { get; set; }

            [JsonProperty("modsDir")]
            public string ModsDir { get; set; } = string.Empty;

            [JsonProperty("gameDir")]
            public string GameDir { get; set; } = string.Empty;

            [JsonProperty("smapiExe")]
            public string SmapiExe { get; set; } = string.Empty;

            [JsonProperty("relaunch")]
            public bool Relaunch { get; set; }

            [JsonProperty("relaunchViaSteam")]
            public bool RelaunchViaSteam { get; set; }

            [JsonProperty("operations")]
            public List<ToggleOperation> Operations { get; set; } = new List<ToggleOperation>();
        }

        public static string GetPendingFilePath(string selfModDir) => Path.Combine(selfModDir, "pending_toggles.json");

        /// <summary>如果当前会话此前已经安排了待生效切换，恢复列表中的勾选状态。</summary>
        public static int RestorePendingState(string selfModDir, IReadOnlyList<ModPackageItem> items, IMonitor monitor)
        {
            string pendingPath = GetPendingFilePath(selfModDir);
            if (!File.Exists(pendingPath))
                return 0;

            try
            {
                JObject root = JObject.Parse(File.ReadAllText(pendingPath, Encoding.UTF8));
                int pid = root["smapiPid"]?.Value<int>() ?? 0;
                int currentPid = Process.GetCurrentProcess().Id;

                // 若是旧进程遗留的未清理文件，直接忽略并删除
                if (pid != currentPid)
                {
                    File.Delete(pendingPath);
                    return 0;
                }

                if (root["operations"] is not JArray ops)
                    return 0;

                int restored = 0;
                foreach (JToken token in ops)
                {
                    string from = token["from"]?.ToString();
                    bool? enable = token["enable"]?.Value<bool>();
                    if (string.IsNullOrWhiteSpace(from) || enable == null)
                        continue;

                    ModPackageItem match = items.FirstOrDefault(m =>
                        !m.IsProtected &&
                        string.Equals(m.FolderName, from, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        match.DesiredEnabled = enable.Value;
                        restored++;
                    }
                }
                return restored;
            }
            catch (Exception ex)
            {
                monitor.Log($"读取待生效记录失败: {ex.Message}", LogLevel.Warn);
                return 0;
            }
        }

        /// <summary>写入最新变更并按需拉起唯一后台等待进程。</summary>
        public static bool ScheduleApply(
            string selfModDir,
            string modsDir,
            IReadOnlyList<ModPackageItem> items,
            bool relaunch,
            bool relaunchViaSteam,
            IMonitor monitor,
            out int changeCount,
            out string errorMessage)
        {
            errorMessage = null;
            var operations = new List<ToggleOperation>();

            foreach (ModPackageItem item in items)
            {
                if (!item.HasPendingChange)
                    continue;

                string targetName = item.DesiredEnabled ? item.BaseFolderName : "." + item.BaseFolderName;
                if (string.Equals(item.FolderName, targetName, StringComparison.Ordinal))
                    continue;

                operations.Add(new ToggleOperation
                {
                    From = item.FolderName,
                    To = targetName,
                    DisplayName = item.DisplayName,
                    Enable = item.DesiredEnabled
                });
            }

            changeCount = operations.Count;
            string gameDir = Directory.GetParent(modsDir)?.FullName ?? modsDir;
            string smapiExe = Path.Combine(gameDir, "StardewModdingAPI.exe");

            var payload = new PendingPayload
            {
                SmapiPid = Process.GetCurrentProcess().Id,
                ModsDir = modsDir,
                GameDir = gameDir,
                SmapiExe = smapiExe,
                Relaunch = relaunch,
                RelaunchViaSteam = relaunchViaSteam,
                Operations = operations
            };

            string pendingPath = GetPendingFilePath(selfModDir);
            string json = JsonConvert.SerializeObject(payload, Formatting.Indented);
            File.WriteAllText(pendingPath, json, Utf8NoBom);

            // 若既无待变更也没有要求重启，且尚未启动后台进程，无需拉起守护脚本
            if (operations.Count == 0 && !relaunch)
                return true;

            try
            {
                if (_watcherProcess == null || _watcherProcess.HasExited)
                {
                    string scriptPath = Path.Combine(selfModDir, "apply_toggles.ps1");
                    if (!File.Exists(scriptPath))
                    {
                        errorMessage = "未找到后台执行脚本 apply_toggles.ps1";
                        return false;
                    }

                    string psExe = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.System),
                        "WindowsPowerShell", "v1.0", "powershell.exe");
                    if (!File.Exists(psExe))
                        psExe = "powershell.exe";

                    var psi = new ProcessStartInfo
                    {
                        FileName = psExe,
                        Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" -PendingFile \"{pendingPath}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = selfModDir
                    };
                    _watcherProcess = Process.Start(psi);
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                monitor.Log($"启动后台开关应用进程失败: {ex}", LogLevel.Error);
                return false;
            }
        }
    }
}
