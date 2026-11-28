using UnityEngine;

// A red stain left on a wall or on the road where an enemy died. On a wall a few runs of blood creep slowly
// down from it, in game time. It stays while the player can still see it and removes itself once the player
// has run well past it.
[DisallowMultipleComponent]
public sealed class BloodStain : MonoBehaviour
{
    private const float KeepBehindPlayer = 15f;
    private const int BulbPoints = 6;
    private const int VerticesPerDrip = 4 + 1 + BulbPoints;

    private struct Drip
    {
        public Vector2 Start;
        public float Width;
        public float Length;
        public float Duration;
    }

    private Mesh ownMesh;
    private Mesh dripMesh;
    private Drip[] drips;
    private Vector3[] dripVertices;
    private Vector2 down;
    private float age;
    private bool dripsDone;

    // The surface's outward normal where the stain lies.
    public Vector3 Normal { get; private set; }

    public static BloodStain Create(Mesh mesh, Material material, Vector3 position, Quaternion rotation, float size,
        Vector3 normal)
    {
        var stain = new GameObject("Blood Stain", typeof(MeshFilter), typeof(MeshRenderer), typeof(BloodStain));
        stain.transform.SetPositionAndRotation(position, rotation);
        stain.transform.localScale = Vector3.one * size;
        stain.GetComponent<MeshFilter>().sharedMesh = mesh;
        SetUpRenderer(stain.GetComponent<MeshRenderer>(), material);
        var component = stain.GetComponent<BloodStain>();
        component.ownMesh = mesh;
        component.Normal = normal;
        return component;
    }

    // Runs of blood that start at the stain's lower edge and creep down the wall once the stain shows.
    // Lengths in metres, durations in game seconds. Does nothing on a floor.
    public void AddDrips(int count, Vector2 lengthRange, Vector2 durationRange, Material material, System.Random random)
    {
        if (count <= 0 || drips != null) return;
        Vector3 localDown = Quaternion.Inverse(transform.rotation) * Vector3.down;
        down = new Vector2(localDown.x, localDown.y);
        if (down.sqrMagnitude < 0.25f) return;
        down.Normalize();
        Vector2 across = new Vector2(-down.y, down.x);
        float size = Mathf.Max(0.01f, transform.localScale.x);

        drips = new Drip[count];
        for (int i = 0; i < count; i++)
        {
            drips[i] = new Drip
            {
                // From the blob's lower rim, so the run shows below it rather than inside it.
                Start = down * Lerp(0.24f, 0.3f, random) + across * Lerp(-0.2f, 0.2f, random),
                // Comic-thick, so a run reads from across the street on a phone.
                Width = Lerp(0.035f, 0.055f, random),
                Length = Lerp(lengthRange.x, Mathf.Max(lengthRange.x, lengthRange.y), random) / size,
                Duration = Mathf.Max(0.1f, Lerp(durationRange.x, Mathf.Max(durationRange.x, durationRange.y), random)),
            };
        }

        dripVertices = new Vector3[count * VerticesPerDrip];
        var triangles = new int[count * (2 + BulbPoints) * 6];
        int t = 0;
        for (int i = 0; i < count; i++)
        {
            int v = i * VerticesPerDrip;
            t = AddTriangle(triangles, t, v, v + 1, v + 2);
            t = AddTriangle(triangles, t, v, v + 2, v + 3);
            int centre = v + 4;
            for (int k = 0; k < BulbPoints; k++)
                t = AddTriangle(triangles, t, centre, centre + 1 + k, centre + 1 + (k + 1) % BulbPoints);
        }
        dripMesh = new Mesh { name = "Blood Drips" };
        dripMesh.MarkDynamic();
        UpdateDrips();
        dripMesh.triangles = triangles;

        var holder = new GameObject("Blood Drips", typeof(MeshFilter), typeof(MeshRenderer));
        holder.transform.SetParent(transform, false);
        holder.GetComponent<MeshFilter>().sharedMesh = dripMesh;
        SetUpRenderer(holder.GetComponent<MeshRenderer>(), material);
    }

    private void Update()
    {
        var view = Camera.main;
        if (view != null && transform.position.z < view.transform.position.z - KeepBehindPlayer)
        {
            Destroy(gameObject);
            return;
        }
        if (drips == null || dripsDone) return;
        age += Time.deltaTime;
        dripsDone = UpdateDrips();
    }

    // A run is a strip narrowing to a round bead at its end. It shoots down at once, so it is seen while the
    // player still looks, then slows as the blood runs out. True once all have stopped.
    private bool UpdateDrips()
    {
        bool done = true;
        Vector2 across = new Vector2(-down.y, down.x);
        for (int i = 0; i < drips.Length; i++)
        {
            var drip = drips[i];
            float progress = Mathf.Clamp01(age / drip.Duration);
            if (progress < 1f) done = false;
            float eased = 1f - (1f - progress) * (1f - progress) * (1f - progress);
            float length = drip.Length * eased;
            Vector2 tip = drip.Start + down * length;
            float bead = drip.Width * Mathf.Lerp(0.6f, 1.1f, progress);
            int v = i * VerticesPerDrip;
            dripVertices[v] = drip.Start + across * drip.Width;
            dripVertices[v + 1] = drip.Start - across * drip.Width;
            dripVertices[v + 2] = tip - across * (drip.Width * 0.7f);
            dripVertices[v + 3] = tip + across * (drip.Width * 0.7f);
            dripVertices[v + 4] = tip;
            for (int k = 0; k < BulbPoints; k++)
            {
                float angle = k / (float)BulbPoints * Mathf.PI * 2f;
                dripVertices[v + 5 + k] = tip + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * bead;
            }
        }
        dripMesh.vertices = dripVertices;
        dripMesh.RecalculateBounds();
        return done;
    }

    // Both windings, so the shape shows from either side without a two-sided shader.
    private static int AddTriangle(int[] triangles, int index, int a, int b, int c)
    {
        triangles[index] = a; triangles[index + 1] = b; triangles[index + 2] = c;
        triangles[index + 3] = a; triangles[index + 4] = c; triangles[index + 5] = b;
        return index + 6;
    }

    private static void SetUpRenderer(MeshRenderer target, Material material)
    {
        target.sharedMaterial = material;
        target.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        target.receiveShadows = false;
    }

    private static float Lerp(float a, float b, System.Random random) => a + (b - a) * (float)random.NextDouble();

    private void OnDestroy()
    {
        if (ownMesh != null) Destroy(ownMesh);
        if (dripMesh != null) Destroy(dripMesh);
    }
}
