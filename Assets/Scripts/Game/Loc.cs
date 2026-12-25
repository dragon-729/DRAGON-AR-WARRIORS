using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DAW.Game
{
    /// <summary>
    /// English / Hindi strings. Unity's UI text cannot join Devanagari letters, so Hindi strings are
    /// pre-drawn images (Tools/make_ui.py) and English strings are normal text.
    /// </summary>
    public static class Loc
    {
        [Serializable] class Item { public string k; public string en; }
        [Serializable] class Table { public Item[] items; }

        static Dictionary<string, string> english;
        static readonly Dictionary<string, Texture2D> hindi = new Dictionary<string, Texture2D>();

        public static bool Hindi => Settings.Language == 1;

        public static string English(string key)
        {
            if (english == null)
            {
                english = new Dictionary<string, string>();
                var asset = Resources.Load<TextAsset>("Loc/strings");
                if (asset != null)
                    foreach (var item in JsonUtility.FromJson<Table>(asset.text).items) english[item.k] = item.en;
            }
            return english.TryGetValue(key, out var text) ? text : key;
        }

        public static Texture2D Image(string key)
        {
            if (!hindi.TryGetValue(key, out var texture)) hindi[key] = texture = Resources.Load<Texture2D>("Loc/hi/" + key);
            return texture;
        }
    }

    /// <summary>A label that shows one string key in the current language.</summary>
    public class LocLabel : MonoBehaviour
    {
        Text text;
        RawImage image;
        string key;
        int size;
        TextAnchor align;

        public static LocLabel Create(Transform parent, string key, int size, Vector2 anchor, Vector2 position, Vector2 box,
                                      TextAnchor align = TextAnchor.MiddleCenter)
        {
            var rect = UI.Rect("Label", parent, anchor, position, box);
            var label = rect.gameObject.AddComponent<LocLabel>();
            label.size = size;
            label.align = align;
            label.text = UI.Label(rect, "", size, new Vector2(0.5f, 0.5f), Vector2.zero, box, align);
            label.image = UI.Rect("Hindi", rect, new Vector2(0.5f, 0.5f), Vector2.zero, box).gameObject.AddComponent<RawImage>();
            label.image.raycastTarget = false;
            label.Set(key);
            return label;
        }

        public Color Color
        {
            set { text.color = value; image.color = value; }
            get => text.color;
        }

        public void Set(string next)
        {
            if (next == key) return;
            key = next;
            var texture = Loc.Hindi && !string.IsNullOrEmpty(key) ? Loc.Image(key) : null;
            image.enabled = texture != null;
            text.enabled = texture == null;
            text.text = string.IsNullOrEmpty(key) ? "" : Loc.English(key);
            if (texture == null) return;

            // One line of the drawn text is 100 pixels for a font size of 64. Shrink to stay inside the box.
            var box = ((RectTransform)transform).sizeDelta;
            float scale = size / 64f * 1.05f;
            var drawn = new Vector2(texture.width * scale, texture.height * scale);
            float fit = Mathf.Min(1f, box.x / drawn.x, Mathf.Max(box.y, size * 1.6f) / drawn.y);
            drawn *= fit;
            image.texture = texture;
            var rect = image.rectTransform;
            float x = align == TextAnchor.MiddleLeft ? 0 : align == TextAnchor.MiddleRight ? 1 : 0.5f;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(x, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = drawn;
        }
    }
}
