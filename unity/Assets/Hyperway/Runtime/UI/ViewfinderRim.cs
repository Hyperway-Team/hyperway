using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    // A bowed brass rim surrounds an undistorted rectangular sensor image.
    public sealed class ViewfinderRim : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            const int steps = 64;
            Vector2 center = rect.center;
            Color glass = new Color(.075f, .078f, .071f, .88f);
            Color brass = new Color(.84f, .75f, .54f, .83f);
            mesh.AddVert(center, glass, Vector2.zero);
            for (int i = 0; i < steps; i++)
            {
                float angle = 2 * Mathf.PI * i / steps;
                float x = Mathf.Cos(angle),
                    y = Mathf.Sin(angle);
                // A superellipse gives the viewfinder broad faces and soft shoulders.
                Vector2 edge = new Vector2(
                    Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), .19f) * rect.width * .5f,
                    Mathf.Sign(y) * Mathf.Pow(Mathf.Abs(y), .19f) * rect.height * .5f
                );
                mesh.AddVert(center + edge, brass, Vector2.zero);
                mesh.AddVert(
                    center + Vector2.Scale(edge, new Vector2(.992f, .988f)),
                    brass,
                    Vector2.zero
                );
                mesh.AddVert(
                    center + Vector2.Scale(edge, new Vector2(.992f, .988f)),
                    glass,
                    Vector2.zero
                );
            }
            for (int i = 0; i < steps; i++)
            {
                int a = 1 + i * 3,
                    b = 1 + (i + 1) % steps * 3;
                mesh.AddTriangle(0, a + 2, b + 2);
                mesh.AddTriangle(a, a + 1, b);
                mesh.AddTriangle(b, a + 1, b + 1);
            }
        }
    }
}
