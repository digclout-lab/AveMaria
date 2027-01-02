using Oxide.Core.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using UnityEngine;

namespace RustServerManager.Mods
{
    /// <summary>
    /// Картинки для меню. Плагіни uMod беруть їх у плагіна ImageLibrary; тут те саме вміє сама основа, тож окремий мод не потрібен.
    /// Картинка завантажується за адресою з налаштувань, гра роздає її гравцям зі свого сховища файлів.
    /// </summary>
    internal sealed class ImageStore : Plugin
    {
        internal const string PluginName = "ImageLibrary";
        internal static readonly ImageStore Instance = new ImageStore { Name = PluginName, Title = "Image Library", IsLoaded = true };

        private const int MaxBytes = 8 * 1024 * 1024;
        private readonly Dictionary<string, string> _ids = new Dictionary<string, string>();

        public override object CallHook(string hook, params object[] args)
        {
            switch (hook)
            {
                case "IsReady":
                    return true;
                case "HasImage":
                    return _ids.ContainsKey(Key(args));
                case "GetImage":
                    return _ids.TryGetValue(Key(args), out string id) ? id : null;
                case "AddImage": // адреса, назва, номер вигляду, що зробити після
                    Load((string)args[0], Key(args, 1), Find<Action>(args));
                    return true;
                case "ImportImageList": // хто просить, назва → адреса, номер вигляду, замінити, що зробити після
                    Import((Dictionary<string, string>)args[1], args.Length > 2 ? args[2] : 0UL, Find<Action>(args));
                    return true;
                default:
                    return null;
            }
        }

        private static string Key(object[] args, int from = 0) => Key(args[from] as string, args.Length > from + 1 ? args[from + 1] : 0UL);
        private static string Key(string name, object skin) => $"{name}|{(skin is Action || skin == null ? 0UL : Convert.ToUInt64(skin))}";
        private static T Find<T>(object[] args) where T : class => Array.Find(args, a => a is T) as T;

        private void Import(Dictionary<string, string> list, object skin, Action done)
        {
            int left = list.Count;
            if (left == 0)
                Runner.NextTick(() => done?.Invoke());
            foreach (var image in list)
                Load(image.Value, Key(image.Key, skin), () =>
                {
                    // Меню відкривається і тоді, коли якась картинка не завантажилась
                    if (--left == 0)
                        done?.Invoke();
                });
        }

        private void Load(string address, string key, Action done)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                byte[] bytes = null;
                string error = null;
                try
                {
                    bytes = Read(address);
                    if (!IsImage(bytes))
                        (bytes, error) = (null, "not a PNG or JPG image");
                }
                catch (Exception e)
                {
                    error = e.Message;
                }
                Runner.NextTick(() =>
                {
                    if (bytes != null && CommunityEntity.ServerInstance)
                        _ids[key] = FileStorage.server.StoreByCrc(CommunityEntity.ServerInstance.net.ID, FileStorage.Type.png, bytes).ToString();
                    else if (!string.IsNullOrEmpty(address))
                        Debug.LogWarning($"[{Host.Plugin?.Name}] Image {address}: {error}");
                    done?.Invoke();
                });
            });
        }

        private static byte[] Read(string address)
        {
            if (string.IsNullOrEmpty(address))
                throw new ArgumentException("empty address");
            // ServerRewards дає шляхи до власних файлів саме так
            if (address.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                address = address.Substring(7);
            if (!address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                // Файл поруч з налаштуваннями мода; інші файли сервера гравцям не віддаємо
                string path = Path.GetFullPath(address), root = Path.GetFullPath(Storage.Root) + Path.DirectorySeparatorChar;
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new UnauthorizedAccessException("the file must be inside " + root);
                return File.ReadAllBytes(path);
            }

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address);
            request.Timeout = request.ReadWriteTimeout = 20000;
            request.UserAgent = "Mozilla/5.0";
            using (WebResponse response = request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            using (MemoryStream memory = new MemoryStream())
            {
                byte[] buffer = new byte[16384];
                int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    memory.Write(buffer, 0, count);
                    if (memory.Length > MaxBytes)
                        throw new InvalidDataException("larger than 8 MB");
                }
                return memory.ToArray();
            }
        }

        private static bool IsImage(byte[] b) =>
            b != null && b.Length > 8 && (b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G' || b[0] == 0xFF && b[1] == 0xD8);
    }
}
