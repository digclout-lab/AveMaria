using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace KitsHarmony
{
    /// <summary>Меню на екрані гравця: перелік елементів, який розуміє клієнт Rust.</summary>
    public class CuiElementContainer
    {
        private readonly JArray _elements = new JArray();

        private void Add(string name, string parent, JObject component, string min, string max, bool cursor = false)
        {
            JArray components = new JArray
            {
                component,
                new JObject { ["type"] = "RectTransform", ["anchormin"] = min, ["anchormax"] = max, ["offsetmin"] = "0 0", ["offsetmax"] = "0 0" }
            };
            if (cursor)
                components.Add(new JObject { ["type"] = "NeedsCursor" });

            _elements.Add(new JObject { ["name"] = name, ["parent"] = parent, ["components"] = components });
        }

        private static string NewName() => Guid.NewGuid().ToString("N");

        public void Panel(string name, string parent, string color, string min, string max, string material = null, bool cursor = false)
        {
            JObject image = new JObject { ["type"] = "UnityEngine.UI.Image", ["color"] = color };
            if (!string.IsNullOrEmpty(material))
                image["material"] = material;
            Add(name ?? NewName(), parent, image, min, max, cursor);
        }

        public void Label(string parent, string text, int size, TextAnchor align, string min, string max, string color, bool bold) =>
            Add(NewName(), parent, new JObject
            {
                ["type"] = "UnityEngine.UI.Text",
                ["text"] = text ?? string.Empty,
                ["fontSize"] = size,
                ["font"] = bold ? "robotocondensed-bold.ttf" : "robotocondensed-regular.ttf",
                ["color"] = color,
                ["align"] = align.ToString()
            }, min, max);

        /// <summary>Невидима зона, що виконує команду. Тло й напис малюються окремо.</summary>
        public void Button(string parent, string color, string command, string min, string max) =>
            Add(NewName(), parent, new JObject { ["type"] = "UnityEngine.UI.Button", ["color"] = color, ["command"] = command }, min, max);

        public void Input(string parent, string command, int size, TextAnchor align, string min, string max, string color) =>
            Add(NewName(), parent, new JObject
            {
                ["type"] = "UnityEngine.UI.InputField",
                ["color"] = color,
                ["text"] = string.Empty,
                ["fontSize"] = size,
                ["align"] = align.ToString(),
                ["characterLimit"] = 300,
                ["command"] = command,
                ["needsKeyboard"] = true
            }, min, max);

        /// <param name="image">Номер картинки у сховищі сервера або посилання http(s).</param>
        public void Picture(string parent, string image, string min, string max)
        {
            if (string.IsNullOrEmpty(image))
                return;
            string kind = image.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "url" : "png";
            Add(NewName(), parent, new JObject { ["type"] = "UnityEngine.UI.RawImage", [kind] = image }, min, max);
        }

        public void Item(string parent, int itemId, ulong skin, string min, string max)
        {
            if (itemId == 0)
                return;
            Add(NewName(), parent, new JObject { ["type"] = "UnityEngine.UI.Image", ["itemid"] = itemId, ["skinid"] = skin }, min, max);
        }

        public string ToJson() => _elements.ToString(Formatting.None);
    }

    public static class CuiHelper
    {
        public static void AddUi(BasePlayer player, CuiElementContainer container) => Send(player, "AddUI", container.ToJson());

        public static void DestroyUi(BasePlayer player, string name) => Send(player, "DestroyUI", name);

        private static void Send(BasePlayer player, string function, string text)
        {
            if (player?.net?.connection != null)
                CommunityEntity.ServerInstance.ClientRPC(RpcTarget.Player(function, player.net.connection), text);
        }
    }
}
