using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Oxide.Game.Rust.Cui
{
    /// <summary>Меню на екрані гравця. Назви полів JSON задає клієнт Rust.</summary>
    public static class CuiHelper
    {
        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            DefaultValueHandling = DefaultValueHandling.Ignore,
            NullValueHandling = NullValueHandling.Ignore,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            Culture = System.Globalization.CultureInfo.InvariantCulture
        };

        public static string GetGuid() => Guid.NewGuid().ToString("N");

        public static string ToJson(List<CuiElement> elements, bool format = false) =>
            JsonConvert.SerializeObject(elements, format ? Formatting.Indented : Formatting.None, Settings).Replace("\\n", "\n");

        public static List<CuiElement> FromJson(string json) => JsonConvert.DeserializeObject<List<CuiElement>>(json);

        public static bool AddUi(BasePlayer player, List<CuiElement> elements) => AddUi(player, ToJson(elements));

        public static bool AddUi(BasePlayer player, string json) =>
            player?.net?.connection != null && AveMaria.Mods.Host.Plugin?.CallOwn("CanUseUI", player, json) == null && Send(player, "AddUI", json);

        public static bool AddUi(List<Network.Connection> players, string json)
        {
            CommunityEntity.ServerInstance.ClientRPC(RpcTarget.Players("AddUI", players), json);
            return true;
        }

        public static bool DestroyUi(BasePlayer player, string name) => player?.net?.connection != null && Send(player, "DestroyUI", name);

        private static bool Send(BasePlayer player, string function, string text)
        {
            CommunityEntity.ServerInstance.ClientRPC(RpcTarget.Player(function, player.net.connection), text);
            return true;
        }

        public static void SetColor(this ICuiColor element, Color color) => element.Color = FormattableString.Invariant($"{color.r} {color.g} {color.b} {color.a}");
        public static Color GetColor(this ICuiColor element) => ColorEx.Parse(element.Color);
    }

    public class CuiElementContainer : List<CuiElement>
    {
        public string Add(CuiButton button, string parent = "Hud", string name = null, string destroyUi = null)
        {
            name = Add(name, parent, destroyUi, button.FadeOut, button.Button, button.RectTransform);
            if (!string.IsNullOrEmpty(button.Text.Text))
                Add(null, name, null, button.FadeOut, button.Text, new CuiRectTransformComponent());
            return name;
        }

        public string Add(CuiLabel label, string parent = "Hud", string name = null, string destroyUi = null) =>
            Add(name, parent, destroyUi, label.FadeOut, label.Text, label.RectTransform);

        public string Add(CuiPanel panel, string parent = "Hud", string name = null, string destroyUi = null) =>
            Add(name, parent, destroyUi, panel.FadeOut, panel.Image, panel.RawImage, panel.RectTransform,
                panel.CursorEnabled ? new CuiNeedsCursorComponent() : null, panel.KeyboardEnabled ? new CuiNeedsKeyboardComponent() : null);

        private string Add(string name, string parent, string destroyUi, float fadeOut, params ICuiComponent[] components)
        {
            CuiElement element = new CuiElement { Name = name ?? CuiHelper.GetGuid(), Parent = parent, DestroyUi = destroyUi, FadeOut = fadeOut };
            element.Components.AddRange(components.Where(c => c != null));
            Add(element);
            return element.Name;
        }

        public string ToJson() => CuiHelper.ToJson(this);
        public override string ToString() => ToJson();
    }

    public class CuiButton
    {
        public CuiButtonComponent Button { get; } = new CuiButtonComponent();
        public CuiRectTransformComponent RectTransform { get; } = new CuiRectTransformComponent();
        public CuiTextComponent Text { get; } = new CuiTextComponent();
        public float FadeOut { get; set; }
    }

    public class CuiPanel
    {
        public CuiImageComponent Image { get; set; } = new CuiImageComponent();
        public CuiRawImageComponent RawImage { get; set; }
        public CuiRectTransformComponent RectTransform { get; } = new CuiRectTransformComponent();
        public bool CursorEnabled { get; set; }
        public bool KeyboardEnabled { get; set; }
        public float FadeOut { get; set; }
    }

    public class CuiLabel
    {
        public CuiTextComponent Text { get; } = new CuiTextComponent();
        public CuiRectTransformComponent RectTransform { get; } = new CuiRectTransformComponent();
        public float FadeOut { get; set; }
    }

    public class CuiElement
    {
        [JsonProperty("name")] public string Name { get; set; } = CuiHelper.GetGuid();
        [JsonProperty("parent")] public string Parent { get; set; }
        [JsonProperty("destroyUi")] public string DestroyUi { get; set; }
        [JsonProperty("components")] public List<ICuiComponent> Components { get; } = new List<ICuiComponent>();
        [JsonProperty("fadeOut")] public float FadeOut { get; set; }
        [JsonProperty("update")] public bool Update { get; set; }
    }

    [JsonConverter(typeof(ComponentConverter))]
    public interface ICuiComponent
    {
        [JsonProperty("type")] string Type { get; }
    }

    public interface ICuiColor
    {
        string Color { get; set; }
    }

    /// <summary>Частини, спільні для того, що видно на екрані.</summary>
    public abstract class CuiVisual : ICuiColor
    {
        [JsonProperty("color")] public string Color { get; set; }
        [JsonProperty("fadeIn")] public float FadeIn { get; set; }
        [JsonProperty("placeholderParentId")] public string PlaceholderParentId { get; set; }
    }

    public class CuiTextComponent : CuiVisual, ICuiComponent
    {
        public string Type => "UnityEngine.UI.Text";
        [JsonProperty("text")] public string Text { get; set; }
        [JsonProperty("fontSize")] public int FontSize { get; set; }
        [JsonProperty("font")] public string Font { get; set; }
        [JsonProperty("align"), JsonConverter(typeof(StringEnumConverter))] public TextAnchor Align { get; set; }
        [JsonProperty("verticalOverflow"), JsonConverter(typeof(StringEnumConverter))] public VerticalWrapMode VerticalOverflow { get; set; }
    }

    public class CuiImageComponent : CuiVisual, ICuiComponent
    {
        public string Type => "UnityEngine.UI.Image";
        [JsonProperty("sprite")] public string Sprite { get; set; }
        [JsonProperty("material")] public string Material { get; set; }
        [JsonProperty("imagetype"), JsonConverter(typeof(StringEnumConverter))] public Image.Type ImageType { get; set; }
        [JsonProperty("fillCenter")] public bool? FillCenter { get; set; }
        [JsonProperty("png")] public string Png { get; set; }
        [JsonProperty("slice")] public string Slice { get; set; }
        [JsonProperty("itemid")] public int ItemId { get; set; }
        [JsonProperty("skinid")] public ulong SkinId { get; set; }
    }

    public class CuiRawImageComponent : CuiVisual, ICuiComponent
    {
        public string Type => "UnityEngine.UI.RawImage";
        [JsonProperty("sprite")] public string Sprite { get; set; }
        [JsonProperty("material")] public string Material { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
        [JsonProperty("png")] public string Png { get; set; }
        [JsonProperty("steamid")] public string SteamId { get; set; }
    }

    public class CuiButtonComponent : CuiVisual, ICuiComponent
    {
        public string Type => "UnityEngine.UI.Button";
        [JsonProperty("command")] public string Command { get; set; }
        [JsonProperty("close")] public string Close { get; set; }
        [JsonProperty("sprite")] public string Sprite { get; set; }
        [JsonProperty("material")] public string Material { get; set; }
        [JsonProperty("imagetype"), JsonConverter(typeof(StringEnumConverter))] public Image.Type ImageType { get; set; }
        [JsonProperty("normalColor")] public string NormalColor { get; set; }
        [JsonProperty("highlightedColor")] public string HighlightedColor { get; set; }
        [JsonProperty("pressedColor")] public string PressedColor { get; set; }
        [JsonProperty("selectedColor")] public string SelectedColor { get; set; }
        [JsonProperty("disabledColor")] public string DisabledColor { get; set; }
        [JsonProperty("colorMultiplier")] public float ColorMultiplier { get; set; }
        [JsonProperty("fadeDuration")] public float FadeDuration { get; set; }
    }

    public class CuiInputFieldComponent : CuiVisual, ICuiComponent
    {
        public string Type => "UnityEngine.UI.InputField";
        [JsonProperty("text")] public string Text { get; set; } = string.Empty;
        [JsonProperty("fontSize")] public int FontSize { get; set; }
        [JsonProperty("font")] public string Font { get; set; }
        [JsonProperty("align"), JsonConverter(typeof(StringEnumConverter))] public TextAnchor Align { get; set; }
        [JsonProperty("characterLimit")] public int CharsLimit { get; set; }
        [JsonProperty("command")] public string Command { get; set; }
        [JsonProperty("password")] public bool IsPassword { get; set; }
        [JsonProperty("readOnly")] public bool ReadOnly { get; set; }
        [JsonProperty("needsKeyboard")] public bool NeedsKeyboard { get; set; }
        [JsonProperty("hudMenuInput")] public bool HudMenuInput { get; set; }
        [JsonProperty("autofocus")] public bool Autofocus { get; set; }
        [JsonProperty("lineType"), JsonConverter(typeof(StringEnumConverter))] public InputField.LineType LineType { get; set; }
    }

    public class CuiOutlineComponent : ICuiComponent, ICuiColor
    {
        public string Type => "UnityEngine.UI.Outline";
        [JsonProperty("color")] public string Color { get; set; }
        [JsonProperty("distance")] public string Distance { get; set; }
        [JsonProperty("useGraphicAlpha")] public bool UseGraphicAlpha { get; set; }
    }

    public class CuiCountdownComponent : ICuiComponent
    {
        public string Type => "Countdown";
        [JsonProperty("endTime")] public float EndTime { get; set; }
        [JsonProperty("startTime")] public float StartTime { get; set; }
        [JsonProperty("step")] public float Step { get; set; }
        [JsonProperty("interval")] public float Interval { get; set; }
        [JsonProperty("timerFormat"), JsonConverter(typeof(StringEnumConverter))] public TimerFormat TimerFormat { get; set; }
        [JsonProperty("numberFormat")] public string NumberFormat { get; set; }
        [JsonProperty("destroyIfDone")] public bool? DestroyIfDone { get; set; }
        [JsonProperty("command")] public string Command { get; set; }
        [JsonProperty("fadeIn")] public float FadeIn { get; set; }
    }

    public enum TimerFormat { None, SecondsHundreth, MinutesSeconds, MinutesSecondsHundreth, HoursMinutes, HoursMinutesSeconds, HoursMinutesSecondsMilliseconds, HoursMinutesSecondsTenths, DaysHoursMinutes, DaysHoursMinutesSeconds, Custom }

    public class CuiNeedsCursorComponent : ICuiComponent
    {
        public string Type => "NeedsCursor";
    }

    public class CuiNeedsKeyboardComponent : ICuiComponent
    {
        public string Type => "NeedsKeyboard";
    }

    public class CuiRectTransform
    {
        [JsonProperty("anchormin")] public string AnchorMin { get; set; } = "0 0";
        [JsonProperty("anchormax")] public string AnchorMax { get; set; } = "1 1";
        [JsonProperty("offsetmin")] public string OffsetMin { get; set; } = "0 0";
        [JsonProperty("offsetmax")] public string OffsetMax { get; set; } = "0 0";
        [JsonProperty("rotation")] public float Rotation { get; set; }
        [JsonProperty("pivot")] public string Pivot { get; set; }
        [JsonProperty("setParent")] public string SetParent { get; set; }
        [JsonProperty("setTransformIndex")] public int? SetTransformIndex { get; set; }
    }

    public class CuiRectTransformComponent : CuiRectTransform, ICuiComponent
    {
        public string Type => "RectTransform";
    }

    public class CuiScrollViewComponent : ICuiComponent
    {
        public string Type => "UnityEngine.UI.ScrollView";
        [JsonProperty("contentTransform")] public CuiRectTransform ContentTransform { get; set; }
        [JsonProperty("horizontal")] public bool Horizontal { get; set; }
        [JsonProperty("vertical")] public bool Vertical { get; set; }
        [JsonProperty("movementType"), JsonConverter(typeof(StringEnumConverter))] public ScrollRect.MovementType MovementType { get; set; }
        [JsonProperty("elasticity")] public float Elasticity { get; set; }
        [JsonProperty("inertia")] public bool Inertia { get; set; }
        [JsonProperty("decelerationRate")] public float DecelerationRate { get; set; }
        [JsonProperty("scrollSensitivity")] public float ScrollSensitivity { get; set; }
        [JsonProperty("horizontalScrollbar")] public CuiScrollbar HorizontalScrollbar { get; set; }
        [JsonProperty("verticalScrollbar")] public CuiScrollbar VerticalScrollbar { get; set; }
        [JsonProperty("horizontalNormalizedPosition")] public float HorizontalNormalizedPosition { get; set; }
        [JsonProperty("verticalNormalizedPosition")] public float VerticalNormalizedPosition { get; set; }
    }

    public class CuiScrollbar
    {
        [JsonProperty("invert")] public bool Invert { get; set; }
        [JsonProperty("autoHide")] public bool AutoHide { get; set; }
        [JsonProperty("handleSprite")] public string HandleSprite { get; set; }
        [JsonProperty("size")] public float Size { get; set; }
        [JsonProperty("handleColor")] public string HandleColor { get; set; }
        [JsonProperty("highlightColor")] public string HighlightColor { get; set; }
        [JsonProperty("pressedColor")] public string PressedColor { get; set; }
        [JsonProperty("trackSprite")] public string TrackSprite { get; set; }
        [JsonProperty("trackColor")] public string TrackColor { get; set; }
    }

    /// <summary>Під час читання JSON тип компонента визначає поле type.</summary>
    internal sealed class ComponentConverter : JsonConverter
    {
        private static readonly Dictionary<string, Type> Types = typeof(ICuiComponent).Assembly.GetTypes()
            .Where(t => typeof(ICuiComponent).IsAssignableFrom(t) && !t.IsAbstract)
            .ToDictionary(t => ((ICuiComponent)Activator.CreateInstance(t)).Type);

        public override bool CanWrite => false;
        public override bool CanConvert(Type type) => type == typeof(ICuiComponent);
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) => throw new NotSupportedException();

        public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer)
        {
            JObject json = JObject.Load(reader);
            if (!Types.TryGetValue((string)json["type"] ?? "", out Type component))
                return null;
            object value = Activator.CreateInstance(component);
            serializer.Populate(json.CreateReader(), value);
            return value;
        }
    }
}
