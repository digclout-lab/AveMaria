using HarmonyLib;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace KitsHarmony
{
    /// <summary>Файли мода: тека HarmonyConfig/Kits поруч із RustDedicated.exe.</summary>
    internal static class Storage
    {
        private static readonly string Server = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        internal static readonly string Root = Path.Combine(Server, "HarmonyConfig", "Kits");

        internal static T Read<T>(string name) where T : class
        {
            string path = Path.Combine(Root, name);
            if (!File.Exists(path))
                return null;

            try
            {
                return JsonConvert.DeserializeObject<T>(File.ReadAllText(path));
            }
            catch (JsonException e)
            {
                // Зіпсований файл відкладаємо, щоб наступне збереження його не затерло
                string backup = path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad";
                File.Copy(path, backup, true);
                Debug.LogError($"[Kits] {name} is not valid JSON, a copy was saved to {backup}: {e.Message}");
                return null;
            }
        }

        internal static void Write(string name, object value)
        {
            string path = Path.Combine(Root, name), temp = path + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(temp, JsonConvert.SerializeObject(value, Formatting.Indented));

            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }

        internal static void Log(string name, string text)
        {
            string folder = Path.Combine(Root, "logs");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, $"{name}-{DateTime.Now:yyyy-MM-dd}.txt"), $"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");
        }

        /// <summary>Під час першого запуску копіює набори, налаштування й лічильники з плагіна Kits для uMod.</summary>
        internal static void ImportFromOxide()
        {
            Import(Path.Combine("oxide", "config", "Kits.json"), "config.json");
            Import(Path.Combine("oxide", "data", "Kits", "kits_data.json"), "kits_data.json");
            Import(Path.Combine("oxide", "data", "Kits", "player_data.json"), "player_data.json");
        }

        private static void Import(string from, string to)
        {
            string source = Path.Combine(Server, from), target = Path.Combine(Root, to);
            if (File.Exists(target) || !File.Exists(source))
                return;

            Directory.CreateDirectory(Root);
            File.Copy(source, target);
            Debug.Log($"[Kits] Imported {from}");
        }
    }

    /// <summary>Права спільні для всіх модів. Команди kits.grant та інші лишилися для тих, хто до них звик.</summary>
    internal class Permissions
    {
        private readonly Oxide.Plugins.Kits _plugin;
        private readonly Oxide.Core.Libraries.Permission _shared;

        internal Permissions(Oxide.Plugins.Kits plugin, Oxide.Core.Libraries.Permission shared)
        {
            _plugin = plugin;
            _shared = shared;
        }

        private class Data
        {
            public Dictionary<string, HashSet<string>> Groups { get; set; } = new Dictionary<string, HashSet<string>>();
            public Dictionary<string, HashSet<string>> Users { get; set; } = new Dictionary<string, HashSet<string>>();
            public Dictionary<string, HashSet<string>> Members { get; set; } = new Dictionary<string, HashSet<string>>();
        }

        /// <summary>До версії 4.6 права лежали окремо в HarmonyConfig/Kits/permissions.json.</summary>
        internal static void MoveToShared(Oxide.Core.Libraries.Permission shared, Oxide.Plugins.Kits plugin)
        {
            shared.GrantGroupPermission("admin", "kits.admin", plugin);
            Data old = Storage.Read<Data>("permissions.json");
            if (old == null)
                return;

            foreach (KeyValuePair<string, HashSet<string>> group in old.Groups)
            {
                shared.CreateGroup(group.Key);
                foreach (string name in group.Value)
                    shared.GrantGroupPermission(group.Key, name, plugin);
            }
            foreach (KeyValuePair<string, HashSet<string>> user in old.Users)
                foreach (string name in user.Value)
                    shared.GrantUserPermission(user.Key, name, plugin);
            foreach (KeyValuePair<string, HashSet<string>> member in old.Members)
                foreach (string group in member.Value)
                {
                    shared.CreateGroup(group);
                    shared.AddUserGroup(member.Key, group);
                }
            string path = Path.Combine(Storage.Root, "permissions.json");
            File.Delete(path + ".old");
            File.Move(path, path + ".old");
            Debug.Log("[Kits] Permissions were moved to HarmonyConfig/permissions.json");
        }

        internal void Register(string name) => _shared.RegisterPermission(name, _plugin);

        internal bool UserHasPermission(string userId, string name) => _shared.UserHasPermission(userId, name);

        internal bool Set(bool user, string target, string name, bool grant)
        {
            bool had = (user ? _shared.GetPermissionUsers(name).Any(u => u.StartsWith(target + "(")) : _shared.GroupHasPermission(target, name));
            if (had == grant)
                return false;
            if (user && grant)
                _shared.GrantUserPermission(target, name, _plugin);
            else if (user)
                _shared.RevokeUserPermission(target, name);
            else if (grant)
            {
                _shared.CreateGroup(target);
                _shared.GrantGroupPermission(target, name, _plugin);
            }
            else
                _shared.RevokeGroupPermission(target, name);
            return true;
        }

        internal bool SetMember(string userId, string group, bool add)
        {
            if (_shared.UserHasGroup(userId, group) == add)
                return false;
            if (add)
            {
                _shared.CreateGroup(group);
                _shared.AddUserGroup(userId, group);
            }
            else
                _shared.RemoveUserGroup(userId, group);
            return true;
        }

        internal string Describe() => _shared.Describe();
    }

    /// <summary>
    /// Тексти всіх мов гри лежать усередині мода. Мова береться з гри гравця.
    /// Файл HarmonyConfig/Kits/lang/uk.json (або іншої мови) замінює лише ті рядки, які в ньому є.
    /// </summary>
    internal class Lang
    {
        private const string English = "en";
        private readonly Dictionary<string, Dictionary<string, string>> _languages = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        internal void Load()
        {
            Assembly assembly = typeof(Lang).Assembly;
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if (!name.StartsWith("lang/", StringComparison.Ordinal))
                    continue;
                using (StreamReader reader = new StreamReader(assembly.GetManifestResourceStream(name)))
                    _languages[name.Substring(5)] = JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd());
            }

            string folder = Path.Combine(Storage.Root, "lang");
            Directory.CreateDirectory(folder);
            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                Dictionary<string, string> custom = Storage.Read<Dictionary<string, string>>(Path.Combine("lang", Path.GetFileName(file)));
                if (custom == null)
                    continue;

                string language = Path.GetFileNameWithoutExtension(file);
                if (!_languages.TryGetValue(language, out Dictionary<string, string> texts))
                    texts = _languages[language] = new Dictionary<string, string>();
                foreach (KeyValuePair<string, string> pair in custom)
                    texts[pair.Key] = pair.Value;
            }
        }

        internal string GetMessage(string key, ulong playerId)
        {
            string language = BasePlayer.FindByID(playerId)?.net?.connection?.info?.GetString("global.language", English) ?? English;

            if (_languages.TryGetValue(language, out Dictionary<string, string> texts) && texts.TryGetValue(key, out string text))
                return text;
            return _languages[English].TryGetValue(key, out text) ? text : key;
        }
    }

    /// <summary>
    /// Картинки меню. Сервер завантажує їх один раз і роздає гравцям сам;
    /// поки картинка не готова, гра гравця бере її за посиланням.
    /// </summary>
    internal static class Images
    {
        private const int MaxBytes = 2 * 1024 * 1024;
        private static readonly Dictionary<string, string> Urls = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> Stored = new Dictionary<string, string>();

        internal static void Add(string name, string url)
        {
            Stored.Remove(name);
            Urls.Remove(name);

            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return;

            Urls[name] = url;
            ServerMgr.Instance.StartCoroutine(Download(name, url));
        }

        /// <summary>Номер картинки у сховищі гри, посилання, або порожній рядок.</summary>
        internal static string Get(string name)
        {
            if (Stored.TryGetValue(name, out string id))
                return id;
            return Urls.TryGetValue(name, out string url) ? url : string.Empty;
        }

        private static IEnumerator Download(string name, string url)
        {
            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                request.timeout = 30;
                yield return request.SendWebRequest();

                byte[] data = request.result == UnityWebRequest.Result.Success ? request.downloadHandler.data : null;
                if (data == null || data.Length > MaxBytes || !IsImage(data))
                {
                    Debug.LogWarning($"[Kits] Image {url} was not loaded: {request.error ?? "not a PNG or JPG up to 2 MB"}");
                    yield break;
                }

                // Поки вантажили, посилання могли змінити
                if (CommunityEntity.ServerInstance == null || !Urls.TryGetValue(name, out string current) || current != url)
                    yield break;

                Stored[name] = FileStorage.server.Store(CommunityEntity.ServerInstance.net.ID, Slot(name), FileStorage.Type.png, data).ToString();
            }
        }

        private static bool IsImage(byte[] d) =>
            d.Length > 8 && ((d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47) || (d[0] == 0xFF && d[1] == 0xD8));

        /// <summary>Постійне місце у сховищі гри для кожної назви (FNV-1a).</summary>
        private static ulong Slot(string name)
        {
            ulong hash = 14695981039346656037UL;
            foreach (char c in "kits/" + name)
                hash = unchecked((hash ^ c) * 1099511628211UL);
            return hash;
        }
    }

    /// <summary>Перевірка, чи має гравець платний скін або предмет. В uMod це робив плагін PlayerDLCAPI.</summary>
    internal static class Ownership
    {
        private static Dictionary<ulong, List<int>> _definitions;

        internal static bool OwnsSkin(BasePlayer player, ulong skin)
        {
            if (!player.blueprints || !player.blueprints.steamInventory)
                return false;

            // Вбудовані скіни гри мають малі номери, скіни з майстерні мають номер файлу Steam
            if (skin <= int.MaxValue && ItemSkinDirectory.FindByInventoryDefinitionId((int)skin).id == (int)skin)
                return player.blueprints.CheckSkinOwnership((int)skin, player);

            if (_definitions == null || _definitions.Count == 0)
                _definitions = LoadDefinitions();

            // Скіна немає серед товарів Steam, отже він не платний
            return !_definitions.TryGetValue(skin, out List<int> ids) || ids.Any(id => player.blueprints.CheckSkinOwnership(id, player));
        }

        private static Dictionary<ulong, List<int>> LoadDefinitions()
        {
            Dictionary<ulong, List<int>> result = new Dictionary<ulong, List<int>>();
            void Add(ulong key, int id)
            {
                if (key == 0UL)
                    return;
                if (!result.TryGetValue(key, out List<int> ids))
                    result[key] = ids = new List<int>();
                if (!ids.Contains(id))
                    ids.Add(id);
            }

            var items = PlatformService.Instance?.ItemDefinitions;
            if (items == null)
                return result;

            foreach (var item in items)
            {
                Add(item.WorkshopId, item.DefinitionId);
                Add(item.WorkshopDownload, item.DefinitionId);
            }
            return result;
        }

        /// <summary>Якщо предмет є платним виглядом звичайного і гравець його не має, повертає звичайний.</summary>
        internal static int RedirectIfNotOwned(BasePlayer player, int itemId)
        {
            ItemDefinition item = ItemManager.FindItemDefinition(itemId);
            if (item == null || item.isRedirectOf == null)
                return itemId;

            bool owned = true;
            if (item.steamItem != null)
                owned = player.blueprints.CheckSkinOwnership(item.steamItem.id, player);
            else if (item.steamDlc != null)
                owned = item.steamDlc.HasLicense(player);

            return owned ? itemId : item.isRedirectOf.itemid;
        }
    }

    /// <summary>Поля гри, закриті для модів.</summary>
    internal static class GameFields
    {
        internal static readonly AccessTools.FieldRef<Item, float> Condition = AccessTools.FieldRefAccess<Item, float>("_condition");
        internal static readonly AccessTools.FieldRef<Item, float> MaxCondition = AccessTools.FieldRefAccess<Item, float>("_maxCondition");
        internal static readonly AccessTools.FieldRef<ItemContainer, List<ItemSlot>> AvailableSlots = AccessTools.FieldRefAccess<ItemContainer, List<ItemSlot>>("availableSlots");

        /// <summary>Справжній гравець, а не NPC: номери Steam починаються з цього числа.</summary>
        internal static bool IsSteamId(this ulong id) => id > 76561197960265728UL;
    }

    /// <summary>Словник, який для відсутнього ключа повертає порожнє значення, як Hash в uMod.</summary>
    public class Hash<TKey, TValue> : Dictionary<TKey, TValue>
    {
        public new TValue this[TKey key]
        {
            get => TryGetValue(key, out TValue value) ? value : default;
            set => base[key] = value;
        }
    }

    /// <summary>Версія у файлі налаштувань, у тому самому вигляді, що й в uMod.</summary>
    public struct VersionNumber
    {
        public int Major;
        public int Minor;
        public int Patch;

        public VersionNumber(int major, int minor, int patch)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
        }

        private long Order => Major * 1000000000L + Minor * 100000L + Patch;

        public static bool operator <(VersionNumber a, VersionNumber b) => a.Order < b.Order;
        public static bool operator >(VersionNumber a, VersionNumber b) => a.Order > b.Order;

        public override string ToString() => $"{Major}.{Minor}.{Patch}";
    }
}
