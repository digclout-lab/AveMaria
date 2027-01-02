using RustServerManager.Mods;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Oxide.Core.Configuration;
using Oxide.Core.Libraries;
using Oxide.Core.Plugins;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace RustServerManager.Mods
{
    /// <summary>Файли: HarmonyConfig/[мод] поруч із RustDedicated.exe.</summary>
    internal static class Storage
    {
        internal static readonly string Server = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        internal static readonly string Shared = Path.Combine(Server, "HarmonyConfig");
        internal static string Root => Path.Combine(Shared, Host.Plugin.Name);
        internal static string Data => Path.Combine(Root, "data");

        internal static string ReadText(string name)
        {
            string path = Path.Combine(Root, name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        internal static void WriteText(string name, string text) => Write(Path.Combine(Root, name), text);

        /// <summary>Спершу тимчасовий файл: збій під час запису не зіпсує старий.</summary>
        internal static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, text);
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }

        /// <summary>Під час першого запуску копіює налаштування й дані такого самого плагіна uMod.</summary>
        internal static void ImportFromOxide(string name)
        {
            if (Directory.Exists(Root))
                return;
            Directory.CreateDirectory(Data);
            Import(Path.Combine("oxide", "config", name + ".json"), Path.Combine(Root, "config.json"));
            Import(Path.Combine("oxide", "data", name + ".json"), Path.Combine(Data, name + ".json"));

            // Плагіни, які тримають дані не під своєю назвою
            foreach (string extra in name == "Clans" ? new[] { "clan_data" } : name == "Vanish" ? new[] { "VanishPlayers" } : name == "Backpacks" ? new[] { "BackpacksCapacity" } : new string[0])
                Import(Path.Combine("oxide", "data", extra + ".json"), Path.Combine(Data, extra + ".json"));

            string folder = Path.Combine(Server, "oxide", "data", name);
            if (!Directory.Exists(folder))
                return;
            foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                Import(file, Path.Combine(Data, name, file.Substring(folder.Length + 1)));
        }

        private static void Import(string from, string to)
        {
            string source = Path.Combine(Server, from);
            if (!File.Exists(source))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(source, to);
            Debug.Log($"[{Host.Plugin.Name}] Imported {source.Substring(Server.Length + 1)}");
        }
    }
}

namespace Oxide.Core
{
    public static class Interface
    {
        public static OxideMod Oxide { get; } = new OxideMod();
        public static OxideMod uMod => Oxide;

        public static object CallHook(string hook, params object[] args) => Bus.Broadcast(hook, args);
        public static object Call(string hook, params object[] args) => Bus.Broadcast(hook, args);
        public static T Call<T>(string hook, params object[] args) => Plugin.Cast<T>(Bus.Broadcast(hook, args));
        public static object CallDeprecatedHook(string old, string hook, DateTime expires, params object[] args) => Bus.Broadcast(old, args);
        public static OxideMod GetMod() => Oxide;
    }

    public sealed class OxideMod
    {
        public DataFileSystem DataFileSystem { get; } = new DataFileSystem(null);
        public PluginManager RootPluginManager { get; } = new PluginManager();
        public string RootDirectory => Storage.Server;
        public string InstanceDirectory => Storage.Root;
        public string DataDirectory => Storage.Data;
        public string ConfigDirectory => Storage.Root;
        public string LangDirectory => Path.Combine(Storage.Root, "lang");
        public string LogDirectory => Path.Combine(Storage.Root, "logs");
        public bool IsShuttingDown => ServerMgr.Instance == null || Rust.Application.isQuitting;
        public float Now => Time.realtimeSinceStartup;

        public T GetLibrary<T>(string name = null) where T : Library => Library.Find<T>();
        public object CallHook(string hook, params object[] args) => Bus.Broadcast(hook, args);
        public object CallDeprecatedHook(string old, string hook, DateTime expires, params object[] args) => Bus.Broadcast(old, args);
        public void NextTick(Action action) => Runner.NextTick(action);
        public void LogInfo(string text, params object[] args) => Debug.Log(Text(text, args));
        public void LogDebug(string text, params object[] args) => Debug.Log(Text(text, args));
        public void LogWarning(string text, params object[] args) => Debug.LogWarning(Text(text, args));
        public void LogError(string text, params object[] args) => Debug.LogError(Text(text, args));
        public void LogException(string text, Exception e) => Debug.LogError($"[{Host.Plugin?.Name}] {text}: {e}");

        /// <summary>Перезавантажити мод уміє лише команда гри.</summary>
        public bool ReloadPlugin(string name)
        {
            Runner.NextTick(() => ConsoleSystem.Run(ConsoleSystem.Option.Server, "harmony.load " + name));
            return true;
        }

