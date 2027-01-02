using RustServerManager.Mods;
using Newtonsoft.Json;
using Oxide.Core.Libraries.Covalence;
using Oxide.Core.Plugins;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Oxide.Core.Libraries
{
    public abstract class Library
    {
        private static readonly Dictionary<Type, Library> All = new Dictionary<Type, Library>();

        internal static T Find<T>() where T : Library
        {
            if (!All.TryGetValue(typeof(T), out Library library))
                All[typeof(T)] = library = (Library)Activator.CreateInstance(typeof(T), true);
            return (T)library;
        }
    }

    /// <summary>
    /// Права, спільні для всіх модів: HarmonyConfig/permissions.json, команди perms.*.
    /// Група default діє для всіх, група admin для власників сервера (ownerid).
    /// </summary>
    public sealed class Permission : Library
    {
        private const string Key = "RustServerManager.Mods.Permissions";
        private const string Groups = "Groups", Users = "Users", Members = "Members", Known = "Known";
        private static string FilePath => Path.Combine(Storage.Shared, "permissions.json");

        // Лише типи .NET: ці самі словники бачать усі моди
        private readonly Dictionary<string, Dictionary<string, HashSet<string>>> _data;

        internal Permission()
        {
            _data = AppDomain.CurrentDomain.GetData(Key) as Dictionary<string, Dictionary<string, HashSet<string>>>;
            if (_data != null)
                return;

            if (File.Exists(FilePath))
            {
                try
                {
                    _data = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, HashSet<string>>>>(File.ReadAllText(FilePath));
                }
                catch (JsonException e)
                {
                    string backup = FilePath + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad";
                    File.Copy(FilePath, backup, true);
                    Debug.LogError($"[{Host.Plugin?.Name}] permissions.json is not valid JSON, a copy was saved to {backup}: {e.Message}");
                }
            }

            _data ??= new Dictionary<string, Dictionary<string, HashSet<string>>>();
            foreach (string part in new[] { Groups, Users, Members, Known })
                if (!_data.ContainsKey(part))
                    _data[part] = new Dictionary<string, HashSet<string>>();
            foreach (string group in new[] { "default", "admin" })
                if (!_data[Groups].ContainsKey(group))
                    _data[Groups][group] = new HashSet<string>();
            AppDomain.CurrentDomain.SetData(Key, _data);
        }

        private void Save() => Storage.Write(FilePath, JsonConvert.SerializeObject(_data.Where(p => p.Key != Known).ToDictionary(p => p.Key, p => p.Value), Formatting.Indented));

        public void RegisterPermission(string permission, Plugin owner)
        {
            if (string.IsNullOrEmpty(permission))
                return;
            if (!_data[Known].TryGetValue(owner.Name, out HashSet<string> set))
                _data[Known][owner.Name] = set = new HashSet<string>();
            set.Add(permission.ToLower());
        }

        public bool PermissionExists(string permission, Plugin owner = null)
        {
            permission = permission.ToLower();
            return owner == null ? _data[Known].Values.Any(set => set.Contains(permission)) : Has(Known, owner.Name, permission);
        }

        public string[] GetPermissions() => _data[Known].Values.SelectMany(set => set).Distinct().OrderBy(p => p).ToArray();

        public bool UserHasPermission(string userId, string permission)
        {
            if (string.IsNullOrEmpty(permission) || string.IsNullOrEmpty(userId))
                return false;
            if (userId == "server_console")
                return true;
            permission = permission.ToLower();
            return Has(Users, userId, permission) || GetUserGroups(userId).Any(group => Has(Groups, group, permission));
        }

        public bool GroupHasPermission(string group, string permission) => Has(Groups, group.ToLower(), permission.ToLower());
        public bool GroupsHavePermission(HashSet<string> groups, string permission) => groups.Any(group => GroupHasPermission(group, permission));

        /// <summary>Знаком * дають усі права мода: vanish.*</summary>
        private bool Has(string part, string key, string permission)
        {
            if (!_data[part].TryGetValue(key, out HashSet<string> set))
                return false;
            if (set.Contains(permission) || set.Contains("*"))
                return true;
            int dot = permission.IndexOf('.');
            return dot > 0 && set.Contains(permission.Substring(0, dot) + ".*");
        }

        public string[] GetUserGroups(string userId)
        {
            HashSet<string> groups = new HashSet<string> { "default" };
            if (_data[Members].TryGetValue(userId, out HashSet<string> own))
                groups.UnionWith(own);
            if (ulong.TryParse(userId, out ulong id) && ServerUsers.Is(id, ServerUsers.UserGroup.Owner))
                groups.Add("admin");
            return groups.ToArray();
        }

        public bool UserHasGroup(string userId, string group) => GetUserGroups(userId).Contains(group.ToLower());
        public bool UserExists(string userId) => _data[Users].ContainsKey(userId) || _data[Members].ContainsKey(userId);
        public bool UserHasAnyGroup(string userId) => GetUserGroups(userId).Length > 0;
        public bool GroupExists(string group) => !string.IsNullOrEmpty(group) && _data[Groups].ContainsKey(group.ToLower());
        public string[] GetGroups() => _data[Groups].Keys.ToArray();
        public int GetGroupRank(string group) => 0;
        public string GetGroupTitle(string group) => group;
        public string[] GetGroupPermissions(string group, bool parents = false) => List(Groups, group.ToLower());
        public string[] GetUserPermissions(string userId) => GetUserGroups(userId).SelectMany(g => List(Groups, g)).Concat(List(Users, userId)).Distinct().ToArray();
        private string[] List(string part, string key) => _data[part].TryGetValue(key, out HashSet<string> set) ? set.ToArray() : new string[0];

        /// <summary>Рядки «SteamID(імʼя)», як в uMod.</summary>
        public string[] GetPermissionUsers(string permission) => WithNames(_data[Users].Where(p => p.Value.Contains(permission.ToLower())));
        public string[] GetUsersInGroup(string group) => WithNames(_data[Members].Where(p => p.Value.Contains(group.ToLower())));
        public string[] GetPermissionGroups(string permission) => _data[Groups].Where(p => p.Value.Contains(permission.ToLower())).Select(p => p.Key).ToArray();
        private static string[] WithNames(IEnumerable<KeyValuePair<string, HashSet<string>>> users) => users.Select(p => $"{p.Key}({Players.NameOf(p.Key)})").ToArray();

        public bool CreateGroup(string group, string title = null, int rank = 0)
        {
            if (string.IsNullOrEmpty(group) || GroupExists(group))
                return false;
            _data[Groups][group.ToLower()] = new HashSet<string>();
            Save();
            Interface.CallHook("OnGroupCreated", group, title, rank);
            return true;
        }

        public bool RemoveGroup(string group)
        {
            if (!_data[Groups].Remove(group.ToLower()))
                return false;
            foreach (HashSet<string> member in _data[Members].Values)
                member.Remove(group.ToLower());
            Save();
            return true;
        }

        public void GrantUserPermission(string userId, string permission, Plugin owner)
        {
            if (Change(Users, userId, permission, true))
                Interface.CallHook("OnUserPermissionGranted", userId, permission.ToLower());
        }

        public void RevokeUserPermission(string userId, string permission)
        {
            if (Change(Users, userId, permission, false))
                Interface.CallHook("OnUserPermissionRevoked", userId, permission.ToLower());
        }

        public void GrantGroupPermission(string group, string permission, Plugin owner)
        {
            if (GroupExists(group) && Change(Groups, group.ToLower(), permission, true))
                Interface.CallHook("OnGroupPermissionGranted", group.ToLower(), permission.ToLower());
        }

        public void RevokeGroupPermission(string group, string permission)
        {
            if (Change(Groups, group.ToLower(), permission, false))
                Interface.CallHook("OnGroupPermissionRevoked", group.ToLower(), permission.ToLower());
        }

        public void AddUserGroup(string userId, string group)
        {
            if (GroupExists(group) && Change(Members, userId, group, true))
                Interface.CallHook("OnUserGroupAdded", userId, group.ToLower());
        }

        public void RemoveUserGroup(string userId, string group)
        {
            if (Change(Members, userId, group, false))
                Interface.CallHook("OnUserGroupRemoved", userId, group.ToLower());
        }

        private bool Change(string part, string key, string value, bool add)
        {
            value = value.ToLower();
            if (!_data[part].TryGetValue(key, out HashSet<string> set))
            {
                if (!add)
                    return false;
                _data[part][key] = set = new HashSet<string>();
            }
            if (!(add ? set.Add(value) : set.Remove(value)))
                return false;
            Save();
            return true;
        }

        internal string Describe()
        {
            StringBuilder text = new StringBuilder();
            foreach (KeyValuePair<string, HashSet<string>> mod in _data[Known].OrderBy(p => p.Key))
                text.AppendLine($"{mod.Key}: {string.Join(", ", mod.Value)}");
            foreach (string part in new[] { Groups, Users, Members })
                foreach (KeyValuePair<string, HashSet<string>> pair in _data[part])
                    text.AppendLine($"{(part == Groups ? "group" : part == Users ? "user" : "groups of")} {pair.Key}: {(pair.Value.Count == 0 ? "-" : string.Join(", ", pair.Value))}");
            return text.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// Тексти. Мова береться з гри гравця. Переклади лежать усередині мода,
    /// файл HarmonyConfig/[мод]/lang/uk.json замінює ті рядки, які в ньому є.
    /// </summary>
    public sealed class Lang : Library
    {
        private const string English = "en";
        private readonly Dictionary<string, Dictionary<string, string>> _languages = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private string _server = English;

        internal Lang()
        {
            Assembly assembly = typeof(Lang).Assembly;
            foreach (string name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("lang/", StringComparison.Ordinal)))
                using (StreamReader reader = new StreamReader(assembly.GetManifestResourceStream(name)))
                    Merge(name.Substring(5), JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd()), true);

            string folder = Path.Combine(Storage.Root, "lang");
            if (!Directory.Exists(folder))
                return;
            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                try
                {
                    Merge(Path.GetFileNameWithoutExtension(file), JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(file)), true);
                }
                catch (JsonException e)
                {
                    Debug.LogError($"[{Host.Plugin?.Name}] {file} is not valid JSON: {e.Message}");
                }
            }
        }

        private void Merge(string language, Dictionary<string, string> texts, bool replace)
        {
            if (texts == null)
                return;
            if (!_languages.TryGetValue(language, out Dictionary<string, string> known))
                _languages[language] = known = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> pair in texts)
                if (replace || !known.ContainsKey(pair.Key))
                    known[pair.Key] = pair.Value;
        }

        public void RegisterMessages(Dictionary<string, string> messages, Plugin plugin, string language = English) => Merge(language, messages, false);

        public string GetLanguage(string userId)
        {
            BasePlayer player = ulong.TryParse(userId, out ulong id) ? BasePlayer.FindByID(id) : null;
            return player?.net?.connection?.info?.GetString("global.language", _server) ?? _server;
        }

        public string GetMessage(string key, Plugin plugin, string userId = null)
        {
            string language = string.IsNullOrEmpty(userId) ? _server : GetLanguage(userId);
            foreach (string code in new[] { language, language.Split('-')[0], _server, English })
                if (_languages.TryGetValue(code, out Dictionary<string, string> texts) && texts.TryGetValue(key, out string text))
                    return text;
            return key;
        }

        public string GetMessageByLanguage(string key, Plugin plugin, string language = English) =>
            _languages.TryGetValue(language, out Dictionary<string, string> texts) && texts.TryGetValue(key, out string text) ? text : key;

        public Dictionary<string, string> GetMessages(string language, Plugin plugin) =>
            _languages.TryGetValue(language, out Dictionary<string, string> texts) ? new Dictionary<string, string>(texts) : null;

        public string[] GetLanguages(Plugin plugin = null) => _languages.Keys.ToArray();
        public string GetServerLanguage() => _server;
        public void SetServerLanguage(string language) => _server = language;
    }

    public enum RequestMethod { DELETE, GET, PATCH, POST, PUT }

    public sealed class WebRequests : Library
    {
        public void Enqueue(string url, string body, Action<int, string> callback, Plugin owner, RequestMethod method = RequestMethod.GET, Dictionary<string, string> headers = null, float timeout = 0f)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new ArgumentException("Only http and https addresses are allowed: " + url);
            Runner.Instance.StartCoroutine(Send(url, body, callback, method, headers, timeout));
        }

        private static IEnumerator Send(string url, string body, Action<int, string> callback, RequestMethod method, Dictionary<string, string> headers, float timeout)
        {
            using (UnityWebRequest request = new UnityWebRequest(url, method.ToString()))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                if (!string.IsNullOrEmpty(body))
                {
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                    request.SetRequestHeader("Content-Type", "application/x-www-form-urlencoded");
                }
                if (headers != null)
                    foreach (KeyValuePair<string, string> header in headers)
                        request.SetRequestHeader(header.Key, header.Value);
                request.timeout = Mathf.CeilToInt(timeout > 0f ? timeout : 30f);
                yield return request.SendWebRequest();
                Runner.Run(() => callback((int)request.responseCode, request.downloadHandler.text));
            }
        }
    }
}
