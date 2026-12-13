using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace InvisibleMaze
{
    /// <summary>
    /// 画面の見た目の決まり。
    /// ・1つの色に意味は1つだけ：朱＝鬼、緑＝逃げる役、黄＝自分の位置、赤＝危険・エラー
    /// ・押すべきボタンは白で塗りつぶす。戻る・中断などは暗い角丸（Pill）、ほかは文字だけ
    /// ・文字の大きさは「見出し」「本文」「補足」の3段階（数字だけを大きく出す Display は別）
    /// </summary>
    public static class UiTheme
    {
        public static readonly Color Oni = new Color(1f, 0.36f, 0.2f);
        public static readonly Color Runner = new Color(0.2f, 0.9f, 0.5f);
        public static readonly Color Self = new Color(1f, 0.85f, 0.1f);
        public static readonly Color Danger = new Color(1f, 0.12f, 0.12f);

        public static readonly Color Text = Color.white;
        public static readonly Color SubText = new Color(1f, 1f, 1f, 0.78f);
        public static readonly Color Faint = new Color(1f, 1f, 1f, 0.42f);
        public static readonly Color Panel = new Color(0.05f, 0.06f, 0.08f, 0.74f);
        public static readonly Color PanelStrong = new Color(0.05f, 0.06f, 0.08f, 0.88f);
        public static readonly Color Control = new Color(1f, 1f, 1f, 0.14f);
        public static readonly Color Divider = new Color(1f, 1f, 1f, 0.1f);
        public static readonly Color PrimaryText = new Color(0.07f, 0.07f, 0.08f);

        public const int Heading = 60, Body = 42, Caption = 32, Display = 120;
        public const float Radius = 44f, Side = 48f;
    }

    /// <summary>角丸・丸・アイコンの画像を、その場で作る（画像ファイルを持たない）</summary>
    public static class UiSprites
    {
        const int RoundedSize = 130, RoundedBorder = 64;
        static Sprite rounded, circle;
        static readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();

        /// <summary>角丸の四角（9スライス）。角の丸みは UiKit.SetRadius で変える</summary>
        public static Sprite Rounded
        {
            get
            {
                if (rounded != null) return rounded;
                const int n = RoundedSize;
                var tex = NewTexture(n);
                var px = new Color32[n * n];
                float half = n * 0.5f, r = RoundedBorder;
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float qx = Mathf.Abs(x + 0.5f - half) - (half - r);
                        float qy = Mathf.Abs(y + 0.5f - half) - (half - r);
                        float d = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(0.5f - d) * 255f));
                    }
                tex.SetPixels32(px);
                tex.Apply(false, true);
                rounded = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0,
                    SpriteMeshType.FullRect, new Vector4(RoundedBorder, RoundedBorder, RoundedBorder, RoundedBorder));
                return rounded;
            }
        }

        /// <summary>角の半径 r（キャンバス上の長さ）にするための倍率</summary>
        public static float MultiplierForRadius(float r) => RoundedBorder / Mathf.Max(1f, r);

        public static Sprite Circle => circle != null ? circle : (circle = FromSdf(p => p.magnitude - 0.97f));

        /// <summary>
        /// アイコン：hammer / wall / smoke / trap / check / wait / warn / back / next / minus / plus / close / arrow / reticle / eye / dot
        /// </summary>
        public static Sprite Icon(string name)
        {
            if (icons.TryGetValue(name, out var s)) return s;
            Func<Vector2, float> f;
            switch (name)
            {
                case "hammer":
                    f = p =>
                    {
                        var q = Rot(p, 45f);
                        return Mathf.Min(Box(q, new Vector2(0f, 0.42f), new Vector2(0.52f, 0.17f), 0.06f),
                                         Box(q, new Vector2(0f, -0.2f), new Vector2(0.09f, 0.6f), 0.08f));
                    };
                    break;
                case "wall":
                    f = p =>
                    {
                        float d = float.MaxValue;
                        Vector2 h = new Vector2(0.385f, 0.2f);
                        d = Mathf.Min(d, Box(p, new Vector2(-0.43f, 0.47f), h, 0.05f));
                        d = Mathf.Min(d, Box(p, new Vector2(0.43f, 0.47f), h, 0.05f));
                        d = Mathf.Min(d, Box(p, new Vector2(0f, 0f), h, 0.05f));
                        d = Mathf.Min(d, Box(p, new Vector2(-0.645f, 0f), new Vector2(0.175f, 0.2f), 0.05f));
                        d = Mathf.Min(d, Box(p, new Vector2(0.645f, 0f), new Vector2(0.175f, 0.2f), 0.05f));
                        d = Mathf.Min(d, Box(p, new Vector2(-0.43f, -0.47f), h, 0.05f));
                        d = Mathf.Min(d, Box(p, new Vector2(0.43f, -0.47f), h, 0.05f));
                        return d;
                    };
                    break;
                case "smoke":
                    f = p => Mathf.Min(Mathf.Min(Circ(p, new Vector2(-0.4f, -0.08f), 0.32f), Circ(p, new Vector2(0.04f, 0.16f), 0.42f)),
                                       Mathf.Min(Circ(p, new Vector2(0.44f, -0.1f), 0.3f), Box(p, new Vector2(0f, -0.28f), new Vector2(0.72f, 0.16f), 0.16f)));
                    break;
                case "trap":
                    f = p =>
                    {
                        float d = Mathf.Abs(p.magnitude - 0.66f) - 0.07f;
                        for (int k = 0; k < 8; k++)
                        {
                            float a = k * Mathf.PI / 4f;
                            d = Mathf.Min(d, Poly(p, Polar(0.62f, a - 0.22f), Polar(0.26f, a), Polar(0.62f, a + 0.22f)));
                        }
                        return Mathf.Min(d, Circ(p, Vector2.zero, 0.1f));
                    };
                    break;
                case "check":
                    f = p => Mathf.Min(Seg(p, new Vector2(-0.6f, 0f), new Vector2(-0.18f, -0.42f), 0.22f),
                                       Seg(p, new Vector2(-0.18f, -0.42f), new Vector2(0.62f, 0.46f), 0.22f));
                    break;
                case "wait":
                    f = p => Mathf.Abs(p.magnitude - 0.5f) - 0.1f;
                    break;
                case "warn":
                    f = p => Mathf.Max(Poly(p, new Vector2(0f, 0.86f), new Vector2(-0.92f, -0.76f), new Vector2(0.92f, -0.76f)),
                                       -Mathf.Min(Seg(p, new Vector2(0f, 0.36f), new Vector2(0f, -0.2f), 0.17f), Circ(p, new Vector2(0f, -0.48f), 0.1f)));
                    break;
                case "back":
                    f = p => Mathf.Min(Seg(p, new Vector2(0.24f, 0.58f), new Vector2(-0.3f, 0f), 0.17f),
                                       Seg(p, new Vector2(-0.3f, 0f), new Vector2(0.24f, -0.58f), 0.17f));
                    break;
                case "next":
                    f = p => Mathf.Min(Seg(p, new Vector2(-0.24f, 0.58f), new Vector2(0.3f, 0f), 0.17f),
                                       Seg(p, new Vector2(0.3f, 0f), new Vector2(-0.24f, -0.58f), 0.17f));
                    break;
                case "minus":
                    f = p => Seg(p, new Vector2(-0.55f, 0f), new Vector2(0.55f, 0f), 0.16f);
                    break;
                case "plus":
                    f = p => Mathf.Min(Seg(p, new Vector2(-0.55f, 0f), new Vector2(0.55f, 0f), 0.16f),
                                       Seg(p, new Vector2(0f, -0.55f), new Vector2(0f, 0.55f), 0.16f));
                    break;
                case "close":
                    f = p => Mathf.Min(Seg(p, new Vector2(-0.48f, -0.48f), new Vector2(0.48f, 0.48f), 0.17f),
                                       Seg(p, new Vector2(-0.48f, 0.48f), new Vector2(0.48f, -0.48f), 0.17f));
                    break;
                case "arrow":
                    f = p => Mathf.Min(Poly(p, new Vector2(0f, 0.92f), new Vector2(-0.66f, 0.12f), new Vector2(0.66f, 0.12f)),
                                       Box(p, new Vector2(0f, -0.36f), new Vector2(0.2f, 0.52f), 0.06f));
                    break;
                case "reticle":
                    f = p =>
                    {
                        float d = Mathf.Abs(p.magnitude - 0.82f) - 0.045f;
                        d = Mathf.Min(d, Circ(p, Vector2.zero, 0.09f));
                        d = Mathf.Min(d, Seg(p, new Vector2(0f, 0.32f), new Vector2(0f, 0.6f), 0.07f));
                        d = Mathf.Min(d, Seg(p, new Vector2(0f, -0.32f), new Vector2(0f, -0.6f), 0.07f));
                        d = Mathf.Min(d, Seg(p, new Vector2(0.32f, 0f), new Vector2(0.6f, 0f), 0.07f));
                        d = Mathf.Min(d, Seg(p, new Vector2(-0.32f, 0f), new Vector2(-0.6f, 0f), 0.07f));
                        return d;
                    };
                    break;
                case "eye":
                    f = p =>
                    {
                        float lens = Mathf.Max(Circ(p, new Vector2(0f, -0.62f), 1.06f), Circ(p, new Vector2(0f, 0.62f), 1.06f));
                        return Mathf.Min(Mathf.Abs(lens) - 0.07f, Circ(p, Vector2.zero, 0.24f));
                    };
                    break;
                default: // dot
                    f = p => p.magnitude - 0.9f;
                    break;
            }
            s = FromSdf(f);
            icons[name] = s;
            return s;
        }

        // ---- 形を「境界からの距離」で表して、なめらかな縁の画像にする ----

        static Texture2D NewTexture(int n) =>
            new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };

        static Sprite FromSdf(Func<Vector2, float> sdf, int n = 128)
        {
            var tex = NewTexture(n);
            var px = new Color32[n * n];
            float k = n * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var p = new Vector2((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f);
                    float a = Mathf.Clamp01(0.5f - sdf(p) * k);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        }

        static Vector2 Rot(Vector2 v, float deg)
        {
            float a = deg * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        static Vector2 Polar(float r, float a) => new Vector2(Mathf.Sin(a) * r, Mathf.Cos(a) * r);

        static float Circ(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

        static float Seg(Vector2 p, Vector2 a, Vector2 b, float w)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba));
            return (pa - ba * h).magnitude - w * 0.5f;
        }

        static float Box(Vector2 p, Vector2 c, Vector2 half, float r)
        {
            var q = p - c;
            float dx = Mathf.Abs(q.x) - half.x + r, dy = Mathf.Abs(q.y) - half.y + r;
            return new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude + Mathf.Min(Mathf.Max(dx, dy), 0f) - r;
        }

        /// <summary>凸多角形（頂点の向きはどちらでもよい）</summary>
        static float Poly(Vector2 p, params Vector2[] v)
        {
            float area = 0f;
            for (int i = 0; i < v.Length; i++)
            {
                var a = v[i]; var b = v[(i + 1) % v.Length];
                area += a.x * b.y - b.x * a.y;
            }
            float sign = area >= 0f ? 1f : -1f;
            float d = float.MinValue;
            for (int i = 0; i < v.Length; i++)
            {
                var a = v[i]; var e = v[(i + 1) % v.Length] - a;
                float cross = e.x * (p.y - a.y) - e.y * (p.x - a.x);
                d = Mathf.Max(d, -sign * cross / e.magnitude);
            }
            return d;
        }
    }

    /// <summary>画面の部品を作る道具</summary>
    public static class UiKit
    {
        static Font font;

        /// <summary>スマホに最初から入っている日本語の書体（iPhone＝ヒラギノ、Android＝Noto Sans）</summary>
        public static Font Font
        {
            get
            {
                if (font != null) return font;
                string[] wanted =
                {
                    "Hiragino Sans", "Hiragino Kaku Gothic ProN", "HiraginoSans-W3",
                    "Noto Sans CJK JP", "Noto Sans JP", "NotoSansCJK-Regular", "NotoSansCJKjp-Regular",
                    "Yu Gothic UI", "Meiryo UI", "Meiryo",
                };
                try
                {
                    var installed = new HashSet<string>(Font.GetOSInstalledFontNames());
                    var pick = wanted.Where(installed.Contains).ToArray();
                    if (pick.Length > 0) font = Font.CreateDynamicFontFromOSFont(pick, 64);
                }
                catch (Exception) { }
                // 見つからなければ Unity 標準の書体（足りない文字はOSの書体で表示される）
                if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return font;
            }
        }

        public static RectTransform Node(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>親いっぱいに広げる（余白を指定できる）</summary>
        public static void Fill(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>親の中の1点（anchor）を中心に、決まった大きさで置く</summary>
        public static void Place(RectTransform rt, Vector2 anchor, Vector2 size, Vector2 offset = default)
        {
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = offset;
        }

        public static Image Img(RectTransform rt, Sprite sprite, Color color, float radius = 0f)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            if (sprite == UiSprites.Rounded)
            {
                img.type = Image.Type.Sliced;
                SetRadius(img, radius > 0f ? radius : UiTheme.Radius);
            }
            return img;
        }

        public static void SetRadius(Image img, float r) => img.pixelsPerUnitMultiplier = UiSprites.MultiplierForRadius(r);

        public static Text Label(Transform parent, string text, int size, Color color,
            TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false)
        {
            var rt = Node("Text", parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.fontSize = size;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.color = color;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = false;
            t.raycastTarget = false;
            // 小さい文字ほど行の間を広くとる（日本語の説明文が詰まって見えないように）
            t.lineSpacing = size <= UiTheme.Caption ? 1.32f : size <= UiTheme.Body ? 1.2f : 1.08f;
            t.text = text;
            return t;
        }

        /// <summary>カメラの映像の上に直接置く文字を読みやすくする影</summary>
        public static T Shadowed<T>(T graphic) where T : Graphic
        {
            var sh = graphic.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.65f);
            sh.effectDistance = new Vector2(0f, -3f);
            return graphic;
        }

        public static Image Icon(Transform parent, string name, Color color, float size = 0f)
        {
            var rt = Node("Icon_" + name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = UiSprites.Icon(name);
            img.color = color;
            img.raycastTarget = false;
            img.preserveAspect = true;
            if (size > 0f) Size(img, size, size);
            return img;
        }

        public static VerticalLayoutGroup Vertical(GameObject go, float spacing, RectOffset pad, TextAnchor align = TextAnchor.UpperCenter)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.padding = pad ?? new RectOffset();
            v.childAlignment = align;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            return v;
        }

        public static HorizontalLayoutGroup Horizontal(GameObject go, float spacing, RectOffset pad, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var h = go.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.padding = pad ?? new RectOffset();
            h.childAlignment = align;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;
            return h;
        }

        static LayoutElement Element(Component c)
        {
            var le = c.GetComponent<LayoutElement>();
            if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
            return le;
        }

        /// <summary>並べたときの大きさ（-1 は指定しない）</summary>
        public static LayoutElement Size(Component c, float width = -1f, float height = -1f, float flexWidth = -1f)
        {
            var le = Element(c);
            if (width >= 0f) le.minWidth = le.preferredWidth = width;
            if (height >= 0f) le.minHeight = le.preferredHeight = height;
            if (flexWidth >= 0f) le.flexibleWidth = flexWidth;
            return le;
        }

        /// <summary>最低の高さだけ決める（中身が多ければ伸びる）</summary>
        public static void MinHeight(Component c, float height) => Element(c).minHeight = height;

        public static RectTransform Spacer(Transform parent, float height = -1f, float flexWidth = -1f)
        {
            var rt = Node("Spacer", parent);
            Size(rt, -1f, height, flexWidth);
            return rt;
        }

        public static RectTransform Card(Transform parent, float spacing = 18f)
        {
            var rt = Node("Card", parent);
            Img(rt, UiSprites.Rounded, UiTheme.Panel);
            Vertical(rt.gameObject, spacing, new RectOffset(44, 44, 34, 34));
            return rt;
        }

        public static void Divider(Transform parent)
        {
            var rt = Node("Divider", parent);
            Img(rt, null, UiTheme.Divider);
            Size(rt, -1f, 2f);
        }

        static ColorBlock Tint(float pressed, Color disabled)
        {
            var cb = ColorBlock.defaultColorBlock;
            cb.normalColor = Color.white;
            cb.highlightedColor = Color.white;
            cb.selectedColor = Color.white;
            cb.pressedColor = new Color(pressed, pressed, pressed, 1f);
            cb.disabledColor = disabled;
            cb.fadeDuration = 0.08f;
            return cb;
        }

        /// <summary>押すべきボタン：白で塗りつぶし、黒い文字</summary>
        public static Button Primary(Transform parent, string label, out Text text)
        {
            var rt = Node("Primary", parent);
            var img = Img(rt, UiSprites.Rounded, Color.white, 76f);
            img.raycastTarget = true;
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            b.colors = Tint(0.8f, new Color(1f, 1f, 1f, 0.16f));
            rt.gameObject.AddComponent<PressScale>();
            Size(rt, -1f, 152f);
            text = Label(rt, label, UiTheme.Body, UiTheme.PrimaryText, TextAnchor.MiddleCenter, true);
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = UiTheme.Caption;
            text.resizeTextMaxSize = UiTheme.Body;
            Fill(text.rectTransform, 32f, 0f, 32f, 0f);
            return b;
        }

        /// <summary>押すべきボタンを、押せる／押せない（条件がそろっていない）に切り替える</summary>
        public static void SetPrimary(Button b, Text t, bool interactable)
        {
            b.interactable = interactable;
            t.color = interactable ? UiTheme.PrimaryText : UiTheme.Faint;
        }

        /// <summary>目立たせないボタン：文字だけ（左にアイコンを付けられる）</summary>
        public static Button TextButton(Transform parent, string label, out Text text, string icon = null,
            int size = UiTheme.Body, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var rt = Node("TextButton", parent);
            var img = Img(rt, null, new Color(0f, 0f, 0f, 0f)); // 透明でも押せるようにする
            img.raycastTarget = true;
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            b.transition = Selectable.Transition.None;
            rt.gameObject.AddComponent<PressScale>();
            Horizontal(rt.gameObject, 10f, new RectOffset(6, 6, 0, 0), align);
            Size(rt, -1f, 112f);
            var c = color ?? UiTheme.Text;
            if (icon != null) Icon(rt, icon, c, size * 0.8f);
            text = Label(rt, label, size, c, TextAnchor.MiddleLeft);
            return b;
        }

        /// <summary>
        /// 戻る・中断・キャンセルなど：暗い角丸に白い文字（アイテムのボタンと同じ暗さ）。
        /// 押すべきボタン（白）より目立たず、文字だけのボタンよりは見つけやすい
        /// </summary>
        public static Button Pill(Transform parent, string label, string icon, out Text text, out Image iconImage,
            float height = 88f, Color? background = null, int size = UiTheme.Caption + 2)
        {
            var rt = Node("Pill", parent);
            var img = Img(rt, UiSprites.Rounded, background ?? UiTheme.PanelStrong, height * 0.5f);
            img.raycastTarget = true;
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            b.colors = Tint(0.6f, new Color(1f, 1f, 1f, 0.4f));
            rt.gameObject.AddComponent<PressScale>();
            Horizontal(rt.gameObject, 12f, new RectOffset(icon != null ? 30 : 40, 40, 0, 0), TextAnchor.MiddleCenter);
            Size(rt, -1f, height);
            iconImage = icon != null ? Icon(rt, icon, UiTheme.Text, size * 0.72f) : null;
            text = Label(rt, label, size, UiTheme.Text, TextAnchor.MiddleLeft);
            return b;
        }

        public static Button Pill(Transform parent, string label, string icon, out Text text,
            float height = 88f, Color? background = null, int size = UiTheme.Caption + 2) =>
            Pill(parent, label, icon, out text, out _, height, background, size);

        /// <summary>丸いボタン（＋／－）</summary>
        public static Button RoundButton(Transform parent, string icon)
        {
            var rt = Node("Round_" + icon, parent);
            var img = Img(rt, UiSprites.Circle, UiTheme.Control);
            img.raycastTarget = true;
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            b.colors = Tint(0.55f, new Color(1f, 1f, 1f, 0.4f));
            rt.gameObject.AddComponent<PressScale>();
            Size(rt, 116f, 116f);
            var ic = Icon(rt, icon, Color.white);
            Fill(ic.rectTransform, 36f, 36f, 36f, 36f);
            return b;
        }

        /// <summary>IPアドレスの入力欄</summary>
        public static InputField Input(Transform parent, string placeholder)
        {
            var rt = Node("Input", parent);
            var img = Img(rt, UiSprites.Rounded, new Color(0f, 0f, 0f, 0.42f), 30f);
            img.raycastTarget = true;
            Size(rt, -1f, 140f);
            var field = rt.gameObject.AddComponent<InputField>();
            var t = Label(rt, "", UiTheme.Heading, UiTheme.Text, TextAnchor.MiddleLeft, true);
            Fill(t.rectTransform, 40f, 0f, 40f, 0f);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            var ph = Label(rt, placeholder, UiTheme.Heading, UiTheme.Faint);
            Fill(ph.rectTransform, 40f, 0f, 40f, 0f);
            field.textComponent = t;
            field.placeholder = ph;
            field.targetGraphic = img;
            field.lineType = InputField.LineType.SingleLine;
            field.keyboardType = TouchScreenKeyboardType.NumbersAndPunctuation;
            field.characterLimit = 40;
            field.customCaretColor = true;
            field.caretColor = Color.white;
            field.caretWidth = 3;
            field.selectionColor = new Color(1f, 1f, 1f, 0.3f);
            return field;
        }
    }

    /// <summary>押している間だけ、少し小さくする（押したことが指に伝わる）</summary>
    public class PressScale : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        Selectable selectable;
        float target = 1f;

        void Awake() => selectable = GetComponent<Selectable>();

        public void OnPointerDown(PointerEventData e)
        {
            if (selectable == null || selectable.IsInteractable()) target = 0.96f;
        }

        public void OnPointerUp(PointerEventData e) => target = 1f;
        public void OnPointerExit(PointerEventData e) => target = 1f;

        void OnDisable()
        {
            target = 1f;
            transform.localScale = Vector3.one;
        }

        void Update()
        {
            float s = Mathf.Lerp(transform.localScale.x, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 25f));
            transform.localScale = new Vector3(s, s, 1f);
        }
    }
}
