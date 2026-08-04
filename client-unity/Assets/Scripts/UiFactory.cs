using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BoardGame.Client
{
    internal static class UiFactory
    {
        public static readonly Color Ink = Hex("#10221F");
        public static readonly Color DeepGreen = Hex("#0B2B25");
        public static readonly Color Felt = Hex("#164D3F");
        public static readonly Color Paper = Hex("#F7F3E8");
        public static readonly Color Muted = Hex("#AFC0BA");
        public static readonly Color Line = Hex("#315B52");
        public static readonly Color Accent = Hex("#E9B949");
        public static readonly Color Danger = Hex("#E5484D");
        public static readonly Color Blue = Hex("#3685F5");
        public static readonly Color Green = Hex("#32A66A");
        public static readonly Color Yellow = Hex("#F5C542");

        private static Font _font;
        private static Sprite _roundedSprite;

        public static Font Font
        {
            get
            {
                if (_font != null)
                {
                    return _font;
                }

                _font = Font.CreateDynamicFontFromOSFont(
                    new[] { "Microsoft YaHei UI", "PingFang SC", "Noto Sans CJK SC", "Noto Sans SC", "Arial" },
                    20);
                if (_font == null)
                {
                    _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                }

                return _font;
            }
        }

        public static Sprite RoundedSprite => _roundedSprite ??= CreateRoundedSprite();

        public static GameObject Object(string name, Transform parent, params Type[] components)
        {
            var gameObject = new GameObject(name, components);
            gameObject.transform.SetParent(parent, false);
            return gameObject;
        }

        public static RectTransform Rect(
            GameObject gameObject,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax)
        {
            var rect = gameObject.GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            rect.localScale = Vector3.one;
            return rect;
        }

        public static Image Panel(string name, Transform parent, Color color, bool rounded = true)
        {
            var gameObject = Object(name, parent, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var image = gameObject.GetComponent<Image>();
            image.color = color;
            if (rounded)
            {
                image.sprite = RoundedSprite;
                image.type = Image.Type.Sliced;
            }

            return image;
        }

        public static Text Label(
            string name,
            Transform parent,
            string value,
            int fontSize,
            Color color,
            TextAnchor alignment = TextAnchor.MiddleLeft,
            FontStyle style = FontStyle.Normal)
        {
            var gameObject = Object(name, parent, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            var text = gameObject.GetComponent<Text>();
            text.font = Font;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.fontStyle = style;
            text.text = value;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        public static Button Button(
            string name,
            Transform parent,
            string label,
            Color background,
            Color foreground,
            int fontSize = 18)
        {
            var image = Panel(name, parent, background);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.88f);
            colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            colors.disabledColor = new Color(1f, 1f, 1f, 0.35f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            var text = Label("Label", image.transform, label, fontSize, foreground, TextAnchor.MiddleCenter, FontStyle.Bold);
            Rect(text.gameObject, Vector2.zero, Vector2.one, new Vector2(8, 4), new Vector2(-8, -4));
            return button;
        }

        public static InputField Input(string name, Transform parent, string placeholder, bool uppercase = false)
        {
            var background = Panel(name, parent, new Color(0.05f, 0.15f, 0.13f, 0.95f));
            var input = background.gameObject.AddComponent<InputField>();
            input.targetGraphic = background;
            input.lineType = InputField.LineType.SingleLine;
            input.characterLimit = uppercase ? 6 : 128;
            input.characterValidation = InputField.CharacterValidation.None;

            var value = Label("Text", background.transform, string.Empty, 18, Paper);
            Rect(value.gameObject, Vector2.zero, Vector2.one, new Vector2(14, 4), new Vector2(-14, -4));
            input.textComponent = value;

            var hint = Label("Placeholder", background.transform, placeholder, 18, new Color(Muted.r, Muted.g, Muted.b, 0.65f));
            hint.fontStyle = FontStyle.Italic;
            Rect(hint.gameObject, Vector2.zero, Vector2.one, new Vector2(14, 4), new Vector2(-14, -4));
            input.placeholder = hint;
            if (uppercase)
            {
                input.onValueChanged.AddListener(text =>
                {
                    var normalized = text.ToUpperInvariant();
                    if (normalized != text)
                    {
                        input.SetTextWithoutNotify(normalized);
                    }
                });
            }

            return input;
        }

        public static Toggle Toggle(string name, Transform parent, string label)
        {
            var root = Object(name, parent, typeof(RectTransform), typeof(Toggle));
            var toggle = root.GetComponent<Toggle>();

            var box = Panel("Box", root.transform, new Color(0.04f, 0.13f, 0.11f, 1f));
            Rect(box.gameObject, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, -14), new Vector2(28, 14));
            var mark = Panel("Mark", box.transform, Accent);
            Rect(mark.gameObject, Vector2.zero, Vector2.one, new Vector2(6, 6), new Vector2(-6, -6));
            var text = Label("Label", root.transform, label, 17, Paper, TextAnchor.MiddleLeft, FontStyle.Bold);
            Rect(text.gameObject, new Vector2(0, 0), Vector2.one, new Vector2(38, 0), Vector2.zero);

            toggle.targetGraphic = box;
            toggle.graphic = mark;
            toggle.isOn = false;
            return toggle;
        }

        public static Slider Slider(string name, Transform parent, float value)
        {
            var root = Object(name, parent, typeof(RectTransform), typeof(Slider));
            var background = Panel("Background", root.transform, Line);
            Rect(background.gameObject, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(0, -4), new Vector2(0, 4));

            var fillArea = Object("FillArea", root.transform, typeof(RectTransform));
            Rect(fillArea, Vector2.zero, Vector2.one, new Vector2(4, 0), new Vector2(-4, 0));
            var fill = Panel("Fill", fillArea.transform, Accent);
            Rect(fill.gameObject, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var handleArea = Object("HandleArea", root.transform, typeof(RectTransform));
            Rect(handleArea, Vector2.zero, Vector2.one, new Vector2(8, 0), new Vector2(-8, 0));
            var handle = Panel("Handle", handleArea.transform, Paper);
            Rect(handle.gameObject, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(-9, -9), new Vector2(9, 9));

            var slider = root.GetComponent<Slider>();
            slider.minValue = 0;
            slider.maxValue = 1;
            slider.value = Mathf.Clamp01(value);
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handle.GetComponent<RectTransform>();
            slider.targetGraphic = handle;
            return slider;
        }

        public static ScrollRect HorizontalScroll(string name, Transform parent, out RectTransform content)
        {
            var root = Object(name, parent, typeof(RectTransform), typeof(ScrollRect));
            var viewport = Object("Viewport", root.transform, typeof(RectTransform), typeof(RectMask2D));
            Rect(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var contentObject = Object(
                "Content",
                viewport.transform,
                typeof(RectTransform),
                typeof(HorizontalLayoutGroup),
                typeof(ContentSizeFitter));
            content = contentObject.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0, 0);
            content.anchorMax = new Vector2(0, 1);
            content.pivot = new Vector2(0, 0.5f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            var layout = contentObject.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 10;
            layout.padding = new RectOffset(16, 16, 8, 8);
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            var fitter = contentObject.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;

            var scroll = root.GetComponent<ScrollRect>();
            scroll.viewport = viewport.GetComponent<RectTransform>();
            scroll.content = content;
            scroll.horizontal = true;
            scroll.vertical = false;
            scroll.movementType = ScrollRect.MovementType.Elastic;
            scroll.inertia = true;
            scroll.scrollSensitivity = 28;
            return scroll;
        }

        public static LayoutElement Layout(GameObject gameObject, float width, float height)
        {
            var element = gameObject.GetComponent<LayoutElement>() ?? gameObject.AddComponent<LayoutElement>();
            if (width >= 0)
            {
                element.preferredWidth = width;
                element.minWidth = width;
            }
            if (height >= 0)
            {
                element.preferredHeight = height;
                element.minHeight = height;
            }
            return element;
        }

        public static Color Hex(string value)
        {
            return ColorUtility.TryParseHtmlString(value, out var color) ? color : Color.magenta;
        }

        public static void EnsureEventSystem()
        {
            if (UnityEngine.Object.FindFirstObjectByType<EventSystem>() != null)
            {
                return;
            }

            var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            UnityEngine.Object.DontDestroyOnLoad(eventSystem);
        }

        private static Sprite CreateRoundedSprite()
        {
            const int size = 64;
            const int radius = 12;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "RuntimeRoundedRectangle",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = Math.Max(radius - x, Math.Max(0, x - (size - radius - 1)));
                    var dy = Math.Max(radius - y, Math.Max(0, y - (size - radius - 1)));
                    var distance = Mathf.Sqrt(dx * dx + dy * dy);
                    var alpha = Mathf.Clamp01(radius + 0.5f - distance);
                    texture.SetPixel(x, y, new Color(1, 1, 1, alpha));
                }
            }

            texture.Apply();
            return Sprite.Create(
                texture,
                new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f),
                100,
                0,
                SpriteMeshType.FullRect,
                new Vector4(radius, radius, radius, radius));
        }
    }
}
