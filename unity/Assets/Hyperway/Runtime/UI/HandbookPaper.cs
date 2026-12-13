using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    /// <summary>Bound field-journal silhouette, lit with the same ink and brass as the HUD.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class HandbookPaper : MaskableGraphic
    {
        private static readonly Color Binding = new Color(.066f, .045f, .032f, .99f);
        private static readonly Color PageEdge = new Color(.36f, .26f, .14f, .98f);
        private static readonly Color PaperNear = new Color(.135f, .105f, .073f, .98f);
        private static readonly Color PaperFar = new Color(.073f, .085f, .083f, .97f);

        private static readonly Vector2[] Cover =
        {
            new Vector2(.027f, .039f),
            new Vector2(.089f, .021f),
            new Vector2(.305f, .016f),
            new Vector2(.686f, .027f),
            new Vector2(.907f, .007f),
            new Vector2(.953f, .018f),
            new Vector2(.995f, .082f),
            new Vector2(.996f, .409f),
            new Vector2(.989f, .752f),
            new Vector2(.996f, .903f),
            new Vector2(.961f, .965f),
            new Vector2(.915f, .977f),
            new Vector2(.461f, .975f),
            new Vector2(.094f, .993f),
            new Vector2(.038f, .981f),
            new Vector2(.012f, .951f),
            new Vector2(.005f, .831f),
            new Vector2(.002f, .209f),
            new Vector2(.009f, .087f),
        };

        private static readonly Vector2[] Page =
        {
            new Vector2(.051f, .052f),
            new Vector2(.122f, .039f),
            new Vector2(.306f, .034f),
            new Vector2(.686f, .045f),
            new Vector2(.909f, .022f),
            new Vector2(.945f, .027f),
            new Vector2(.982f, .089f),
            new Vector2(.984f, .407f),
            new Vector2(.978f, .750f),
            new Vector2(.983f, .889f),
            new Vector2(.952f, .943f),
            new Vector2(.908f, .956f),
            new Vector2(.461f, .951f),
            new Vector2(.108f, .975f),
            new Vector2(.053f, .957f),
            new Vector2(.039f, .924f),
            new Vector2(.031f, .684f),
            new Vector2(.034f, .343f),
            new Vector2(.038f, .104f),
        };

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Fill(
                mesh,
                Cover,
                new Vector2(.006f, .012f),
                new Color(.018f, .015f, .011f, .56f),
                new Color(.014f, .014f, .012f, .43f)
            );
            Fill(mesh, Cover, Vector2.zero, Binding, new Color(.097f, .075f, .046f, .99f));
            Fill(
                mesh,
                Page,
                new Vector2(.003f, .012f),
                PageEdge,
                new Color(.235f, .177f, .106f, 1)
            );
            Fill(
                mesh,
                Page,
                new Vector2(.001f, .006f),
                new Color(.172f, .122f, .072f, 1),
                PageEdge
            );
            Fill(mesh, Page, Vector2.zero, PaperNear, PaperFar);

            Stroke(mesh, P(.049f, .06f), P(.037f, .245f), 1.3f, PageEdge);
            Stroke(mesh, P(.037f, .245f), P(.037f, .760f), 1.1f, PageEdge);
            Stroke(mesh, P(.037f, .760f), P(.051f, .951f), 1.3f, PageEdge);
            for (int i = 1; i < 5; i++)
            {
                float y = .095f + .197f * i;
                Stroke(mesh, P(.012f, y + .009f), P(.039f, y), 2.6f, Binding);
                Stroke(
                    mesh,
                    P(.011f, y + .006f),
                    P(.039f, y - .003f),
                    .9f,
                    new Color(.52f, .39f, .23f, .85f)
                );
            }
            Stroke(mesh, P(.911f, .023f), P(.943f, .028f), .8f, PageEdge);
            Stroke(mesh, P(.943f, .028f), P(.978f, .094f), 1f, PageEdge);
        }

        private Vector2 P(float x, float y)
        {
            Rect bounds = rectTransform.rect;
            return new Vector2(bounds.xMin + x * bounds.width, bounds.yMax - y * bounds.height);
        }

        private void Fill(
            VertexHelper mesh,
            Vector2[] contour,
            Vector2 offset,
            Color near,
            Color far
        )
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(
                P(.505f + offset.x, .5f + offset.y),
                Color.Lerp(near, far, .64f),
                Vector2.zero
            );
            foreach (Vector2 point in contour)
                mesh.AddVert(
                    P(point.x + offset.x, point.y + offset.y),
                    Color.Lerp(near, far, Mathf.Sqrt(point.x)),
                    Vector2.zero
                );
            for (int i = 0; i < contour.Length; i++)
                mesh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % contour.Length);
        }

        private static void Stroke(
            VertexHelper mesh,
            Vector2 from,
            Vector2 to,
            float width,
            Color tint
        )
        {
            Vector2 normal = Vector2.Perpendicular(to - from).normalized * (.5f * width);
            int first = mesh.currentVertCount;
            mesh.AddVert(from - normal, tint, Vector2.zero);
            mesh.AddVert(to - normal, tint, Vector2.zero);
            mesh.AddVert(to + normal, tint, Vector2.zero);
            mesh.AddVert(from + normal, tint, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }
}
