using UnityEngine;
using UnityEngine.UI;

// A ring on the HUD, white with a black ink edge like the rings the bullet leaves, drawn as a mesh so its radius and
// line can change every frame. A close dodge's number lands with one bursting out of it (ScorePopups). Sizes are
// canvas units.
[RequireComponent(typeof(CanvasRenderer))]
public sealed class InkRing : MaskableGraphic
{
    private const int Segments = 48;

    private float radius = 50f;
    private float width = 10f;
    private float ink = 3f;

    public void Set(float ringRadius, float lineWidth, float inkWidth)
    {
        radius = ringRadius;
        width = lineWidth;
        ink = inkWidth;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        if (width <= 0f || radius <= 0f) return;
        // The ink first, the white line over it.
        Annulus(mesh, radius - width * 0.5f - ink, radius + width * 0.5f + ink, Color.black);
        Annulus(mesh, radius - width * 0.5f, radius + width * 0.5f, color);
    }

    private static void Annulus(VertexHelper mesh, float inner, float outer, Color32 colour)
    {
        inner = Mathf.Max(0f, inner);
        int first = mesh.currentVertCount;
        for (int i = 0; i <= Segments; i++)
        {
            float angle = i * 2f * Mathf.PI / Segments;
            var way = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            mesh.AddVert(way * inner, colour, Vector2.zero);
            mesh.AddVert(way * outer, colour, Vector2.zero);
        }
        for (int i = 0; i < Segments; i++)
        {
            int v = first + i * 2;
            mesh.AddTriangle(v, v + 1, v + 3);
            mesh.AddTriangle(v, v + 3, v + 2);
        }
    }
}
