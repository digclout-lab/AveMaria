using Facepunch;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace KitsHarmony
{
    // Меню на екрані гравця у стилі панелі керування: темне тло, бічна колонка, картки, м'ятні кнопки.
    public partial class Kits
    {
        private const string UI_MENU = "kits.menu";
        private const string UI_POPUP = "kits.popup";

        private const string DEFAULT_ICON = "kits.defaultkiticon";
        private const string MAGNIFY_ICON = "kits.magnifyicon";

        private const int KITS_PER_PAGE = 8;

        private const float SIDEBAR = 190f;
        private const float LEFT = SIDEBAR + 16f;
        private const float RIGHT = Canvas.Width - 16f;
        private const float TOP = 56f;
        private const float CARD_HEIGHT = 504f;

        #region Theme
        private static class Theme
        {
            internal static readonly string Back = Color("#020608", 0.985f);
            internal static readonly string Well = Color("#02060a");
            internal static readonly string Raise = Color("#111a22");
            internal static readonly string Line = Color("#16242b");
            internal static readonly string Frame = Color("#24443f");
            internal static readonly string Ink = Color("#eef6f3");
            internal static readonly string Dim = Color("#93a5a8");
            internal static readonly string OnMint = Color("#03150d");
            internal static readonly string ButtonLine = Color("#22303a");
            internal static readonly string ActiveBack = Color("#12352c");
            internal static readonly string ActiveLine = Color("#22594a");
            internal static readonly string BadBack = Color("#270c13");
            internal static readonly string BadLine = Color("#5e2632");
            internal static readonly string WarnBack = Color("#241a07");
            internal static readonly string WarnLine = Color("#5e4617");
            internal static readonly string OkBack = Color("#07251b");
            internal static readonly string OkLine = Color("#1a5b45");
            internal const string Clear = "0 0 0 0";

            internal static string Color(string hex, float alpha = 1f)
            {
                hex = hex.TrimStart('#');
                double Part(int start) => int.Parse(hex.Substring(start, 2), NumberStyles.AllowHexSpecifier) / 255d;
                return FormattableString.Invariant($"{Part(0):0.####} {Part(2):0.####} {Part(4):0.####} {alpha}");
            }
        }
        #endregion

        #region Canvas
        /// <summary>
        /// Вікно меню. Розміри в одиницях гри (екран 1280×720), відлік від лівого верхнього кута,
        /// тому розмір шрифту й розміри блоків можна порівнювати напряму.
        /// </summary>
        private class Canvas
        {
            internal const float Width = 1024f;
            internal const float Height = 576f;

            private readonly CuiElementContainer _container = new CuiElementContainer();

            internal Canvas()
            {
                _container.Panel(UI_MENU, "Hud", Theme.Frame, "0.1 0.1", "0.9 0.9", "assets/content/ui/uibackgroundblur-ingamemenu.mat", true);
                Fill(Theme.Back, 1, 1, Width - 2, Height - 2);
            }

            private static string Min(float x, float y, float h) => FormattableString.Invariant($"{x / Width:0.#####} {1f - (y + h) / Height:0.#####}");
            private static string Max(float x, float y, float w) => FormattableString.Invariant($"{(x + w) / Width:0.#####} {1f - y / Height:0.#####}");

            internal void Fill(string color, float x, float y, float w, float h) =>
                _container.Panel(null, UI_MENU, color, Min(x, y, h), Max(x, y, w));

            internal void Box(string color, string border, float x, float y, float w, float h)
            {
                Fill(border, x, y, w, h);
                Fill(color, x + 1, y + 1, w - 2, h - 2);
            }

            internal void Text(string text, int size, string color, float x, float y, float w, float h, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false) =>
                _container.Label(UI_MENU, text, Fit(text, size, w, h), align, Min(x, y, h), Max(x, y, w), color, bold);

            internal void Hit(string command, float x, float y, float w, float h) =>
                _container.Button(UI_MENU, Theme.Clear, command, Min(x, y, h), Max(x, y, w));

            internal void Button(string text, string color, string border, string ink, float x, float y, float w, float h, string command, int size = 12)
            {
                Box(color, border, x, y, w, h);
                Text(text, size, ink, x + 4, y, w - 8, h, TextAnchor.MiddleCenter, true);
                if (!string.IsNullOrEmpty(command))
                    Hit(command, x, y, w, h);
            }

            internal void Input(string command, float x, float y, float w, float h, TextAnchor align) =>
                _container.Input(UI_MENU, command, 11, align, Min(x, y, h), Max(x, y, w), Theme.Ink);

            internal void Picture(string image, float x, float y, float w, float h) =>
                _container.Picture(UI_MENU, image, Min(x, y, h), Max(x, y, w));

            internal void Item(int itemId, ulong skin, float x, float y, float size) =>
                _container.Item(UI_MENU, itemId, skin, Min(x, y, size), Max(x, y, size));

            /// <summary>Смужка з поділок, як датчики в панелі.</summary>
            internal void Gauge(string color, float share, float x, float y, float w, int parts = 12)
            {
                float step = (w + 2f) / parts;
                int lit = share <= 0f ? 0 : Mathf.Clamp(Mathf.RoundToInt(share * parts), 1, parts);
                for (int i = 0; i < parts; i++)
                    Fill(i < lit ? color : Theme.Line, x + i * step, y, step - 2f, 5);
            }

            internal void Toggle(string text, bool isOn, string command, float x, float y, float w, float h)
            {
                float top = y + (h - 16f) / 2f;
                Box(isOn ? Configuration.Menu.Color2.Get : Theme.Well, isOn ? Configuration.Menu.Color2.Get : Theme.ButtonLine, x, top, 16, 16);
                if (isOn)
                    Text("✔", 11, Theme.OnMint, x, top, 16, 16, TextAnchor.MiddleCenter, true);
                Text(text, 11, Theme.Ink, x + 23, y, w - 23, h);
                Hit(command, x, y, w, h);
            }

            internal void Show(BasePlayer player)
            {
                CuiHelper.DestroyUi(player, UI_MENU);
                CuiHelper.AddUi(player, _container);
            }

            /// <summary>
            /// Зменшує шрифт, якщо переклад задовгий: рядок, що не вліз по висоті, гра не показує зовсім.
            /// Ширина літер оцінюється із запасом, бо точної ширини сервер не знає.
            /// </summary>
            private static int Fit(string text, int size, float w, float h)
            {
                if (string.IsNullOrEmpty(text))
                    return size;

                for (; size > 7; size--)
                {
                    int lines = 0;
                    foreach (string paragraph in text.Split('\n'))
                        lines += CountLines(paragraph, w / size);
                    if (lines <= Math.Max(1, (int)(h / (size * 1.2f))))
                        break;
                }
                return size;
            }

            private static int CountLines(string text, float room)
            {
                int lines = 1;
                float used = 0f, word = 0f;
                foreach (char c in text)
                {
                    bool wide = c >= 0x2E80;
                    float width = wide ? 1f : 0.52f;
                    if (c == ' ' || wide)
                        word = 0f;
                    word += width;
                    used += width;
                    if (used <= room)
                        continue;
                    // Слово переходить на новий рядок; задовге слово ділиться
                    lines++;
                    used = word = word > room ? width : word;
                }
                return lines;
            }
        }
        #endregion

        #region Kit State
        private struct KitState
        {
            internal bool CanClaim;
            internal string Status;
            internal string Color;
        }

        private KitState GetKitState(BasePlayer player, KitData.Kit kit)
        {
            KitState Blocked(string status, string color) => new KitState { Status = status, Color = color };

            if (!(Configuration.AdminIgnoreRestrictions && IsAdmin(player)))
            {
                PlayerData.PlayerUsageData usage = playerData[player.userID];

                if (!string.IsNullOrEmpty(kit.RequiredPermission) && !permission.UserHasPermission(player.UserIDString, kit.RequiredPermission))
                    return Blocked(Message("UI.NeedsPermission", player.userID), Configuration.Menu.Color3.Get);

                if (kit.MaximumUses > 0 && usage.GetKitUses(kit.Name) >= kit.MaximumUses)
                    return Blocked(Message("UI.MaximumUses", player.userID), Configuration.Menu.Color3.Get);

                double wait = kit.Cooldown > 0 ? usage.GetCooldownRemaining(kit.Name) : 0;
                if (Configuration.WipeCooldowns.TryGetValue(kit.Name, out int seconds) && kitData.IsOnWipeCooldown(seconds, out int remaining))
                    wait = Math.Max(wait, remaining);
                if (wait > 0)
                    return Blocked(FormatTime(wait), Configuration.Menu.Color4.Get);
            }
            return new KitState { CanClaim = true, Status = Message("UI.Ready", player.userID), Color = Configuration.Menu.Color2.Get };
        }

        private string FormatCost(BasePlayer player, KitData.Kit kit) => $"{kit.Cost} {Message($"Cost.{_costType}", player.userID)}";

        private void DrawClaimButton(Canvas canvas, BasePlayer player, KitData.Kit kit, KitState state, float x, float y, float w, float h, int page, ulong npcId)
        {
            if (state.CanClaim)
                canvas.Button(Message(kit.Cost > 0 ? "UI.Purchase" : "UI.Redeem", player.userID), Configuration.Menu.Color2.Get, Configuration.Menu.Color2.Get, Theme.OnMint,
                    x, y, w, h, $"kits.gridview redeem {CommandSafe(kit.Name)} {page} {npcId}");
            else canvas.Button(state.Status, Configuration.Menu.Disabled.Get, Theme.ButtonLine, Theme.Dim, x, y, w, h, null);
        }
        #endregion

        #region Frame
        private Canvas CreateFrame(BasePlayer player, string title, string active, ulong npcId = 0UL)
        {
            Canvas canvas = new Canvas();
            ulong id = player.userID;

            // Бічна колонка
            canvas.Fill(Configuration.Menu.Panel.Get, 1, 1, SIDEBAR - 1, Canvas.Height - 2);
            canvas.Fill(Theme.Line, SIDEBAR, 1, 1, Canvas.Height - 2);
            canvas.Fill(Configuration.Menu.Color2.Get, 14, 14, 28, 28);
            canvas.Text("K", 18, Theme.OnMint, 14, 14, 28, 28, TextAnchor.MiddleCenter, true);
            canvas.Text(Message("UI.Title", id), 14, Theme.Ink, 50, 10, SIDEBAR - 58, 36, TextAnchor.MiddleLeft, true);
            canvas.Fill(Theme.Line, 14, 55, SIDEBAR - 28, 1);

            DrawNavItem(canvas, Message("UI.AllKits", id), active == "grid", $"kits.gridview page 0 {npcId}", 66);
            if (npcId == 0UL && IsAdmin(player))
                DrawNavItem(canvas, Message("UI.CreateNew", id), active == "create", "kits.create", 104);

            if (npcId == 0UL && Configuration.AllowAutoToggle && Configuration.AutoKits != null && Configuration.AutoKits.Count > 0)
                canvas.Toggle(Message("UI.AutoKit", id), playerData[id].ClaimAutoKits, "kits.gridview autokit", 14, 468, SIDEBAR - 28, 34);

            // Скільки наборів можна взяти зараз
            List<KitData.Kit> kits = Pool.Get<List<KitData.Kit>>();
            GetUserValidKits(player, kits, npcId);
            int ready = 0;
            foreach (KitData.Kit kit in kits)
                if (GetKitState(player, kit).CanClaim)
                    ready++;
            canvas.Fill(Theme.Line, 14, 514, SIDEBAR - 28, 1);
            canvas.Text(Message("UI.Ready", id), 11, Theme.Dim, 14, 522, 110, 18);
            canvas.Text($"{ready} / {kits.Count}", 11, Theme.Ink, 120, 522, SIDEBAR - 134, 18, TextAnchor.MiddleRight, true);
            canvas.Gauge(Configuration.Menu.Color1.Get, kits.Count == 0 ? 0f : ready / (float)kits.Count, 14, 546, SIDEBAR - 28, 16);
            Pool.FreeUnmanaged(ref kits);

            // Заголовок
            canvas.Text(title, 18, Theme.Ink, LEFT, 10, 560, 36, TextAnchor.MiddleLeft, true);
            canvas.Button("×", Theme.BadBack, Theme.BadLine, Configuration.Menu.Color3.Get, RIGHT - 28, 14, 28, 28, "kits.close", 16);
            return canvas;
        }

        private static void DrawNavItem(Canvas canvas, string text, bool active, string command, float y)
        {
            if (active)
            {
                canvas.Box(Theme.ActiveBack, Theme.ActiveLine, 10, y, SIDEBAR - 20, 32);
                canvas.Fill(Configuration.Menu.Color2.Get, 10, y, 3, 32);
            }
            canvas.Text(text, 12, active ? Theme.Ink : Theme.Dim, 22, y, SIDEBAR - 38, 32, TextAnchor.MiddleLeft, active);
            canvas.Hit(command, 10, y, SIDEBAR - 20, 32);
        }

        private static void DrawButton(Canvas canvas, string text, float x, float y, float w, float h, string command, int size = 12) =>
            canvas.Button(text, Configuration.Menu.Disabled.Get, Theme.ButtonLine, Theme.Ink, x, y, w, h, command, size);
        #endregion

        #region Kit Grid View
        private void OpenKitGrid(BasePlayer player, int page = 0, ulong npcId = 0UL)
        {
            _kitCreators.Remove(player.userID);

            Canvas canvas = CreateFrame(player, Message("UI.AllKits", player.userID), "grid", npcId);

            List<KitData.Kit> list = Pool.Get<List<KitData.Kit>>();
            GetUserValidKits(player, list, npcId);

            int pages = Math.Max(1, (list.Count + KITS_PER_PAGE - 1) / KITS_PER_PAGE);
            page = Mathf.Clamp(page, 0, pages - 1);

            if (list.Count == 0)
            {
                canvas.Box(Configuration.Menu.Panel.Get, Theme.Line, LEFT, TOP, RIGHT - LEFT, 60);
                canvas.Text(Message("UI.NoKitsAvailable", player.userID), 13, Theme.Dim, LEFT + 16, TOP, RIGHT - LEFT - 32, 60);
            }

            const float gap = 12f, height = 236f;
            float width = (RIGHT - LEFT - gap * 3) / 4;
            for (int i = 0; i < KITS_PER_PAGE && page * KITS_PER_PAGE + i < list.Count; i++)
                DrawKitCard(canvas, player, list[page * KITS_PER_PAGE + i], LEFT + (i % 4) * (width + gap), TOP + (i / 4) * (height + gap), width, height, page, npcId);

            if (pages > 1)
            {
                float middle = (LEFT + RIGHT) / 2;
                canvas.Text($"{page + 1} / {pages}", 11, Theme.Dim, middle - 40, 547, 80, 22, TextAnchor.MiddleCenter);
                if (page > 0)
                    DrawButton(canvas, "◀", middle - 80, 547, 36, 22, $"kits.gridview page {page - 1} {npcId}", 11);
                if (page < pages - 1)
                    DrawButton(canvas, "▶", middle + 44, 547, 36, 22, $"kits.gridview page {page + 1} {npcId}", 11);
            }

            Pool.FreeUnmanaged(ref list);
            canvas.Show(player);
        }

        private void DrawKitCard(Canvas canvas, BasePlayer player, KitData.Kit kit, float x, float y, float w, float h, int page, ulong npcId)
        {
            KitState state = GetKitState(player, kit);
            string inspect = $"kits.gridview inspect {CommandSafe(kit.Name)} {page} {npcId}";
            float inner = w - 16;

            canvas.Box(Configuration.Menu.Panel.Get, state.CanClaim ? Theme.Frame : Theme.Line, x, y, w, h);
            canvas.Fill(Theme.Well, x + 8, y + 8, inner, 116);
            canvas.Picture(GetKitImage(kit), x + (w - 104) / 2, y + 14, 104, 104);

            canvas.Text(kit.Name, 13, Theme.Ink, x + 8, y + 128, inner, 20, TextAnchor.MiddleLeft, true);

            // Стан, а праворуч ціна
            float statusWidth = kit.Cost > 0 ? inner * 0.5f : inner;
            canvas.Fill(state.Color, x + 8, y + 156, 6, 6);
            canvas.Text(state.Status, 10, state.Color, x + 19, y + 150, statusWidth - 13, 18);
            if (kit.Cost > 0)
                canvas.Text(FormatCost(player, kit), 10, Theme.Dim, x + 8 + statusWidth, y + 150, inner - statusWidth, 18, TextAnchor.MiddleRight);

            if (kit.MaximumUses > 0)
            {
                int uses = playerData[player.userID].GetKitUses(kit.Name);
                canvas.Gauge(Configuration.Menu.Color1.Get, uses / (float)kit.MaximumUses, x + 8, y + 179, inner - 46);
                canvas.Text($"{uses} / {kit.MaximumUses}", 10, Theme.Dim, x + w - 50, y + 172, 42, 18, TextAnchor.MiddleRight);
            }

            canvas.Hit(inspect, x + 8, y + 8, inner, 160);

            DrawClaimButton(canvas, player, kit, state, x + 8, y + h - 38, inner - 36, 30, page, npcId);
            DrawButton(canvas, string.Empty, x + w - 38, y + h - 38, 30, 30, inspect);
            canvas.Picture(GetImage(MAGNIFY_ICON), x + w - 32, y + h - 32, 18, 18);
            canvas.Hit(inspect, x + w - 38, y + h - 38, 30, 30);
        }

        private string GetKitImage(KitData.Kit kit) => GetImage(string.IsNullOrEmpty(kit.KitImage) ? DEFAULT_ICON : kit.Name);
        #endregion

        #region Kit View
        private void OpenKitView(BasePlayer player, string name, int page, ulong npcId)
        {
            if (!kitData.Find(name, out KitData.Kit kit))
            {
                OpenKitGrid(player);
                return;
            }

            ulong id = player.userID;
            Canvas canvas = CreateFrame(player, kit.Name, "view", npcId);
            KitState state = GetKitState(player, kit);
            PlayerData.PlayerUsageData usage = playerData[id];

            DrawButton(canvas, Message("UI.Back", id), RIGHT - 126, 14, 90, 28, $"kits.gridview page {page} {npcId}");
            if (npcId == 0UL && IsAdmin(player))
                DrawButton(canvas, Message("UI.EditKit", id), RIGHT - 274, 14, 140, 28, $"kits.edit {CommandSafe(kit.Name)}");

            const float w = 300f, x = LEFT + 12, inner = w - 24;
            canvas.Box(Configuration.Menu.Panel.Get, Theme.Line, LEFT, TOP, w, CARD_HEIGHT);
            canvas.Fill(Theme.Well, x, TOP + 12, inner, 132);
            canvas.Picture(GetKitImage(kit), LEFT + (w - 116) / 2, TOP + 20, 116, 116);

            float y = TOP + 154;
            canvas.Fill(state.Color, x, y + 6, 6, 6);
            canvas.Text(state.Status, 11, state.Color, x + 12, y, inner - 12, 18);
            y += 26;

            if (!string.IsNullOrEmpty(kit.Description))
            {
                canvas.Text(kit.Description, 11, Theme.Dim, x, y, inner, 84, TextAnchor.UpperLeft);
                y += 92;
            }

            void Row(string title, string value)
            {
                canvas.Fill(Theme.Line, x, y, inner, 1);
                canvas.Text(title, 11, Theme.Dim, x, y + 1, inner * 0.62f, 28);
                canvas.Text(value, 11, Theme.Ink, x + inner * 0.62f, y + 1, inner * 0.38f, 28, TextAnchor.MiddleRight, true);
                y += 30;
            }

            if (kit.Cost > 0)
                Row(Message("UI.PurchaseCost", id), FormatCost(player, kit));
            if (kit.Cooldown > 0)
            {
                Row(Message("UI.CooldownTime", id), FormatTime(kit.Cooldown));
                double remaining = usage.GetCooldownRemaining(kit.Name);
                if (remaining > 0)
                    Row(Message("UI.CooldownRemaining", id), FormatTime(remaining));
            }
            if (kit.MaximumUses > 0)
            {
                int uses = usage.GetKitUses(kit.Name);
                Row(Message("UI.YourUses", id), $"{uses} / {kit.MaximumUses}");
                canvas.Gauge(Configuration.Menu.Color1.Get, uses / (float)kit.MaximumUses, x, y, inner, 24);
            }

            DrawClaimButton(canvas, player, kit, state, x, TOP + CARD_HEIGHT - 46, inner, 34, page, npcId);
            DrawKitItems(canvas, player, kit);
            canvas.Show(player);
        }
        #endregion

        #region Kit Items
        private const float ITEMS_LEFT = LEFT + 312;

        private void DrawKitItems(Canvas canvas, BasePlayer player, KitData.Kit kit)
        {
            const float x = ITEMS_LEFT + 12, slot = 58f;
            ulong id = player.userID;

            canvas.Box(Configuration.Menu.Panel.Get, Theme.Line, ITEMS_LEFT, TOP, RIGHT - ITEMS_LEFT, CARD_HEIGHT);

            DrawSlots(canvas, player, Message("UI.MainItems", id), kit.MainItems, 24, 6, slot, x, TOP + 6);
            DrawSlots(canvas, player, Message("UI.WearItems", id), kit.WearItems, 8, 8, 53f, x, TOP + 284);
            DrawSlots(canvas, player, Message("UI.BeltItems", id), kit.BeltItems, 6, 6, slot, x, TOP + 368);
        }

        private void DrawSlots(Canvas canvas, BasePlayer player, string title, ItemData[] items, int capacity, int columns, float size, float x, float y)
        {
            const float gap = 4f;
            canvas.Text(title, 12, Theme.Ink, x, y, RIGHT - x - 12, 22, TextAnchor.MiddleLeft, true);
            y += 24;

            for (int i = 0; i < capacity; i++)
                canvas.Fill(Theme.Raise, x + (i % columns) * (size + gap), y + (i / columns) * (size + gap), size, size);

            foreach (ItemData item in items)
            {
                if (item.Position < 0 || item.Position >= capacity)
                    continue;

                float left = x + (item.Position % columns) * (size + gap), top = y + (item.Position / columns) * (size + gap);

                canvas.Item(GetRedirectedItemIdIfNotOwned(player, item.ItemID), CanUseSkin(player, item.Skin) ? item.Skin : 0UL, left + 3, top + 3, size - 6);

                if (item.IsBlueprint && !string.IsNullOrEmpty(item.BlueprintShortname))
                    canvas.Item(item.BlueprintItemID, 0UL, left + 3, top + 3, size - 6);

                if (item.Amount > 1)
                    canvas.Text($"x{item.Amount}", 10, Theme.Ink, left, top + size - 16, size - 3, 15, TextAnchor.MiddleRight, true);
            }
        }
        #endregion

        #region Kit Editor
        private void OpenKitsEditor(BasePlayer player, bool overwrite = false)
        {
            if (!_kitCreators.TryGetValue(player.userID, out KitData.Kit kit))
                return;

            ulong id = player.userID;
            Canvas canvas = CreateFrame(player, Message("UI.Title.Editor", id), "create");

            const float w = 300f, x = LEFT + 12, inner = w - 24, half = (inner - 10) / 2, second = x + half + 10;
            canvas.Box(Configuration.Menu.Panel.Get, Theme.Line, LEFT, TOP, w, CARD_HEIGHT);

            DrawField(canvas, Message("UI.Name", id), "name", kit.Name, x, TOP + 8, inner);
            DrawField(canvas, Message("UI.Description", id), "description", kit.Description, x, TOP + 54, inner, 56);
            DrawField(canvas, Message("UI.IconURL", id), "image", kit.KitImage, x, TOP + 132, inner);
            DrawField(canvas, Message("UI.Permission", id), "permission", kit.RequiredPermission, x, TOP + 178, inner);
            DrawField(canvas, Message("UI.AuthLevel", id), "authLevel", kit.RequiredAuth, x, TOP + 224, half, 24, 26);
            DrawField(canvas, Message("UI.MaxUses", id), "maximumUses", kit.MaximumUses, second, TOP + 224, half, 24, 26);
            DrawField(canvas, Message("UI.CooldownSeconds", id), "cooldown", kit.Cooldown, x, TOP + 282, half, 24, 26);
            DrawField(canvas, Message("UI.PurchaseCost", id), "cost", kit.Cost, second, TOP + 282, half, 24, 26);

            canvas.Toggle(Message("UI.IsHidden", id), kit.IsHidden, $"kits.creator isHidden {!kit.IsHidden}", x, TOP + 346, inner, 28);
            canvas.Fill(Theme.Line, x, TOP + 418, inner, 1);
            canvas.Toggle(Message("UI.Overwrite", id), overwrite, $"kits.toggleoverwrite {overwrite}", x, TOP + 424, inner, 28);
            canvas.Button(Message("UI.SaveKit", id), Configuration.Menu.Color2.Get, Configuration.Menu.Color2.Get, Theme.OnMint,
                x, TOP + CARD_HEIGHT - 46, inner, 34, $"kits.savekit {overwrite}", 13);

            DrawKitItems(canvas, player, kit);

            const float left = ITEMS_LEFT + 12, width = (RIGHT - ITEMS_LEFT - 34) / 2;
            canvas.Button(Message("UI.ClearItems", id), Theme.BadBack, Theme.BadLine, Configuration.Menu.Color3.Get, left, TOP + CARD_HEIGHT - 42, width, 32, $"kits.clearitems {overwrite}", 11);
            DrawButton(canvas, Message("UI.CopyInv", id), left + width + 10, TOP + CARD_HEIGHT - 42, width, 32, $"kits.copyinv {overwrite}", 11);

            canvas.Show(player);
        }

        private static void DrawField(Canvas canvas, string title, string field, object value, float x, float y, float w, float h = 24f, float titleHeight = 16f)
        {
            canvas.Text(title, 10, Theme.Dim, x, y, w, titleHeight, TextAnchor.MiddleLeft);
            y += titleHeight;
            canvas.Box(Theme.Well, Theme.ButtonLine, x, y, w, h);

            string text = value is int number ? (number > 0 ? number.ToString() : null) : value as string;
            float pad = h > 24f ? 5f : 0f;
            TextAnchor align = h > 24f ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;

            if (string.IsNullOrEmpty(text))
            {
                canvas.Input($"kits.creator {field}", x + 7, y + pad, w - 14, h - pad * 2, align);
                return;
            }
            canvas.Text(text, 11, Theme.Ink, x + 7, y + pad, w - 34, h - pad * 2, align);
            canvas.Text("×", 14, Configuration.Menu.Color3.Get, x + w - 24, y, 24, 24, TextAnchor.MiddleCenter, true);
            canvas.Hit($"kits.clear {field}", x + w - 24, y, 24, 24);
        }
        #endregion

        #region Popup
        private void CreateMenuPopup(BasePlayer player, string text, bool success = false)
        {
            CuiElementContainer container = new CuiElementContainer();
            container.Panel(UI_POPUP, "Overlay", success ? Theme.OkLine : Theme.WarnLine, "0.25 0.035", "0.75 0.09", null, true);
            container.Panel(null, UI_POPUP, success ? Theme.OkBack : Theme.WarnBack, "0.0016 0.025", "0.9984 0.975");
            container.Label(UI_POPUP, text, text.Length > 110 ? 10 : 12, TextAnchor.MiddleCenter, "0.02 0", "0.98 1",
                success ? Configuration.Menu.Color2.Get : Configuration.Menu.Color4.Get, true);

            CuiHelper.DestroyUi(player, UI_POPUP);
            CuiHelper.AddUi(player, container);

            player.Invoke(() => CuiHelper.DestroyUi(player, UI_POPUP), 5f);
        }
        #endregion
    }
}