        public bool UnloadPlugin(string name)
        {
            Runner.NextTick(() => ConsoleSystem.Run(ConsoleSystem.Option.Server, "harmony.unload " + name));
            return true;
        }

        private static string Text(string text, object[] args) =>
            $"[{Host.Plugin?.Name}] {(args == null || args.Length == 0 ? text : string.Format(text, args))}";
    }

    public static class Random
    {
        private static readonly System.Random Source = new System.Random();
        public static int Range(int max) => Source.Next(max);
        public static int Range(int min, int max) => Source.Next(min, max);
        public static double Range(double min, double max) => min + Source.NextDouble() * (max - min);
    }

    public static class Utility
    {
        public static string GetFileNameWithoutExtension(string path) => Path.GetFileNameWithoutExtension(path);
        public static string GetDirectoryName(string path) => Path.GetDirectoryName(path);
        public static string CleanPath(string path) => path?.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        public static T ConvertFromJson<T>(string json) => JsonConvert.DeserializeObject<T>(json);
        public static string ConvertToJson(object value, bool indented = false) => JsonConvert.SerializeObject(value, indented ? Formatting.Indented : Formatting.None);
    }

    public sealed class PluginManager
    {
        public IEnumerable<Plugin> GetPlugins() => Bus.Plugins;
        public Plugin GetPlugin(string name) => Bus.Find(name);
    }

    /// <summary>Версія у файлі налаштувань має той самий вигляд, що й в uMod.</summary>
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

        internal static VersionNumber Parse(string text)
        {
            int[] parts = (text ?? "0").Split('.').Select(p => int.TryParse(p, out int n) ? n : 0).Concat(new[] { 0, 0, 0 }).Take(3).ToArray();
            return new VersionNumber(parts[0], parts[1], parts[2]);
        }

        private long Order => Major * 1000000000000L + Minor * 1000000L + Patch;

        public static bool operator ==(VersionNumber a, VersionNumber b) => a.Order == b.Order;
        public static bool operator !=(VersionNumber a, VersionNumber b) => a.Order != b.Order;
        public static bool operator <(VersionNumber a, VersionNumber b) => a.Order < b.Order;
        public static bool operator >(VersionNumber a, VersionNumber b) => a.Order > b.Order;
        public static bool operator <=(VersionNumber a, VersionNumber b) => a.Order <= b.Order;
        public static bool operator >=(VersionNumber a, VersionNumber b) => a.Order >= b.Order;
        public override bool Equals(object other) => other is VersionNumber v && v == this;
        public override int GetHashCode() => Order.GetHashCode();
        public override string ToString() => $"{Major}.{Minor}.{Patch}";
    }

    public sealed class DataFileSystem
    {
        private readonly string _root;
        private readonly Dictionary<string, DynamicConfigFile> _files = new Dictionary<string, DynamicConfigFile>();

        public DataFileSystem(string root) => _root = root;

        public string Directory => _root ?? Storage.Data;

        private string PathOf(string name)
        {
            string folder = FolderOf(name);
            string path = Path.GetFullPath(Path.Combine(folder, name.Replace('\\', '/') + ".json"));
            if (!path.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Data file must stay inside the data folder: " + name);
            return path;
        }

        /// <summary>В uMod папка даних спільна. Тут вона в кожного мода своя, крім збережених будівель CopyPaste: їх читають інші моди.</summary>
        private string FolderOf(string name)
        {
            string first = name.Replace('\\', '/').Split('/')[0];
            return _root == null && first.Equals("copypaste", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Storage.Shared, "CopyPaste", "data")
                : Directory;
        }

        public DynamicConfigFile GetFile(string name)
        {
            if (!_files.TryGetValue(name, out DynamicConfigFile file))
                _files[name] = file = new DynamicConfigFile(PathOf(name));
            return file;
        }

        public DynamicConfigFile GetDatafile(string name)
        {
            DynamicConfigFile file = GetFile(name);
            if (file.Exists())
                file.Load();
            else
                file.Save();
            return file;
        }

        public bool ExistsDatafile(string name) => File.Exists(PathOf(name));
        public void SaveDatafile(string name) => GetFile(name).Save();
        public T ReadObject<T>(string name) => GetFile(name).ReadObject<T>();
        public void WriteObject<T>(string name, T value, bool sync = false) => GetFile(name).WriteObject(value, sync);

        public void DeleteDataFile(string name)
        {
            _files.Remove(name);
            File.Delete(PathOf(name));
        }

        /// <summary>Якщо папки немає, кидає виняток, як в uMod: RaidableBases за ним розуміє, що це перший запуск.</summary>
        public string[] GetFiles(string path = "", string pattern = "*") => System.IO.Directory.GetFiles(Path.Combine(FolderOf(path), path), pattern);
    }
}

