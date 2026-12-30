using Oxide.Core.Libraries.Covalence;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Oxide.Plugins
{
    /// <summary>Доповнення, які плагіни звикли мати від uMod.</summary>
    public static class GameExtensions
    {
        /// <summary>Справжній гравець, а не NPC: номери Steam починаються з цього числа.</summary>
        public static bool IsSteamId(this ulong id) => id > 76561197960265728UL;
        public static bool IsSteamId(this string id) => ulong.TryParse(id, out ulong number) && number.IsSteamId();

        /// <summary>У старіших версіях гри userID був обгорткою з методом Get.</summary>
        public static ulong Get(this ulong id) => id;
        public static bool IsNullOrEmpty(this string text) => string.IsNullOrEmpty(text);

        /// <summary>У новій грі прапорці змінюються через StartSetFlags.</summary>
        public static void SetFlag(this BaseEntity entity, BaseEntity.Flags flag, bool value, bool recursive = false, bool networkupdate = true)
        {
            using (BaseEntity.FlagsUpdateScope scope = entity.StartSetFlags(networkupdate ? BaseEntity.FlagsUpdateMode.SendNetworkUpdate : BaseEntity.FlagsUpdateMode.Local))
                scope.Set(flag, value, recursive);
        }

        extension(BasePlayer player)
        {
            /// <summary>Поле, яке uMod додає в код гри.</summary>
            public IPlayer IPlayer => player ? Players.Get(player.UserIDString) : null;
        }
    }
}

namespace Oxide.Core
{
    public static class ExtensionMethods
    {
        public static string Truncate(this string text, int max) => text == null || text.Length <= max ? text : text.Substring(0, max) + " ...";

        /// <summary>Перелік для речення: «a, b and c».</summary>
        public static string ToSentence<T>(this IEnumerable<T> items)
        {
            string[] words = items.Select(i => i?.ToString()).ToArray();
            return words.Length < 2 ? words.FirstOrDefault() : string.Join(", ", words.Take(words.Length - 1)) + " and " + words[words.Length - 1];
        }

        public static bool Contains<T>(this T[] items, T value) => Array.IndexOf(items, value) >= 0;
        public static string TitleCase(this string text) => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.Contains("_") ? text.Replace('_', ' ') : text);

        public static T Sample<T>(this T[] items) => items[UnityEngine.Random.Range(0, items.Length)];
    }
}
