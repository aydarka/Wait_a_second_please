using System;
using System.Collections.Generic;
using UnityEngine;

// The agreed enemy death, in game time so it hangs in slow motion: the hit pose (chest snaps back along the
// shot, head back, arms out) and then a rag doll pushed along the shot that falls wherever it falls and stays
// lying until the player has run past; the hat and the tommy gun fly off as loose objects. Blood: a flat red
// flash bursts behind the silhouette for a blink of real time and a cone of drops flies on along the shot,
// falling in arcs. The stain takes the shot's direction: a burst where the blood meets a wall head-on, long
// streaks where it glances along it, a smear on the road; on a wall a few runs creep slowly down, and a pool
// may spread under the body once it lies still. Size and shape vary from death to death.
// EnemyGunman owns the living pose; this class adds the hit pose, the fall, the props and the blood.
[Serializable]
public sealed class EnemyDeath
{
    // Blood reaches a surface and its stain appears: the point and the surface's outward normal. For sound.
    public static event Action<Vector3, Vector3> BloodLanded;

    [SerializeField] private Transform hat;
    [SerializeField, Tooltip("Flat red without a rim, such as the enemy shader with red colours and no rim width.")]
    private Material bloodMaterial;

    [Header("Hit pose, then the rag doll")]
    [SerializeField, Min(0.01f), Tooltip("Hit pose before the body goes limp, game seconds.")] private float hitPoseTime = 0.12f;
    [SerializeField, Tooltip("Chest snapping back along the shot, degrees.")] private float hitLean = 30f;
    [SerializeField, Tooltip("Head going further back, degrees.")] private float hitHeadSnap = 25f;
    [SerializeField, Tooltip("Arms flying up and out, degrees.")] private float hitArmsOut = 55f;
    [SerializeField, Min(0f), Tooltip("Push along the shot when the body goes limp; parts get their share of it.")]
    private float push = 1f;

    [Header("Blood")]
    [SerializeField, Min(0f), Tooltip("Width of the flash behind the chest, metres.")] private float splashSize = 1.4f;
    [SerializeField, Min(0.01f), Tooltip("How long the flash shows, real seconds: a blink however slow the game runs.")]
    private float flashTime = 0.12f;
    [SerializeField, Min(0f), Tooltip("How far behind the chest the flash bursts, metres.")] private float splashBehind = 0.6f;
    [SerializeField, Min(0f), Tooltip("Width of the stain left behind, metres; each death varies it by a quarter either way.")]
    private float stainSize = 1.6f;
    [SerializeField, Min(0f), Tooltip("Farthest wall along the shot that gets the stain, metres.")] private float stainReach = 8f;
    [SerializeField, Range(0f, 1f), Tooltip("Chance of a pool spreading under the body once it lies still.")]
    private float poolChance = 0.6f;

    [Header("Spray: drops flying on along the shot")]
    [SerializeField, Min(0)] private int sprayDrops = 18;
    [SerializeField, Range(0f, 60f), Tooltip("Half-angle of the cone the drops fly in, degrees.")] private float sprayCone = 20f;
    [SerializeField, Tooltip("Speed of the drops (min, max), metres per second.")] private Vector2 spraySpeed = new Vector2(4f, 8f);
    [SerializeField, Min(0f), Tooltip("Length of a drop at full speed, metres; slower drops are rounder. Comic-sized to read from afar.")]
    private float dropLength = 0.35f;
    [SerializeField, Min(0f)] private float dropWidth = 0.1f;

    [Header("Runs down a wall")]
    [SerializeField, Tooltip("Number of runs (min, max) under a stain on a wall.")] private Vector2Int dripCount = new Vector2Int(1, 4);
    [SerializeField, Tooltip("Length of a run below the stain (min, max), metres.")] private Vector2 dripLength = new Vector2(0.4f, 1.2f);
    [SerializeField, Tooltip("Time a run takes to creep its full length (min, max), game seconds.")]
    private Vector2 dripTime = new Vector2(2f, 5f);

