using Oxide.Core.Libraries.Covalence;
using Oxide.Plugins;
using System;
using System.Linq;

namespace Oxide.Game.Rust
{
    public static class RustCore
    {
        public static BasePlayer FindPlayerById(ulong id) => BasePlayer.FindByID(id) ?? BasePlayer.FindSleeping(id);
        public static BasePlayer FindPlayerByIdString(string id) => ulong.TryParse(id, out ulong number) ? FindPlayerById(number) : null;
        public static BasePlayer FindPlayerByName(string name) => FindPlayer(name);

        /// <summary>SteamID, IP-адреса, точне імʼя або його частина.</summary>
        public static BasePlayer FindPlayer(string text)
        {
            if (string.IsNullOrEmpty(text))
                return null;
            if (text.IsSteamId())
                return FindPlayerByIdString(text);
            BasePlayer[] all = BasePlayer.allPlayerList.Where(p => p && p.displayName != null).ToArray();
            return all.FirstOrDefault(p => p.displayName.Equals(text, StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(p => p.displayName.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                ?? all.FirstOrDefault(p => p.net?.connection?.ipaddress?.Split(':')[0] == text);
        }
    }
}

namespace Oxide.Game.Rust.Libraries
{
    internal static class Placeholder { }
}

namespace Oxide.Game.Rust.Libraries.Covalence
{
    /// <summary>Сама консоль сервера, коли відповідати нікому: текст іде в журнал.</summary>
    public sealed class RustConsolePlayer : ConsolePlayer
    {
        public RustConsolePlayer() : base(null) { }
    }
}
