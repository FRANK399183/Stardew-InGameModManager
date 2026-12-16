using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace InGameModManager
{
    /// <summary>星露谷游戏内原生中文 Mod 开关管理菜单。</summary>
    public sealed class ModManagerMenu : IClickableMenu
    {
        private enum FilterMode
        {
            All,
            Enabled,
            Disabled,
            Pending
        }

        private const int RowHeight = 68;
        private const int RowSpacing = 6;
        private const int HeaderHeight = 122;
        private const int FooterHeight = 82;
        private const int OuterPad = 24;

        private readonly string _modsDir;
        private readonly string _selfModDir;
        private readonly ModConfig _config;
        private readonly IMonitor _monitor;
        private readonly List<ModPackageItem> _allItems;
        private List<ModPackageItem> _visibleItems = new List<ModPackageItem>();

        private FilterMode _filter = FilterMode.All;
        private int _scrollOffset;
        private int _maxVisibleRows = 5;
        private int _hoveredIndex = -1;
        private string _hoverText;

        private string _statusMessage = "提示：勾选开关后点右下角【退出时生效】或【保存并重启】即可生效。";
        private Color _statusColor = new Color(60, 42, 24);
        private bool _confirmRelaunch;

        private Rectangle _listBounds;
        private Rectangle _scrollUpBounds;
        private Rectangle _scrollDownBounds;
        private Rectangle _scrollTrackBounds;

        private readonly Dictionary<FilterMode, Rectangle> _filterButtons = new Dictionary<FilterMode, Rectangle>();
        private Rectangle _btnEnableAll;
        private Rectangle _btnFrameworkOnly;
        private Rectangle _btnResetPending;
        private Rectangle _btnApplyOnExit;
        private Rectangle _btnSaveAndRelaunch;

        public ModManagerMenu(string modsDir, string selfModDir, ModConfig config, IMonitor monitor)
        {
            _modsDir = modsDir;
            _selfModDir = selfModDir;
            _config = config;
            _monitor = monitor;

            _allItems = ModCatalog.ScanMods(modsDir, selfModDir, monitor);
            int restored = PendingApplyManager.RestorePendingState(selfModDir, _allItems, monitor);
            if (restored > 0)
            {
                _statusMessage = $"已恢复本局待生效的 {restored} 项变更（退出游戏后将自动应用）。";
                _statusColor = new Color(18, 108, 60);
            }

            RebuildVisibleList();
            RecalculateLayout();
        }

        private void RecalculateLayout()
        {
            int viewW = Game1.uiViewport.Width;
            int viewH = Game1.uiViewport.Height;

            width = Math.Max(660, Math.Min(940, viewW - 64));
            height = Math.Max(460, Math.Min(680, viewH - 64));
            xPositionOnScreen = (viewW - width) / 2;
            yPositionOnScreen = (viewH - height) / 2;

            initializeUpperRightCloseButton();
            upperRightCloseButton.bounds = new Rectangle(
                xPositionOnScreen + width - 36,
                yPositionOnScreen - 12,
                48,
                48
            );

            // 筛选按钮与快捷操作按钮（第 2 行工具栏）
            int barY = yPositionOnScreen + 72;
            int curX = xPositionOnScreen + OuterPad;
            _filterButtons.Clear();

            (FilterMode mode, string label)[] filters =
            {
                (FilterMode.All, "全部"),
                (FilterMode.Enabled, "已启用"),
                (FilterMode.Disabled, "已禁用"),
                (FilterMode.Pending, "待变更")
            };

            foreach (var (mode, label) in filters)
            {
                int btnW = (int)Game1.smallFont.MeasureString(label).X + 24;
                _filterButtons[mode] = new Rectangle(curX, barY, btnW, 38);
                curX += btnW + 8;
            }

            // 右侧快捷按钮
            int rightX = xPositionOnScreen + width - OuterPad;
            int wReset = (int)Game1.smallFont.MeasureString("撤销修改").X + 22;
            rightX -= wReset;
            _btnResetPending = new Rectangle(rightX, barY, wReset, 38);

            int wFramework = (int)Game1.smallFont.MeasureString("仅留前置").X + 22;
            rightX -= wFramework + 8;
            _btnFrameworkOnly = new Rectangle(rightX, barY, wFramework, 38);

            int wAll = (int)Game1.smallFont.MeasureString("全部启用").X + 22;
            rightX -= wAll + 8;
            _btnEnableAll = new Rectangle(rightX, barY, wAll, 38);

            // 列表区域
            int listTop = yPositionOnScreen + HeaderHeight;
            int listBottom = yPositionOnScreen + height - FooterHeight;
            int scrollBarSpace = 44;
            _listBounds = new Rectangle(
                xPositionOnScreen + OuterPad,
                listTop,
                width - OuterPad * 2 - scrollBarSpace,
                listBottom - listTop
            );

            _maxVisibleRows = Math.Max(1, _listBounds.Height / (RowHeight + RowSpacing));
            ClampScroll();

            int sbX = _listBounds.Right + 10;
            _scrollUpBounds = new Rectangle(sbX, listTop, 32, 32);
            _scrollDownBounds = new Rectangle(sbX, listBottom - 32, 32, 32);
            _scrollTrackBounds = new Rectangle(sbX + 8, listTop + 38, 16, Math.Max(20, listBottom - listTop - 76));

            // 底部按钮
            int footerY = yPositionOnScreen + height - FooterHeight + 16;
            string relaunchLabel = _confirmRelaunch ? "确认放弃今日并重启" : "保存并重启";
            int wRelaunch = Math.Max(154, (int)Game1.smallFont.MeasureString(relaunchLabel).X + 28);
            int wApply = 152;
            _btnSaveAndRelaunch = new Rectangle(xPositionOnScreen + width - OuterPad - wRelaunch, footerY, wRelaunch, 46);
            _btnApplyOnExit = new Rectangle(_btnSaveAndRelaunch.Left - 12 - wApply, footerY, wApply, 46);
        }

        private void RebuildVisibleList()
        {
            IEnumerable<ModPackageItem> query = _allItems;
            if (!_config.ShowSystemMods)
                query = query.Where(m => !m.IsSystemMod && !m.IsProtected);

            switch (_filter)
            {
                case FilterMode.Enabled:
                    query = query.Where(m => m.DesiredEnabled);
                    break;
                case FilterMode.Disabled:
                    query = query.Where(m => !m.DesiredEnabled);
                    break;
                case FilterMode.Pending:
                    query = query.Where(m => m.HasPendingChange);
                    break;
            }

            _visibleItems = query.ToList();
            ClampScroll();
        }

        private void ClampScroll()
        {
            int maxOffset = Math.Max(0, _visibleItems.Count - _maxVisibleRows);
            _scrollOffset = Math.Max(0, Math.Min(_scrollOffset, maxOffset));
        }

        public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
        {
            base.gameWindowSizeChanged(oldBounds, newBounds);
            RecalculateLayout();
        }

        public override void receiveScrollWheelAction(int direction)
        {
            if (_visibleItems.Count <= _maxVisibleRows)
                return;

            int prev = _scrollOffset;
            _scrollOffset += direction > 0 ? -1 : 1;
            ClampScroll();
            if (_scrollOffset != prev)
                Game1.playSound("shiny4");
        }

        public override void receiveKeyPress(Keys key)
        {
            if (key == Keys.Escape)
            {
                CloseMenu();
                return;
            }
            base.receiveKeyPress(key);
        }

        public override void performHoverAction(int x, int y)
        {
            base.performHoverAction(x, y);
            _hoveredIndex = -1;
            _hoverText = null;

            if (!_listBounds.Contains(x, y))
                return;

            for (int i = 0; i < _maxVisibleRows; i++)
            {
                int idx = _scrollOffset + i;
                if (idx >= _visibleItems.Count)
                    break;

                Rectangle rowRect = GetRowRect(i);
                if (rowRect.Contains(x, y))
                {
                    _hoveredIndex = idx;
                    _hoverText = BuildTooltip(_visibleItems[idx]);
                    break;
                }
            }
        }

        private Rectangle GetRowRect(int visibleIndex)
        {
            int y = _listBounds.Y + visibleIndex * (RowHeight + RowSpacing);
            return new Rectangle(_listBounds.X, y, _listBounds.Width, RowHeight);
        }

        public override void receiveLeftClick(int x, int y, bool playSound = true)
        {
            if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
            {
                CloseMenu();
                return;
            }

            // 点击非重启按钮时取消二次确认态
            if (!_btnSaveAndRelaunch.Contains(x, y) && _confirmRelaunch)
            {
                _confirmRelaunch = false;
                RecalculateLayout();
            }

            // 筛选按钮
            foreach (var kv in _filterButtons)
            {
                if (kv.Value.Contains(x, y))
                {
                    _filter = kv.Key;
                    _scrollOffset = 0;
                    RebuildVisibleList();
                    Game1.playSound("smallSelect");
                    return;
                }
            }

            // 快捷按钮
            if (_btnEnableAll.Contains(x, y))
            {
                foreach (ModPackageItem m in _allItems)
                {
                    if (!m.IsProtected)
                        m.DesiredEnabled = true;
                }
                RebuildVisibleList();
                SetStatus("已全部设为启用（记得点右下角应用）。", new Color(18, 108, 60));
                Game1.playSound("coin");
                return;
            }

            if (_btnFrameworkOnly.Contains(x, y))
            {
                foreach (ModPackageItem m in _allItems)
                {
                    if (m.IsProtected || m.IsSystemMod || m.IsFramework)
                        m.DesiredEnabled = true;
                    else
                        m.DesiredEnabled = false;
                }
                RebuildVisibleList();
                SetStatus("已设为“仅保留前置框架与系统 Mod”，其余全部关闭。", new Color(156, 86, 12));
                Game1.playSound("drumkit6");
                return;
            }

            if (_btnResetPending.Contains(x, y))
            {
                foreach (ModPackageItem m in _allItems)
                    m.DesiredEnabled = m.IsEnabledOnDisk;
                RebuildVisibleList();
                SetStatus("已撤销所有未应用的更改，恢复磁盘当前状态。", new Color(60, 42, 24));
                Game1.playSound("trashcan");
                return;
            }

            // 滚动条按钮
            if (_scrollUpBounds.Contains(x, y))
            {
                receiveScrollWheelAction(120);
                return;
            }
            if (_scrollDownBounds.Contains(x, y))
            {
                receiveScrollWheelAction(-120);
                return;
            }
            if (_scrollTrackBounds.Contains(x, y) && _visibleItems.Count > _maxVisibleRows)
            {
                float ratio = (float)(y - _scrollTrackBounds.Y) / Math.Max(1, _scrollTrackBounds.Height);
                int maxOff = _visibleItems.Count - _maxVisibleRows;
                _scrollOffset = Math.Max(0, Math.Min(maxOff, (int)Math.Round(ratio * maxOff)));
                Game1.playSound("shiny4");
                return;
            }

            // 列表行点击切换
            if (_listBounds.Contains(x, y))
            {
                for (int i = 0; i < _maxVisibleRows; i++)
                {
                    int idx = _scrollOffset + i;
                    if (idx >= _visibleItems.Count)
                        break;

                    if (GetRowRect(i).Contains(x, y))
                    {
                        ToggleItem(_visibleItems[idx]);
                        return;
                    }
                }
            }

            // 底部：退出时生效
            if (_btnApplyOnExit.Contains(x, y))
            {
                HandleApplyOnExit();
                return;
            }

            // 底部：保存并重启
            if (_btnSaveAndRelaunch.Contains(x, y))
            {
                HandleSaveAndRelaunch();
                return;
            }
        }

        private void ToggleItem(ModPackageItem item)
        {
            if (item.IsProtected)
            {
                SetStatus("管理器自身受保护，不能在游戏内关闭自己。", new Color(176, 42, 42));
                Game1.playSound("cancel");
                return;
            }

            item.DesiredEnabled = !item.DesiredEnabled;
            Game1.playSound("drumkit6");

            if (item.DesiredEnabled)
            {
                List<string> autoEnabled = ModCatalog.EnableDependenciesRecursively(item, _allItems);
                if (autoEnabled.Count > 0)
                    SetStatus($"已启用「{item.DisplayName}」，并自动联动启用前置：{string.Join("、", autoEnabled)}。", new Color(18, 108, 60));
                else
                    SetStatus($"已标记启用「{item.DisplayName}」，退出游戏后生效。", new Color(18, 108, 60));
            }
            else
            {
                List<string> affected = ModCatalog.GetAffectedDependents(item, _allItems);
                if (affected.Count > 0)
                    SetStatus($"警告：以下已启用 Mod 强依赖「{item.DisplayName}」：{string.Join("、", affected)}！", new Color(184, 52, 24));
                else
                    SetStatus($"已标记禁用「{item.DisplayName}」，退出游戏后生效。", new Color(156, 86, 12));
            }

            RebuildVisibleList();
        }

        private void HandleApplyOnExit()
        {
            bool ok = PendingApplyManager.ScheduleApply(
                _selfModDir,
                _modsDir,
                _allItems,
                relaunch: false,
                relaunchViaSteam: _config.RelaunchViaSteam,
                _monitor,
                out int changeCount,
                out string err
            );

            if (!ok)
            {
                SetStatus($"保存失败：{err}", new Color(176, 42, 42));
                Game1.playSound("cancel");
                return;
            }

            if (changeCount == 0)
            {
                SetStatus("当前没有需要更改的 Mod，已清空待生效队列。", new Color(60, 42, 24));
                Game1.playSound("bigDeSelect");
                return;
            }

            string msg = $"已安排 {changeCount} 项 Mod 开关变更，关闭游戏时将自动生效！";
            SetStatus(msg, new Color(18, 108, 60));
            Game1.playSound("questcomplete");

            if (Context.IsWorldReady)
                Game1.addHUDMessage(new HUDMessage(msg, HUDMessage.newQuest_type));
        }

        private void HandleSaveAndRelaunch()
        {
            // 若在存档游玩中，需要二次确认避免玩家误丢当天进度
            if (Context.IsWorldReady && !_confirmRelaunch)
            {
                _confirmRelaunch = true;
                RecalculateLayout();
                SetStatus("警告：当前在存档中，直接重启会丢失今天未睡觉的进度！再点一次确认重启，或改点“退出时生效”。", new Color(184, 34, 34));
                Game1.playSound("cancel");
                return;
            }

            bool ok = PendingApplyManager.ScheduleApply(
                _selfModDir,
                _modsDir,
                _allItems,
                relaunch: true,
                relaunchViaSteam: _config.RelaunchViaSteam,
                _monitor,
                out _,
                out string err
            );

            if (!ok)
            {
                _confirmRelaunch = false;
                RecalculateLayout();
                SetStatus($"启动重启脚本失败：{err}", new Color(176, 42, 42));
                Game1.playSound("cancel");
                return;
            }

            Game1.playSound("bigSelect");
            CloseMenu();
            Game1.quit = true;
        }

        private void SetStatus(string text, Color color)
        {
            _statusMessage = text;
            _statusColor = color;
        }

        public void CloseMenu()
        {
            Game1.playSound("bigDeSelect");
            if (Game1.activeClickableMenu is TitleMenu && TitleMenu.subMenu == this)
                TitleMenu.subMenu = null;
            else
                exitThisMenu(playSound: false);
        }

        public override void draw(SpriteBatch b)
        {
            // 半透明暗色遮罩
            b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.55f);

            // 主木框背景
            IClickableMenu.drawTextureBox(
                b,
                Game1.menuTexture,
                new Rectangle(0, 256, 60, 60),
                xPositionOnScreen,
                yPositionOnScreen,
                width,
                height,
                Color.White
            );

            // 标题与统计
            int totalManaged = _allItems.Count(m => _config.ShowSystemMods || (!m.IsSystemMod && !m.IsProtected));
            int enabledCount = _allItems.Count(m => (_config.ShowSystemMods || (!m.IsSystemMod && !m.IsProtected)) && m.DesiredEnabled);
            int pendingCount = _allItems.Count(m => m.HasPendingChange);

            string title = "Mod 开关管理器";
            Utility.drawTextWithShadow(b, title, Game1.dialogueFont, new Vector2(xPositionOnScreen + OuterPad, yPositionOnScreen + 20), new Color(60, 32, 16));

            string statsText = $"已启用 {enabledCount}/{totalManaged}";
            string pendingText = pendingCount > 0 ? $"待变更: {pendingCount} 项" : "无待变更";
            Vector2 statsSize = Game1.smallFont.MeasureString(statsText);
            Vector2 pendingSize = Game1.smallFont.MeasureString(pendingText);

            float badgeRight = xPositionOnScreen + width - 56;
            b.DrawString(Game1.smallFont, pendingText, new Vector2(badgeRight - pendingSize.X, yPositionOnScreen + 28), pendingCount > 0 ? new Color(184, 72, 12) : new Color(90, 90, 90));
            b.DrawString(Game1.smallFont, statsText, new Vector2(badgeRight - pendingSize.X - statsSize.X - 20, yPositionOnScreen + 28), new Color(24, 110, 56));

            // 筛选与快捷按钮
            DrawToolbar(b);

            // 列表背景底板
            b.Draw(Game1.staminaRect, new Rectangle(_listBounds.X - 4, _listBounds.Y - 4, _listBounds.Width + 8, _listBounds.Height + 8), new Color(216, 178, 130) * 0.45f);

            // 绘制列表行
            if (_visibleItems.Count == 0)
            {
                string emptyMsg = "当前筛选下没有匹配的 Mod。";
                Vector2 sz = Game1.dialogueFont.MeasureString(emptyMsg);
                b.DrawString(Game1.dialogueFont, emptyMsg, new Vector2(_listBounds.Center.X - sz.X / 2f, _listBounds.Center.Y - sz.Y / 2f), new Color(90, 60, 35));
            }
            else
            {
                for (int i = 0; i < _maxVisibleRows; i++)
                {
                    int idx = _scrollOffset + i;
                    if (idx >= _visibleItems.Count)
                        break;
                    DrawRow(b, _visibleItems[idx], GetRowRect(i), idx == _hoveredIndex);
                }
            }

            // 滚动条
            DrawScrollBar(b);

            // 底部提示栏与按钮
            DrawFooter(b);

            // 关闭按钮与光标
            upperRightCloseButton?.draw(b);
            drawMouse(b);

            if (!string.IsNullOrEmpty(_hoverText))
                IClickableMenu.drawHoverText(b, _hoverText, Game1.smallFont);
        }

        private void DrawToolbar(SpriteBatch b)
        {
            (FilterMode mode, string label)[] filters =
            {
                (FilterMode.All, "全部"),
                (FilterMode.Enabled, "已启用"),
                (FilterMode.Disabled, "已禁用"),
                (FilterMode.Pending, "待变更")
            };

            foreach (var (mode, label) in filters)
            {
                Rectangle rect = _filterButtons[mode];
                bool active = _filter == mode;
                DrawPillButton(b, rect, label, active ? new Color(255, 224, 150) : new Color(240, 210, 168), active ? new Color(70, 32, 8) : new Color(90, 58, 30), active);
            }

            DrawPillButton(b, _btnEnableAll, "全部启用", new Color(214, 240, 214), new Color(20, 96, 40), false);
            DrawPillButton(b, _btnFrameworkOnly, "仅留前置", new Color(235, 224, 198), new Color(104, 62, 16), false);
            DrawPillButton(b, _btnResetPending, "撤销修改", new Color(242, 214, 210), new Color(138, 36, 36), false);
        }

        private void DrawRow(SpriteBatch b, ModPackageItem item, Rectangle rect, bool hovered)
        {
            Color rowBg = hovered
                ? new Color(255, 245, 220)
                : (item.HasPendingChange ? new Color(255, 236, 200) : new Color(250, 234, 204));

            b.Draw(Game1.staminaRect, rect, rowBg * 0.94f);
            // 边框线条
            Color borderColor = hovered ? new Color(165, 102, 42) : new Color(195, 150, 100);
            b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Y, rect.Width, 2), borderColor);
            b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Bottom - 2, rect.Width, 2), borderColor);
            b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Y, 2, rect.Height), borderColor);
            b.Draw(Game1.staminaRect, new Rectangle(rect.Right - 2, rect.Y, 2, rect.Height), borderColor);

            // 左侧复选框（36x36）
            Rectangle checkSource = item.DesiredEnabled ? new Rectangle(236, 425, 9, 9) : new Rectangle(227, 425, 9, 9);
            Vector2 checkPos = new Vector2(rect.X + 14, rect.Y + (rect.Height - 36) / 2f);
            b.Draw(Game1.mouseCursors, checkPos, checkSource, item.IsProtected ? Color.Gray : Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.9f);

            // 右侧状态胶囊
            string badgeText;
            Color badgeBg;
            Color badgeFg;
            if (item.IsProtected)
            {
                badgeText = "受保护";
                badgeBg = new Color(190, 190, 190);
                badgeFg = new Color(70, 70, 70);
            }
            else if (item.HasPendingChange)
            {
                if (item.DesiredEnabled)
                {
                    badgeText = "待启用";
                    badgeBg = new Color(196, 232, 250);
                    badgeFg = new Color(14, 92, 136);
                }
                else
                {
                    badgeText = "待禁用";
                    badgeBg = new Color(254, 218, 178);
                    badgeFg = new Color(164, 68, 10);
                }
            }
            else if (item.DesiredEnabled)
            {
                badgeText = "已启用";
                badgeBg = new Color(204, 240, 204);
                badgeFg = new Color(20, 104, 44);
            }
            else
            {
                badgeText = "已禁用";
                badgeBg = new Color(220, 212, 204);
                badgeFg = new Color(96, 88, 80);
            }

            Rectangle badgeRect = new Rectangle(rect.Right - 102, rect.Y + (rect.Height - 32) / 2, 88, 32);
            b.Draw(Game1.staminaRect, badgeRect, badgeBg);
            Vector2 badgeSz = Game1.smallFont.MeasureString(badgeText);
            b.DrawString(Game1.smallFont, badgeText, new Vector2(badgeRect.Center.X - badgeSz.X / 2f, badgeRect.Center.Y - badgeSz.Y / 2f + 1), badgeFg);

            // 中间主标题与副标题（含依赖警告）
            int textLeft = rect.X + 62;
            float maxTextWidth = badgeRect.Left - textLeft - 12;

            string mainTitle = Ellipsize(Game1.dialogueFont, item.DisplayName, maxTextWidth);
            Color titleColor = item.DesiredEnabled ? new Color(52, 30, 14) : new Color(125, 112, 98);
            b.DrawString(Game1.dialogueFont, mainTitle, new Vector2(textLeft, rect.Y + 6), titleColor);

            string subLine = item.SubTitle;
            Color subColor = new Color(110, 88, 66);

            List<string> missingDeps = ModCatalog.GetMissingDependencies(item, _allItems);
            if (missingDeps.Count > 0)
            {
                subLine = $"⚠ 缺少前置: {string.Join("、", missingDeps)}";
                subColor = new Color(188, 36, 24);
            }
            else if (!item.DesiredEnabled)
            {
                List<string> dependents = ModCatalog.GetAffectedDependents(item, _allItems);
                if (dependents.Count > 0)
                {
                    subLine = $"⚠ 正被依赖: {string.Join("、", dependents)}";
                    subColor = new Color(178, 72, 16);
                }
            }

            string clippedSub = Ellipsize(Game1.smallFont, subLine, maxTextWidth);
            b.DrawString(Game1.smallFont, clippedSub, new Vector2(textLeft, rect.Y + 38), subColor);
        }

        private void DrawScrollBar(SpriteBatch b)
        {
            b.Draw(Game1.staminaRect, _scrollUpBounds, new Color(224, 186, 134));
            Vector2 upSz = Game1.smallFont.MeasureString("▲");
            b.DrawString(Game1.smallFont, "▲", new Vector2(_scrollUpBounds.Center.X - upSz.X / 2f, _scrollUpBounds.Center.Y - upSz.Y / 2f), new Color(80, 48, 20));

            b.Draw(Game1.staminaRect, _scrollDownBounds, new Color(224, 186, 134));
            Vector2 dnSz = Game1.smallFont.MeasureString("▼");
            b.DrawString(Game1.smallFont, "▼", new Vector2(_scrollDownBounds.Center.X - dnSz.X / 2f, _scrollDownBounds.Center.Y - dnSz.Y / 2f), new Color(80, 48, 20));

            b.Draw(Game1.staminaRect, _scrollTrackBounds, new Color(176, 138, 96) * 0.6f);

            if (_visibleItems.Count > _maxVisibleRows)
            {
                float thumbRatio = (float)_maxVisibleRows / _visibleItems.Count;
                int thumbH = Math.Max(26, (int)(_scrollTrackBounds.Height * thumbRatio));
                int maxOff = _visibleItems.Count - _maxVisibleRows;
                float posRatio = maxOff == 0 ? 0f : (float)_scrollOffset / maxOff;
                int thumbY = _scrollTrackBounds.Y + (int)((_scrollTrackBounds.Height - thumbH) * posRatio);
                b.Draw(Game1.staminaRect, new Rectangle(_scrollTrackBounds.X - 2, thumbY, _scrollTrackBounds.Width + 4, thumbH), new Color(138, 86, 38));
            }
        }

        private void DrawFooter(SpriteBatch b)
        {
            int footerTop = yPositionOnScreen + height - FooterHeight;
            b.Draw(Game1.staminaRect, new Rectangle(xPositionOnScreen + OuterPad, footerTop + 4, width - OuterPad * 2, 2), new Color(170, 125, 80) * 0.7f);

            float maxStatusWidth = _btnApplyOnExit.Left - (xPositionOnScreen + OuterPad) - 16;
            string wrappedStatus = Game1.parseText(_statusMessage, Game1.smallFont, (int)Math.Max(180, maxStatusWidth));
            b.DrawString(Game1.smallFont, wrappedStatus, new Vector2(xPositionOnScreen + OuterPad, footerTop + 14), _statusColor);

            DrawPillButton(b, _btnApplyOnExit, "退出时生效", new Color(206, 238, 206), new Color(18, 96, 38), false);

            string relaunchLabel = _confirmRelaunch ? "确认放弃今日并重启" : "保存并重启";
            Color relaunchBg = _confirmRelaunch ? new Color(224, 72, 72) : new Color(255, 224, 150);
            Color relaunchFg = _confirmRelaunch ? Color.White : new Color(86, 44, 12);
            DrawPillButton(b, _btnSaveAndRelaunch, relaunchLabel, relaunchBg, relaunchFg, _confirmRelaunch);
        }

        private static void DrawPillButton(SpriteBatch b, Rectangle rect, string text, Color bg, Color fg, bool highlightBorder)
        {
            b.Draw(Game1.staminaRect, rect, bg);
            Color border = highlightBorder ? new Color(140, 62, 16) : new Color(156, 112, 68);
            int thick = highlightBorder ? 3 : 2;
            b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Y, rect.Width, thick), border);
            b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Bottom - thick, rect.Width, thick), border);
            b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Y, thick, rect.Height), border);
            b.Draw(Game1.staminaRect, new Rectangle(rect.Right - thick, rect.Y, thick, rect.Height), border);

            Vector2 sz = Game1.smallFont.MeasureString(text);
            b.DrawString(Game1.smallFont, text, new Vector2(rect.Center.X - sz.X / 2f, rect.Center.Y - sz.Y / 2f + 1), fg);
        }

        private static string Ellipsize(SpriteFont font, string text, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || font.MeasureString(text).X <= maxWidth)
                return text ?? string.Empty;

            const string ellipsis = "...";
            float ellW = font.MeasureString(ellipsis).X;
            int len = text.Length;
            while (len > 1 && font.MeasureString(text.Substring(0, len)).X + ellW > maxWidth)
                len--;
            return text.Substring(0, len) + ellipsis;
        }

        private string BuildTooltip(ModPackageItem item)
        {
            var lines = new List<string>
            {
                item.DisplayName,
                $"目录: {item.FolderName}"
            };

            if (!string.IsNullOrWhiteSpace(item.Author))
                lines.Add($"作者: {item.Author}");

            if (!string.IsNullOrWhiteSpace(item.Description))
                lines.Add($"说明: {Game1.parseText(item.Description, Game1.smallFont, 420)}");

            if (item.ProvidedIds.Count > 0)
                lines.Add($"ID: {string.Join(", ", item.ProvidedIds)}");

            List<string> missing = ModCatalog.GetMissingDependencies(item, _allItems);
            if (missing.Count > 0)
                lines.Add($"[!] 缺少前置: {string.Join("、", missing)}");

            List<string> dependents = ModCatalog.GetAffectedDependents(item, _allItems);
            if (dependents.Count > 0)
                lines.Add($"[!] 被以下 Mod 依赖: {string.Join("、", dependents)}");

            return string.Join("\n", lines);
        }
    }
}