    [Header("Hat and gun flying off")]
    [SerializeField, Tooltip("Launch speed of the hat: backwards and upwards, metres per second.")]
    private Vector2 hatLaunch = new Vector2(1.6f, 3f);
    [SerializeField, Tooltip("Spin of the flying hat, degrees per second.")] private float hatSpin = 540f;
    [SerializeField, Tooltip("Launch speed of the gun out of the hand: backwards and upwards, metres per second.")]
    private Vector2 gunLaunch = new Vector2(1.2f, 2.2f);

    private const float SprayLifetime = 2f;
    private const float PoolLatest = 2.5f;

    // A part that flies off as a loose object and goes back on its bone for the next life.
    private struct Prop
    {
        public Transform Item;
        public Transform Parent;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation;
        public Rigidbody Body;
        public BoxCollider Shape;
    }

    private readonly EnemyRagdoll ragdoll = new EnemyRagdoll();
    private Prop hatProp;
    private Prop gunProp;
    private float age = -1f;
    private Vector3 back;
    private Vector3 sprayDirection;
    private float floor;
    private LayerMask walls;
    private GameObject splash;
    private Mesh splashMesh;
    private Vector3 splashCentre;
    private float splashRoll;
    private float flashStart;
    private bool poolPending;
    private float poolSize;

    private GameObject spray;
    private Mesh sprayMesh;
    private Vector3[] dropPositions;
    private Vector3[] dropVelocities;
    private float[] dropScales;
    private bool[] dropsFlying;
    private Vector3[] sprayVertices;

    private BloodStain stain;
    private float stainDelay;

    public bool IsValid => hat != null && bloodMaterial != null;

    public bool IsActive => age >= 0f;

    // True while the gunman should still pose the body: the hit pose, before the rag doll takes over.
    public bool Posing => age >= 0f && !ragdoll.IsActive;

    // Call once with the prefab's pose: the enemy, and the gun that flies out of its hand.
    public void Capture(Transform root, Transform gun)
    {
        hatProp = CaptureProp(hat);
        gunProp = CaptureProp(gun);
        ragdoll.Capture(root);
    }

    private static Prop CaptureProp(Transform item)
    {
        return item == null ? new Prop() : new Prop
        {
            Item = item, Parent = item.parent, LocalPosition = item.localPosition, LocalRotation = item.localRotation,
        };
    }

    // Puts everything back for a pooled enemy that comes alive again.
    public void ResetState()
    {
        age = -1f;
        ReturnProp(ref hatProp);
        ReturnProp(ref gunProp);
        ragdoll.Clear();
        if (splash != null) splash.SetActive(false);
        if (spray != null) spray.SetActive(false);
        poolPending = false;
        // A stain that never got shown belongs to a death that was cut short.
        DropUnshown(ref stain);
    }

    private static void LaunchProp(ref Prop prop, Vector3 velocity, Vector3 spin, float mass)
    {
        if (prop.Item == null) return;
        prop.Item.SetParent(null, true);
        prop.Shape = prop.Item.gameObject.AddComponent<BoxCollider>();
        prop.Body = prop.Item.gameObject.AddComponent<Rigidbody>();
        prop.Body.mass = mass;
        prop.Body.interpolation = RigidbodyInterpolation.Interpolate;
        prop.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        prop.Body.linearVelocity = velocity;
        prop.Body.angularVelocity = spin;
    }

    private static void ReturnProp(ref Prop prop)
    {
        if (prop.Item == null) return;
        if (prop.Body != null)
        {
            prop.Body.isKinematic = true;
            prop.Body.detectCollisions = false;
            UnityEngine.Object.Destroy(prop.Body);
        }
        if (prop.Shape != null) UnityEngine.Object.Destroy(prop.Shape);
        prop.Body = null;
        prop.Shape = null;
        prop.Item.SetParent(prop.Parent, false);
        prop.Item.SetLocalPositionAndRotation(prop.LocalPosition, prop.LocalRotation);
    }

    private static void DropUnshown(ref BloodStain target)
    {
        if (target != null && !target.gameObject.activeSelf) UnityEngine.Object.Destroy(target.gameObject);
        target = null;
    }