namespace Oxide.Core.Configuration
{
    /// <summary>Словники без точного типу читаються як звичайні значення .NET, а не обʼєкти JSON.</summary>
    public sealed class KeyValuesConverter : JsonConverter
    {
        public override bool CanWrite => false;
        public override bool CanConvert(Type type) => type == typeof(Dictionary<string, object>) || type == typeof(List<object>);
        public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer) => DynamicConfigFile.Plain(JToken.Load(reader));
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) => throw new NotSupportedException();
    }

    /// <summary>Файл JSON, який можна читати як обʼєкт або як вкладені словники.</summary>
    public class DynamicConfigFile : IEnumerable<KeyValuePair<string, object>>
    {
        private Dictionary<string, object> _values = new Dictionary<string, object>();

        public JsonSerializerSettings Settings { get; set; } = new JsonSerializerSettings();
        public string Filename { get; }

        public DynamicConfigFile(string filename) => Filename = filename;

        public static string SanitizeName(string name) => name?.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

        public bool Exists(string filename = null) => File.Exists(filename ?? Filename);

        public void Load(string filename = null) =>
            _values = (Dictionary<string, object>)Plain(JObject.Parse(File.ReadAllText(filename ?? Filename)));

        public void Save(string filename = null) => Storage.Write(filename ?? Filename, JsonConvert.SerializeObject(_values, Formatting.Indented, Settings));

        public T ReadObject<T>(string filename = null)
        {
            string path = filename ?? Filename;
            if (File.Exists(path))
            {
                try
                {
                    return JsonConvert.DeserializeObject<T>(File.ReadAllText(path), Settings);
                }
                catch (JsonException e)
                {
                    // Зіпсований файл відкладаємо, щоб наступне збереження його не затерло
                    string backup = path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad";
                    File.Copy(path, backup, true);
                    Debug.LogWarning($"[{Host.Plugin?.Name}] {Path.GetFileName(path)} could not be read as {typeof(T).Name}, a copy was saved to {backup}: {e.Message}");
                    throw;
                }
            }

            T value = Activator.CreateInstance<T>();
            WriteObject(value, false, path);
            return value;
        }

        public void WriteObject<T>(T value, bool sync = false, string filename = null)
        {
            string text = JsonConvert.SerializeObject(value, Formatting.Indented, Settings);
            Storage.Write(filename ?? Filename, text);
            if (sync && JToken.Parse(text) is JObject json)
                _values = (Dictionary<string, object>)Plain(json);
        }

        public void Clear() => _values.Clear();
        public void Remove(string key) => _values.Remove(key);
        public Dictionary<string, object> ToDictionary() => new Dictionary<string, object>(_values);

        public object this[string key]
        {
            get => _values.TryGetValue(key, out object value) ? value : null;
            set => _values[key] = value;
        }

        public object this[string key, string inner]
        {
            get => Get(key, inner);
            set => Set(key, inner, value);
        }

        public object this[string key, string inner, string last]
        {
            get => Get(key, inner, last);
            set => Set(key, inner, last, value);
        }

        public object Get(params string[] path)
        {
            object current = _values;
            foreach (string key in path)
                if (!(current is Dictionary<string, object> map) || !map.TryGetValue(key, out current))
                    return null;
            return current;
        }

        public T Get<T>(params string[] path) => ConvertValue<T>(Get(path));

        /// <summary>Останнє значення записується за шляхом із попередніх.</summary>
        public void Set(params object[] pathAndValue)
        {
            Dictionary<string, object> map = _values;
            for (int i = 0; i < pathAndValue.Length - 2; i++)
            {
                string key = (string)pathAndValue[i];
                if (!(map.TryGetValue(key, out object next) && next is Dictionary<string, object> inner))
                    map[key] = inner = new Dictionary<string, object>();
                map = inner;
            }
            map[(string)pathAndValue[pathAndValue.Length - 2]] = pathAndValue[pathAndValue.Length - 1];
        }

        public T ConvertValue<T>(object value) => value == null ? default : value is T same ? same : JToken.FromObject(value).ToObject<T>();
        public object ConvertValue(object value, Type type) => value == null ? null : JToken.FromObject(value).ToObject(type);

        internal static object Plain(JToken token)
        {
            switch (token)
            {
                case JObject map:
                    return map.Properties().ToDictionary(p => p.Name, p => Plain(p.Value));
                case JArray list:
                    return list.Select(Plain).ToList();
                case JValue value when value.Value is long number && number >= int.MinValue && number <= int.MaxValue:
                    return (int)number;
                case JValue value:
                    return value.Value;
                default:
                    return null;
            }
        }

        public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _values.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _values.GetEnumerator();
    }
}
