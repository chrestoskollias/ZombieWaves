using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ZombieWaves.UI
{
    /// <summary>Small helpers to build the menus from code, in the HUD's style.</summary>
    public static class MenuKit
    {
        public static readonly Color Blood = new Color(0.62f, 0.07f, 0.05f), Dark = new Color(0.09f, 0.09f, 0.1f, 0.92f);
        private static Font font;
        private static Font Font => font != null ? font : font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        public static RectTransform Canvas(string name, Transform parent, int order)
        {
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(parent, false);
            var c = go.GetComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = order;
            var s = go.GetComponent<CanvasScaler>();
            s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            s.referenceResolution = new Vector2(1920, 1080);
            s.matchWidthOrHeight = 0.5f;
            return (RectTransform)go.transform;
        }

        public static RectTransform Rect(string name, Transform parent, Vector2 pos, Vector2 size)
        {
            var rt = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static Image Fill(string name, Transform parent, Color color)
        {
            var rt = Rect(name, parent, Vector2.zero, Vector2.zero);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            var i = rt.gameObject.AddComponent<Image>();
            i.color = color;
            i.raycastTarget = false;
            return i;
        }

        public static Text Label(string name, Transform parent, Vector2 pos, Vector2 size, string text, int fontSize, Color color, FontStyle style = FontStyle.Normal)
        {
            var t = Rect(name, parent, pos, size).gameObject.AddComponent<Text>();
            t.font = Font; t.fontSize = fontSize; t.fontStyle = style; t.color = color; t.text = text;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }

        public static Button Button(string name, Transform parent, Vector2 pos, Vector2 size, string text, Color color, UnityAction onClick)
        {
            var rt = Rect(name, parent, pos, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = Color.white;
            var b = rt.gameObject.AddComponent<Button>();
            var cb = b.colors;
            cb.normalColor = color; cb.selectedColor = color;
            cb.highlightedColor = Color.Lerp(color, Color.white, 0.18f);
            cb.pressedColor = Color.Lerp(color, Color.black, 0.3f);
            cb.disabledColor = new Color(color.r * 0.5f, color.g * 0.5f, color.b * 0.5f, 0.6f);
            b.colors = cb;
            var nav = b.navigation; nav.mode = Navigation.Mode.None; b.navigation = nav; // Space or Enter never presses a button by accident
            b.onClick.AddListener(onClick);
            Label("Text", rt, Vector2.zero, size, text, 30, Color.white, FontStyle.Bold);
            return b;
        }

        public static InputField Field(string name, Transform parent, Vector2 pos, Vector2 size, string hint, int limit)
        {
            var rt = Rect(name, parent, pos, size);
            rt.gameObject.AddComponent<Image>().color = new Color(0.02f, 0.02f, 0.02f, 0.95f);
            var f = rt.gameObject.AddComponent<InputField>();
            var text = Label("Text", rt, Vector2.zero, size - new Vector2(20f, 10f), "", 34, Color.white, FontStyle.Bold);
            text.supportRichText = false;
            f.textComponent = text;
            f.placeholder = Label("Hint", rt, Vector2.zero, size - new Vector2(20f, 10f), hint, 24, new Color(1f, 1f, 1f, 0.35f));
            f.characterLimit = limit;
            f.characterValidation = InputField.CharacterValidation.Alphanumeric;
            f.onValidateInput = (s, i, c) => char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : '\0';
            return f;
        }
    }
}