    public void Begin(Transform root, Vector3 shotDirection, Vector3 chest, float floorHeight, LayerMask wallLayers)
    {
        age = 0f;
        floor = floorHeight;
        walls = wallLayers;
        back = new Vector3(shotDirection.x, 0f, shotDirection.z);
        back = back.sqrMagnitude > 0.0001f ? back.normalized : -root.forward;
        sprayDirection = shotDirection.sqrMagnitude > 0.0001f ? shotDirection.normalized : back;
        var random = new System.Random(UnityEngine.Random.Range(int.MinValue, int.MaxValue));

        // The hat and the gun leave at the hit, before the body goes limp.
        Vector3 side = root.right * UnityEngine.Random.Range(-0.6f, 0.6f);
        Vector3 hatSpinAxis = (root.right + UnityEngine.Random.insideUnitSphere * 0.5f).normalized;
        LaunchProp(ref hatProp, back * hatLaunch.x + Vector3.up * hatLaunch.y + side,
            hatSpinAxis * (hatSpin * Mathf.Deg2Rad), 0.3f);
        LaunchProp(ref gunProp, back * gunLaunch.x + Vector3.up * gunLaunch.y - side + root.right * 0.8f,
            UnityEngine.Random.onUnitSphere * 6f, 4f);

        if (splash == null) splash = CreateBloodObject("Blood Splash");
        if (splashMesh != null) UnityEngine.Object.Destroy(splashMesh);
        splashMesh = BuildSplat(random, 1.3f, 55f, 8, 0);
        splash.GetComponent<MeshFilter>().sharedMesh = splashMesh;
        splashCentre = chest + back * splashBehind;
        splashRoll = Lerp(0f, 360f, random);
        flashStart = Time.unscaledTime;
        splash.transform.position = splashCentre;
        splash.transform.localScale = Vector3.zero;
        splash.SetActive(true);

        LaunchSpray(chest + sprayDirection * 0.2f, random);
        PlaceStains(root, chest, random);
    }

    private GameObject CreateBloodObject(string name)
    {
        var holder = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        var holderRenderer = holder.GetComponent<MeshRenderer>();
        holderRenderer.sharedMaterial = bloodMaterial;
        holderRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        holderRenderer.receiveShadows = false;
        return holder;
    }

    // The stain lands where the blood would: on the first wall along the shot, or on the road behind the body.
    // How the blood meets the surface shapes it: head-on it bursts, at a glancing angle it streaks.
    private void PlaceStains(Transform root, Vector3 chest, System.Random random)
    {
        float size = stainSize * Lerp(0.75f, 1.25f, random);
        stain = null;
        if (walls.value != 0 &&
            Physics.Raycast(chest, sprayDirection, out RaycastHit hit, stainReach, walls, QueryTriggerInteraction.Ignore))
        {
            float facing = Mathf.Clamp01(Vector3.Dot(-sprayDirection, hit.normal));
            float elongation = Mathf.Clamp(1f / Mathf.Max(facing, 0.25f), 1f, 4f);
            float spread = Mathf.Lerp(40f, 8f, (elongation - 1f) / 3f);
            Quaternion rotation = SurfaceRotation(hit.normal, Vector3.ProjectOnPlane(sprayDirection, hit.normal), random);
            Mesh mesh = BuildSplat(random, elongation, spread, random.Next(10, 21), random.Next(1, 3) + Mathf.RoundToInt(elongation));
            float wallSize = Mathf.Min(size, FitOnSurface(hit));
            stain = BloodStain.Create(mesh, bloodMaterial, hit.point + hit.normal * 0.01f, rotation, wallSize, hit.normal);
            if (Mathf.Abs(hit.normal.y) < 0.5f)
                stain.AddDrips(random.Next(dripCount.x, Mathf.Max(dripCount.x, dripCount.y) + 1), dripLength, dripTime,
                    bloodMaterial, random);
            float speed = Mathf.Max(0.1f, (spraySpeed.x + spraySpeed.y) * 0.5f);
            stainDelay = Mathf.Clamp(hit.distance / speed, 0.06f, 1f);
        }
        else
        {
            stain = GroundStain(root, random, size, Lerp(1.8f, 2.8f, random), Lerp(0.9f, 1.6f, random));
            stainDelay = 0.3f;
        }
        if (stain != null) stain.gameObject.SetActive(false);
        // The pool waits for the body to come to rest, wherever the fall takes it.
        poolPending = random.NextDouble() < poolChance;
        poolSize = size * 0.6f;
    }

