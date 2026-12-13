using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    // Vector ink for the player's field guide, interaction marks and optical instruments.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class FieldGraphic : MaskableGraphic
    {
        public enum Shape
        {
            Diamond,
            Key,
            Rule,
            Camera,
            Guide,
            Light,
            Wash,
            Cut,
        }

        public Shape Form;
        private static readonly Color Shade = new Color(.105f, .063f, .022f, .62f);

        internal static FieldGraphic Create(
            Transform parent,
            string name,
            Shape shape,
            float x,
            float y,
            float width,
            float height,
            Color tint
        )
        {
            var item = new GameObject(name, typeof(RectTransform), typeof(FieldGraphic));
            M0Hud.Rect(item, parent, new Vector2(x, y), new Vector2(width, height));
            var graphic = item.GetComponent<FieldGraphic>();
            graphic.Form = shape;
            graphic.color = tint;
            graphic.raycastTarget = false;
            return graphic;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect r = rectTransform.rect;
            Vector2 P(float x, float y) => new Vector2(r.xMin + x * r.width, r.yMin + y * r.height);
            void Stroke(Vector2 a, Vector2 b, float w)
            {
                Vector2 n = Vector2.Perpendicular(b - a).normalized;
                Quad(
                    mesh,
                    a - n * (w + 2.1f),
                    b - n * (w + 2.1f),
                    b + n * (w + 2.1f),
                    a + n * (w + 2.1f),
                    Fade(color, .105f)
                );
                Quad(
                    mesh,
                    a - n * (w + .6f),
                    b - n * (w + .6f),
                    b + n * (w + .6f),
                    a + n * (w + .6f),
                    Shade
                );
                n *= w * .5f;
                Quad(mesh, a - n, b - n, b + n, a + n, color);
            }
            void Segment(float x, float y, float u, float v, float w = 1.3f) =>
                Stroke(P(x, y), P(u, v), w);
            switch (Form)
            {
                case Shape.Diamond:
                    Segment(.5f, .92f, .92f, .5f, 1.65f);
                    Segment(.92f, .5f, .5f, .08f, 1.65f);
                    Segment(.5f, .08f, .08f, .5f, 1.65f);
                    Segment(.08f, .5f, .5f, .92f, 1.65f);
                    break;
                case Shape.Key:
                    // Clipped corners suggest a key without a filled button background.
                    float inset = Mathf.Min(5f / r.width, .20f);
                    Segment(inset, .94f, .98f, .94f);
                    Segment(.98f, .94f, .98f, .21f);
                    Segment(.98f, .21f, 1 - inset, .06f);
                    Segment(1 - inset, .06f, .02f, .06f);
                    Segment(.02f, .06f, .02f, .79f);
                    Segment(.02f, .79f, inset, .94f);
                    break;
                case Shape.Cut:
                    Segment(.02f, .08f, .14f, .89f, 1f);
                    Segment(.14f, .89f, .91f, .89f, .8f);
                    break;
                case Shape.Guide:
                    Segment(.08f, .86f, .48f, .71f);
                    Segment(.48f, .71f, .91f, .86f);
                    Segment(.91f, .86f, .91f, .24f);
                    Segment(.91f, .24f, .48f, .10f);
                    Segment(.48f, .10f, .08f, .24f);
                    Segment(.08f, .24f, .08f, .86f);
                    Segment(.48f, .10f, .48f, .71f);
                    break;
                case Shape.Camera:
                    Segment(.07f, .22f, .93f, .22f);
                    Segment(.93f, .22f, .93f, .78f);
                    Segment(.93f, .78f, .76f, .78f);
                    Segment(.76f, .78f, .68f, .92f);
                    Segment(.68f, .92f, .38f, .92f);
                    Segment(.38f, .92f, .29f, .78f);
                    Segment(.29f, .78f, .07f, .78f);
                    Segment(.07f, .78f, .07f, .22f);
                    for (int i = 0; i < 20; i++)
                    {
                        float a = i * Mathf.PI / 10,
                            b = (i + 1) * Mathf.PI / 10;
                        Segment(
                            .51f + .17f * Mathf.Cos(a),
                            .5f + .23f * Mathf.Sin(a),
                            .51f + .17f * Mathf.Cos(b),
                            .5f + .23f * Mathf.Sin(b)
                        );
                    }
                    break;
                case Shape.Light:
                    Radial(mesh, r, color, true);
                    break;
                case Shape.Wash:
                    Radial(mesh, r, color, false);
                    break;
                default:
                    int first = mesh.currentVertCount;
                    for (int i = 0; i <= 4; i++)
                    {
                        float alpha =
                            i == 0 || i == 4 ? 0
                            : i == 2 ? 1
                            : .65f;
                        var tint = Fade(color, alpha);
                        mesh.AddVert(P(i * .25f, 0), tint, Vector2.zero);
                        mesh.AddVert(P(i * .25f, 1), tint, Vector2.zero);
                        if (i > 0)
                            Strip(mesh, first + 2 * (i - 1));
                    }
                    break;
            }
        }

        private static void Radial(VertexHelper mesh, Rect r, Color tint, bool solid)
        {
            const int segments = 40;
            const int bands = 6;
            for (int band = 0; band <= bands; band++)
            {
                float t = (float)band / bands;
                Color c = Fade(
                    tint,
                    solid
                        ? 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.76f, 1, t))
                        : 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.5f, 1, t))
                );
                for (int i = 0; i < segments; i++)
                {
                    float a = i * 2 * Mathf.PI / segments;
                    // Squared-off elliptical falloff covers full lines of text; no panel edge.
                    float x = Mathf.Cos(a),
                        y = Mathf.Sin(a);
                    if (!solid)
                    {
                        x = Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), .50f);
                        y = Mathf.Sign(y) * Mathf.Pow(Mathf.Abs(y), .50f);
                    }
                    var pos = r.center + Vector2.Scale(new Vector2(x, y), r.size) * (.5f * t);
                    mesh.AddVert(pos, c, Vector2.zero);
                    if (band > 0)
                    {
                        int prev = (band - 1) * segments + i,
                            next = (band - 1) * segments + (i + 1) % segments;
                        mesh.AddTriangle(prev, next, next + segments);
                        mesh.AddTriangle(prev, next + segments, prev + segments);
                    }
                }
            }
        }

        private static Color Fade(Color c, float a)
        {
            c.a *= a;
            return c;
        }

        private static void Strip(VertexHelper mesh, int i)
        {
            mesh.AddTriangle(i, i + 1, i + 3);
            mesh.AddTriangle(i, i + 3, i + 2);
        }

        private static void Quad(
            VertexHelper mesh,
            Vector2 a,
            Vector2 b,
            Vector2 c,
            Vector2 d,
            Color tint
        )
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }
    }
}
