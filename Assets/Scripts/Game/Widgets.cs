using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DAW.Game
{
    /// <summary>Small helpers that build uGUI controls from code, so there are no prefabs to break.</summary>
    public static class UI
    {
        public static readonly Color Panel = new Color(0.05f, 0.04f, 0.11f, 0.86f);
        public static readonly Color Purple = new Color(0.55f, 0.25f, 0.95f);
        public static readonly Color Cyan = new Color(0.15f, 0.85f, 0.95f);
        public static readonly Color Blue = new Color(0.2f, 0.45f, 1f);
        public static readonly Color Red = new Color(0.95f, 0.25f, 0.3f);

        static Font font;
        static Sprite circle, square;

        public static Font Font => font != null ? font : font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        public static Sprite Square
        {
            get
            {
                if (square == null) square = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
                return square;
            }
        }

        static Sprite rounded;

        /// <summary>Rounded corners with a soft top-to-bottom shade, 9-sliced to any size.</summary>
        public static Sprite Rounded
        {
            get
            {
                if (rounded != null) return rounded;
                var t = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                    {
                        float dx = Mathf.Max(0, Mathf.Abs(x - 31.5f) - 8), dy = Mathf.Max(0, Mathf.Abs(y - 31.5f) - 8);
                        float shade = Mathf.Lerp(0.68f, 1f, y / 63f);
                        t.SetPixel(x, y, new Color(shade, shade, shade, Mathf.Clamp01(24f - Mathf.Sqrt(dx * dx + dy * dy))));
                    }
                t.Apply();
                return rounded = Sprite.Create(t, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100, 0,
                                               SpriteMeshType.FullRect, new Vector4(24, 24, 24, 24));
            }
        }

        public static Sprite Circle
        {
            get
            {
                if (circle != null) return circle;
                const int size = 128;
                var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float d = new Vector2(x - 63.5f, y - 63.5f).magnitude;
                        float alpha = Mathf.Clamp01(63.5f - d);
                        if (d < 56) alpha *= 0.62f;             // brighter rim
                        t.SetPixel(x, y, new Color(1, 1, 1, alpha));
                    }
                t.Apply();
                return circle = Sprite.Create(t, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            }
        }

        public static RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        public static RectTransform Stretch(string name, Transform parent)
        {
            var rect = Rect(name, parent, Vector2.zero, Vector2.zero, Vector2.zero);
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        public static Image Image(RectTransform rect, Color color, Sprite sprite = null, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite != null ? sprite : Square;
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        public static Text Label(Transform parent, string text, int size, Vector2 anchor, Vector2 position, Vector2 box,
                                 TextAnchor align = TextAnchor.MiddleCenter)
        {
            var label = Rect("Text", parent, anchor, position, box).gameObject.AddComponent<Text>();
            label.font = Font;
            label.text = text;
            label.fontSize = size;
            label.fontStyle = FontStyle.Bold;
            label.alignment = align;
            label.color = Color.white;
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            var shadow = label.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.85f);
            return label;
        }

        static readonly Vector2 Centre = new Vector2(0.5f, 0.5f);
        static readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();

        public static Sprite Icon(string name)
        {
            if (!icons.TryGetValue(name, out var sprite))
            {
                var t = Resources.Load<Texture2D>("Icons/" + name);
                icons[name] = sprite = t == null ? Circle : Sprite.Create(t, new Rect(0, 0, t.width, t.height), Centre);
            }
            return sprite;
        }

        /// <summary>A rectangular button captioned with a string key.</summary>
        public static Button Button(Transform parent, string key, Vector2 anchor, Vector2 position, Vector2 size,
                                    Color color, Action onClick, int fontSize = 34)
        {
            var rect = Rect(key == "" ? "Button" : key, parent, anchor, position, size);
            var image = Image(rect, color, Rounded, true);
            image.type = UnityEngine.UI.Image.Type.Sliced;
            var edge = rect.gameObject.AddComponent<Outline>();
            edge.effectColor = new Color(0.15f, 0.85f, 0.95f, 0.45f);
            edge.effectDistance = new Vector2(2, -2);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() =>
            {
                Audio.Click();
                onClick();
            });
            LocLabel.Create(rect, key, fontSize, Centre, Vector2.zero, size - new Vector2(24, 8));
            return button;
        }

        /// <summary>A round game button with an icon, a small caption and a cooldown ring.</summary>
        public static HoldButton Round(Transform parent, string icon, string key, Vector2 anchor, Vector2 position, float size,
                                       Color color, Action onPress = null)
        {
            var rect = Rect(icon, parent, anchor, position, new Vector2(size, size));
            Image(rect, new Color(color.r, color.g, color.b, 0.68f), Circle, true);
            var hold = rect.gameObject.AddComponent<HoldButton>();
            hold.Pressed = onPress;
            var picture = Image(Rect("Icon", rect, Centre, new Vector2(0, size * 0.09f), new Vector2(size, size) * 0.52f), Color.white, Icon(icon));
            picture.preserveAspect = true;
            hold.IconImage = picture;
            hold.Caption = LocLabel.Create(rect, key, Mathf.RoundToInt(size * 0.14f), Centre, new Vector2(0, -size * 0.27f),
                                           new Vector2(size * 0.92f, size * 0.24f));

            var cooldown = Image(Rect("Cooldown", rect, Centre, Vector2.zero, new Vector2(size, size)),
                                 new Color(0, 0, 0, 0.65f), Circle);
            cooldown.type = UnityEngine.UI.Image.Type.Filled;
            cooldown.fillMethod = UnityEngine.UI.Image.FillMethod.Radial360;
            cooldown.fillAmount = 0;
            hold.Cooldown = cooldown;
            return hold;
        }

        /// <summary>A text box for room codes and addresses.</summary>
        public static InputField Input(Transform parent, Vector2 anchor, Vector2 position, Vector2 size, string value, int limit)
        {
            var rect = Rect("Input", parent, anchor, position, size);
            var back = Image(rect, new Color(1, 1, 1, 0.13f), null, true);
            var text = Label(rect, "", 40, Centre, Vector2.zero, size - new Vector2(30, 10));
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            var field = rect.gameObject.AddComponent<InputField>();
            field.targetGraphic = back;
            field.textComponent = text;
            field.characterLimit = limit;
            field.text = value;
            return field;
        }
    }

    /// <summary>Gentle breathing so the main button stands out.</summary>
    public class Pulse : MonoBehaviour
    {
        void Update() => transform.localScale = Vector3.one * (1f + 0.025f * Mathf.Sin(Time.unscaledTime * 3f));
    }

    /// <summary>Fires on touch down (no click delay) and reports whether it is held.</summary>
    public class HoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public Action Pressed;
        public Image Cooldown, IconImage;
        public LocLabel Caption;
        public bool Held { get; private set; }

        public void OnPointerDown(PointerEventData e)
        {
            Held = true;
            transform.localScale = Vector3.one * 0.92f;
            Pressed?.Invoke();
        }

        public void OnPointerUp(PointerEventData e) => Release();

        void OnDisable() => Release();

        void Release()
        {
            Held = false;
            transform.localScale = Vector3.one;
        }
    }

    public class Joystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public Vector2 Value { get; private set; }
        public RectTransform Knob;

        public void OnPointerDown(PointerEventData e) => OnDrag(e);

        public void OnDrag(PointerEventData e)
        {
            var rect = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, e.position, e.pressEventCamera, out var local)) return;
            float radius = rect.rect.width * 0.5f;
            var v = Vector2.ClampMagnitude((local - rect.rect.center) / radius, 1);
            Knob.anchoredPosition = v * radius * 0.7f;
            Value = v.magnitude < 0.12f ? Vector2.zero : v;
        }

        public void OnPointerUp(PointerEventData e) => Center();

        void OnDisable() => Center();

        void Center()
        {
            Value = Vector2.zero;
            if (Knob != null) Knob.anchoredPosition = Vector2.zero;
        }
    }

    public class TapArea : MonoBehaviour, IPointerClickHandler
    {
        public Action<Vector2> Tapped;
        public void OnPointerClick(PointerEventData e) => Tapped?.Invoke(e.position);
    }
}