    // A pool spreading under the body once it lies still (or soon enough if it keeps sliding), on whatever it
    // lies on: the road, a balcony, the roof of a car.
    private void SpreadPool()
    {
        poolPending = false;
        Vector3 under = ragdoll.PelvisPosition;
        if (!Physics.Raycast(under + Vector3.up * 0.3f, Vector3.down, out RaycastHit ground, 2f,
                EnemyRagdoll.SurfaceMask(walls), QueryTriggerInteraction.Ignore))
            return;
        var random = new System.Random(UnityEngine.Random.Range(int.MinValue, int.MaxValue));
        Mesh mesh = BuildSplat(random, Lerp(1.1f, 1.5f, random), 50f, random.Next(3, 7), 0);
        var pool = BloodStain.Create(mesh, bloodMaterial, ground.point + ground.normal * 0.012f,
            SurfaceRotation(ground.normal, back, random), poolSize, ground.normal);
        BloodLanded?.Invoke(pool.transform.position, pool.Normal);
    }

    // A stain is a flat shape, not a decal: on a narrow pier or door it would hang past the edge in the air.
    // Its blob reaches about 0.45 of its size from the centre, so it is kept within the nearest side or top edge.
    private static float FitOnSurface(RaycastHit hit)
    {
        Bounds box = hit.collider.bounds;
        Vector3 across = Vector3.Cross(Vector3.up, hit.normal);
        if (across.sqrMagnitude < 0.01f) return float.PositiveInfinity;
        across.Normalize();
        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, hit.normal).normalized;
        float room = Mathf.Min(EdgeDistance(box, hit.point, across), EdgeDistance(box, hit.point, -across),
            EdgeDistance(box, hit.point, up));
        return Mathf.Max(0.6f, room / 0.45f);
    }

    // How far from a point inside the box its edge lies in a direction.
    private static float EdgeDistance(Bounds box, Vector3 point, Vector3 direction)
    {
        float distance = float.PositiveInfinity;
        for (int axis = 0; axis < 3; axis++)
        {
            if (Mathf.Abs(direction[axis]) < 0.0001f) continue;
            float edge = direction[axis] > 0f ? box.max[axis] : box.min[axis];
            distance = Mathf.Min(distance, Mathf.Max(0f, (edge - point[axis]) / direction[axis]));
        }
        return distance;
    }

    // A smear on the road, stretched along the shot. It stops short of a wall behind the body: the shot often
    // runs towards the facade, and on a balcony or fire escape the full distance would put the stain inside it.
    private BloodStain GroundStain(Transform root, System.Random random, float size, float elongation, float distance)
    {
        Vector3 feet = new Vector3(root.position.x, floor + 0.01f, root.position.z);
        if (walls.value != 0 && Physics.Raycast(feet + Vector3.up * 0.3f, back, out RaycastHit wall, distance + size, walls,
                QueryTriggerInteraction.Ignore))
            distance = Mathf.Clamp(wall.distance - 0.35f * size, 0f, distance);
        Vector3 position = feet + back * distance;
        Vector3 normal = Vector3.up;
        // On the street's actual ground where there is one: the kerb, an alley floor or a landing.
        if (Physics.Raycast(position + Vector3.up * 0.5f, Vector3.down, out RaycastHit ground, 1f,
                EnemyRagdoll.SurfaceMask(walls), QueryTriggerInteraction.Ignore))
        {
            position = ground.point + ground.normal * 0.01f;
            normal = ground.normal;
        }
        Mesh mesh = BuildSplat(random, elongation, 14f, random.Next(6, 13), random.Next(1, 4));
        return BloodStain.Create(mesh, bloodMaterial, position, SurfaceRotation(normal, back, random), size, normal);
    }

    // The splat lies in its local XY plane with +X along the blood's travel over the surface.
    private static Quaternion SurfaceRotation(Vector3 normal, Vector3 along, System.Random random)
    {
        Vector3 z = -normal.normalized;
        Vector3 x = Vector3.ProjectOnPlane(along, z);
        if (x.sqrMagnitude < 0.0001f)
        {
            // Straight at the surface: no travel across it, any turn will do.
            Vector3 any = Mathf.Abs(z.y) < 0.9f ? Vector3.up : Vector3.forward;
            x = Quaternion.AngleAxis(Lerp(0f, 360f, random), z) * Vector3.Cross(any, z);
        }
        x.Normalize();
        return Quaternion.LookRotation(z, Vector3.Cross(z, x));
    }

    private void LaunchSpray(Vector3 origin, System.Random random)
    {
        int count = Mathf.Max(0, sprayDrops);
        if (count == 0) return;
        if (spray == null)
        {
            spray = CreateBloodObject("Blood Spray");
            sprayMesh = new Mesh { name = "Blood Spray" };
            sprayMesh.MarkDynamic();
            spray.GetComponent<MeshFilter>().sharedMesh = sprayMesh;
        }
        if (dropPositions == null || dropPositions.Length != count)
        {
            dropPositions = new Vector3[count];
            dropVelocities = new Vector3[count];
            dropScales = new float[count];
            dropsFlying = new bool[count];
            sprayVertices = new Vector3[count * 4];
            var triangles = new int[count * 12];
            for (int i = 0; i < count; i++)
            {
                int v = i * 4, t = i * 12;
                triangles[t] = v; triangles[t + 1] = v + 1; triangles[t + 2] = v + 2;
                triangles[t + 3] = v; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
                triangles[t + 6] = v; triangles[t + 7] = v + 2; triangles[t + 8] = v + 1;
                triangles[t + 9] = v; triangles[t + 10] = v + 3; triangles[t + 11] = v + 2;
            }
            sprayMesh.Clear();
            sprayMesh.vertices = sprayVertices;
            sprayMesh.triangles = triangles;
        }

        Vector3 tiltAxis = Vector3.Cross(sprayDirection, Vector3.up);
        if (tiltAxis.sqrMagnitude < 0.0001f) tiltAxis = Vector3.right;
        tiltAxis.Normalize();
        for (int i = 0; i < count; i++)
        {
            float tilt = sprayCone * Mathf.Sqrt((float)random.NextDouble());
            Vector3 direction = Quaternion.AngleAxis(Lerp(0f, 360f, random), sprayDirection) *
                (Quaternion.AngleAxis(tilt, tiltAxis) * sprayDirection);
            dropVelocities[i] = direction * Lerp(spraySpeed.x, Mathf.Max(spraySpeed.x, spraySpeed.y), random);
            dropPositions[i] = origin + direction * Lerp(0f, 0.1f, random);
            dropScales[i] = Lerp(0.6f, 1.4f, random);
            dropsFlying[i] = true;
        }
        spray.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        spray.SetActive(true);
    }

    public void Advance(float deltaTime)
    {
        if (age < 0f) return;
        float dt = Mathf.Max(0f, deltaTime);
        age += dt;
        if (ragdoll.IsActive)
        {
            if (poolPending && age > hitPoseTime + 0.4f && (ragdoll.PelvisSpeed < 0.5f || age > PoolLatest)) SpreadPool();
        }
        if (spray == null || !spray.activeSelf) return;
        Vector3 gravity = Physics.gravity;
        for (int i = 0; i < dropsFlying.Length; i++)
        {
            if (!dropsFlying[i]) continue;
            Vector3 from = dropPositions[i];
            dropVelocities[i] += gravity * dt;
            Vector3 to = from + dropVelocities[i] * dt;
            dropPositions[i] = to;
            // A drop ends where it meets a wall or the road; the stain stands for it there.
            // Drops thrown off a balcony fall on to the street below; the lifetime catches any that find nothing.
            if (age > SprayLifetime || Physics.Linecast(from, to, EnemyRagdoll.SurfaceMask(walls), QueryTriggerInteraction.Ignore))
                dropsFlying[i] = false;
        }
    }

    // Runs after the gunman has posed the living body for this frame: lays the hit pose over it and, once the
    // pose has had its moment, lets the rag doll take the body.
    public void PoseHit(Transform root)
    {
        if (!Posing) return;
        float weight = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / (hitPoseTime * 0.4f)));
        ragdoll.ApplyHitPose(root, back, weight, hitLean, hitHeadSnap, hitArmsOut);
        if (age >= hitPoseTime) ragdoll.Begin(root, sprayDirection * push);
    }

    // The blood, every frame of a death: the flash, the drops, the stains as they land.
    public void AfterPose(Camera view)
    {
        if (age < 0f) return;
        // The flash is a blink in real time, a comic "hit" frame that the drops fly out of; it never hangs.
        float flash = (Time.unscaledTime - flashStart) / flashTime;
        if (flash >= 1f) splash.SetActive(false);
        else if (view != null)
        {
            float grown = Mathf.Clamp01(flash / 0.35f);
            grown = 1f - (1f - grown) * (1f - grown);
            splash.transform.localScale = new Vector3(1.25f, 1f, 1f) * (splashSize * grown);
            splash.transform.rotation = FacingView(splashCentre, view);
        }

        if (view != null) DrawSpray(view);
        ShowWhenDue(stain, stainDelay);
    }

    // The splash faces the camera with its long side along the shot as the camera sees it.
    private Quaternion FacingView(Vector3 position, Camera view)
    {
        Vector3 forward = position - view.transform.position;
        Vector3 across = Vector3.ProjectOnPlane(sprayDirection, forward.normalized);
        if (across.sqrMagnitude < 0.02f)
            return Quaternion.LookRotation(forward, Vector3.up) * Quaternion.AngleAxis(splashRoll, Vector3.forward);
        return Quaternion.LookRotation(forward, Vector3.Cross(forward, across));
    }

    // Each drop is a small streak along its flight as the camera sees it; fast drops are long, slow ones round.
    private void DrawSpray(Camera view)
    {
        if (spray == null || !spray.activeSelf) return;
        Vector3 eye = view.transform.position;
        float topSpeed = Mathf.Max(0.1f, spraySpeed.y);
        bool any = false;
        for (int i = 0; i < dropsFlying.Length; i++)
        {
            Vector3 p = dropPositions[i];
            int v = i * 4;
            if (!dropsFlying[i])
            {
                sprayVertices[v] = sprayVertices[v + 1] = sprayVertices[v + 2] = sprayVertices[v + 3] = p;
                continue;
            }
            any = true;
            Vector3 toEye = (eye - p).normalized;
            Vector3 axis = Vector3.ProjectOnPlane(dropVelocities[i], toEye);
            axis = axis.sqrMagnitude > 0.000001f ? axis.normalized : view.transform.up;
            Vector3 side = Vector3.Cross(axis, toEye).normalized;
            float width = dropWidth * dropScales[i];
            float half = 0.5f * Mathf.Lerp(width, dropLength * dropScales[i], Mathf.Clamp01(dropVelocities[i].magnitude / topSpeed));
            float halfWidth = 0.5f * width;
            sprayVertices[v] = p + axis * half + side * halfWidth;
            sprayVertices[v + 1] = p + axis * half - side * halfWidth;
            sprayVertices[v + 2] = p - axis * half - side * halfWidth;
            sprayVertices[v + 3] = p - axis * half + side * halfWidth;
        }
        sprayMesh.vertices = sprayVertices;
        sprayMesh.RecalculateBounds();
        if (!any) spray.SetActive(false);
    }

    // A stain shows when the blood gets there: after the spray's flight to a wall, or soon on the road.
    private void ShowWhenDue(BloodStain target, float delay)
    {
        if (target == null || target.gameObject.activeSelf || age < delay) return;
        target.gameObject.SetActive(true);
        BloodLanded?.Invoke(target.transform.position, target.Normal);
    }

    // A comic splat in the XY plane, about one unit across, visible from both sides. The blob leans along +X,
    // the blood's travel; drops fly out in a cone around +X, smaller and longer the farther they land, and
    // streaks run along it. Elongation 1 bursts round, 4 is a long glancing streak.
    private static Mesh BuildSplat(System.Random random, float elongation, float spreadDegrees, int droplets, int streaks)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        float stretch = 1f + 0.35f * (elongation - 1f);
        AddBlob(vertices, triangles, Vector2.zero, 0.3f, 28, stretch, random);
        float spread = spreadDegrees * Mathf.Deg2Rad;
        float reach = 0.35f + 0.3f * elongation;
        for (int i = 0; i < droplets; i++)
        {
            float angle = ((float)random.NextDouble() + (float)random.NextDouble() - 1f) * spread;
            Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float travel = (float)random.NextDouble();
            float distance = 0.42f + travel * reach;
            float width = Mathf.Lerp(0.06f, 0.012f, travel) * Lerp(0.6f, 1.4f, random);
            float length = width * (1f + 0.6f * (elongation - 1f) + travel * 1.5f);
            AddDrop(vertices, triangles, direction * distance, direction, length, width);
        }
        for (int i = 0; i < streaks; i++)
        {
            float angle = ((float)random.NextDouble() * 2f - 1f) * spread * 0.35f;
            Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float start = Lerp(0.2f, 0.32f, random);
            float length = Lerp(0.25f, 0.45f, random) * elongation;
            AddDrop(vertices, triangles, direction * (start + length * 0.5f), direction, length * 0.5f, Lerp(0.012f, 0.03f, random));
        }
        // A couple of fine drops thrown off to the sides and back.
        for (int i = 0; i < 2; i++)
        {
            float angle = Lerp(0f, Mathf.PI * 2f, random);
            Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float size = Lerp(0.012f, 0.025f, random);
            AddDrop(vertices, triangles, direction * Lerp(0.34f, 0.44f, random), direction, size, size);
        }
        var mesh = new Mesh { name = "Blood Splat" };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    // An irregular blob: a lumpy outline with a few spikes of different lengths, more of them towards +X,
    // and pulled forward along +X by the stretch. No two come out alike.
    private static void AddBlob(List<Vector3> vertices, List<int> triangles, Vector2 centre, float radius, int points,
        float stretch, System.Random random)
    {
        int first = vertices.Count;
        vertices.Add(centre);
        float phaseA = Lerp(0f, 6.3f, random), phaseB = Lerp(0f, 6.3f, random);
        int lobesA = random.Next(2, 4), lobesB = random.Next(4, 7);
        for (int i = 0; i < points; i++)
        {
            float angle = i / (float)points * Mathf.PI * 2f;
            float lumps = 0.16f * Mathf.Sin(lobesA * angle + phaseA) + 0.08f * Mathf.Sin(lobesB * angle + phaseB);
            float reach = radius * (0.9f + lumps + 0.12f * (float)random.NextDouble());
            // Spikes favour the direction the blood travels.
            float spikeChance = 0.1f + 0.2f * Mathf.Max(0f, Mathf.Cos(angle));
            if (random.NextDouble() < spikeChance) reach *= Lerp(1.2f, 1.75f, random);
            Vector2 point = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * reach;
            if (point.x > 0f) point.x *= stretch;
            vertices.Add(centre + point);
        }
        Fan(triangles, first, points);
    }

    // An ellipse along the direction: half-length along it, half-width across.
    private static void AddDrop(List<Vector3> vertices, List<int> triangles, Vector2 centre, Vector2 direction,
        float halfLength, float halfWidth)
    {
        const int points = 8;
        int first = vertices.Count;
        vertices.Add(centre);
        Vector2 across = new Vector2(-direction.y, direction.x);
        for (int i = 0; i < points; i++)
        {
            float angle = i / (float)points * Mathf.PI * 2f;
            vertices.Add(centre + direction * (Mathf.Cos(angle) * halfLength) + across * (Mathf.Sin(angle) * halfWidth));
        }
        Fan(triangles, first, points);
    }

    // Both windings, so the splat shows from either side without a two-sided shader.
    private static void Fan(List<int> triangles, int first, int points)
    {
        for (int i = 0; i < points; i++)
        {
            int a = first + 1 + i;
            int b = first + 1 + (i + 1) % points;
            triangles.Add(first); triangles.Add(a); triangles.Add(b);
            triangles.Add(first); triangles.Add(b); triangles.Add(a);
        }
    }

    private static float Lerp(float a, float b, System.Random random) => a + (b - a) * (float)random.NextDouble();
}
