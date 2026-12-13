using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    // Two confidence arcs and a centred motion scale, drawn only in the expanded viewfinder.
    public sealed class TrackingInstrument : MaskableGraphic
    {
        private static readonly Color Signal = new Color(.51f, .91f, .89f, .96f);
        private static readonly Color Track = new Color(.64f, .74f, .76f, .44f);
        private bool _live;
        private int _left,
            _right;

        public void Read(bool live, double left, double right)
        {
            int l = Mathf.RoundToInt((float)left * 100),
                r = Mathf.RoundToInt((float)right * 100);
            if (_live == live && l == _left && r == _right)
                return;
            _live = live;
            _left = l;
            _right = r;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = rectTransform.rect;
            // The shade feathers into the scene on every edge, with no enclosing panel.
            Vector2 mid = rect.center;
            Vector2 radii = new Vector2(rect.width * .76f, rect.height * .70f);
            Color32 core = new Color(.025f, .062f, .073f, .86f);
            vh.AddVert(mid, core, Vector2.zero);
            const int steps = 40;
            for (int i = 0; i < steps; i++)
            {
                float t = 2 * Mathf.PI * i / steps;
                Vector2 p = Vector2.Scale(radii, new Vector2(Mathf.Cos(t), Mathf.Sin(t)));
                vh.AddVert(mid + p * .57f, core, Vector2.zero);
                vh.AddVert(mid + p, new Color(.03f, .065f, .075f, 0), Vector2.zero);
            }
            for (int i = 0; i < steps; i++)
            {
                int a = 1 + 2 * i,
                    b = 1 + 2 * ((i + 1) % steps);
                vh.AddTriangle(0, a, b);
                vh.AddTriangle(a, a + 1, b);
                vh.AddTriangle(b, a + 1, b + 1);
            }
            if (!_live)
                return;
            Dial(vh, new Vector2(53, -31), _left);
            Dial(vh, new Vector2(163, -31), _right);
        }

        private static void Dial(VertexHelper vh, Vector2 centre, int value)
        {
            for (int i = 0; i < 32; i++)
            {
                float a = (220f - i * 260f / 32) * Mathf.Deg2Rad;
                float b = a - 6.5f * Mathf.Deg2Rad;
                Vector2 ray = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                Vector2 next = new Vector2(Mathf.Cos(b), Mathf.Sin(b));
                Line(
                    vh,
                    centre + ray * 25,
                    centre + next * 25,
                    i * 100 < value * 32 ? Signal : Track,
                    1.6f
                );
                if (i % 4 == 0)
                    Line(vh, centre + ray * 27, centre + ray * 29, Track, 1);
            }
        }

        private static void Line(VertexHelper mesh, Vector2 a, Vector2 b, Color tint, float width)
        {
            Vector2 d = b - a;
            Vector2 n = new Vector2(-d.y, d.x).normalized * (width * .5f);
            int i = mesh.currentVertCount;
            mesh.AddVert(a + n, tint, Vector2.zero);
            mesh.AddVert(b + n, tint, Vector2.zero);
            mesh.AddVert(b - n, tint, Vector2.zero);
            mesh.AddVert(a - n, tint, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }
    }
}
