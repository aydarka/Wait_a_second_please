using System;
using System.Collections.Generic;
using UnityEngine;

// Where the player's counter-shot hits an enemy; each has its own reaction.
public enum HitZone { Chest, Head, RightShoulder, LeftShoulder }

// The agreed enemy death, in game time so it hangs in slow motion: the hit pose (chest snaps back along the
// shot, head back, arms out) and then a rag doll pushed along the shot that falls wherever it falls and stays
// lying until the player has run past; the hat and the pistol fly off as loose objects. Blood: a flat red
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

    [Header("Hit pose, then the rag doll shoved along the shot")]
    [SerializeField, Min(0.01f), Tooltip("Hit pose before the body goes limp, game seconds.")] private float hitPoseTime = 0.12f;
    [SerializeField, Min(0f), Tooltip("Scales every shove and blow below: 1 is a heavy body pushed hard, not thrown fast.")]
    private float push = 1f;
    // Per hit zone (chest, head, right shoulder, left shoulder): the pose, the speed of the whole body along
    // the shot (m/s) and the extra blow at the point hit (kg m/s): on the chest it shoves harder, on the head it
    // snaps it back while the body sinks, on a shoulder it spins the body round.
    private static readonly EnemyRagdoll.HitPose[] ZonePoses =
    {
        new EnemyRagdoll.HitPose { Lean = 30f, HeadSnap = 25f, LeftArm = 55f, RightArm = 55f, Twist = 0f },
        new EnemyRagdoll.HitPose { Lean = 12f, HeadSnap = 70f, LeftArm = 35f, RightArm = 35f, Twist = 0f },
        new EnemyRagdoll.HitPose { Lean = 18f, HeadSnap = 15f, LeftArm = 20f, RightArm = 70f, Twist = 25f },
        new EnemyRagdoll.HitPose { Lean = 18f, HeadSnap = 15f, LeftArm = 70f, RightArm = 20f, Twist = -25f },
    };
    // Hard enough that the body really flies off: the shot must feel powerful.
    private static readonly float[] ZoneShove = { 4.5f, 2.4f, 3.6f, 3.6f };
    private static readonly float[] ZoneBlow = { 40f, 25f, 70f, 70f };
    // A blow to the shoulder turns the whole body: degrees in the hit pose, then a rigid spin about the
    // vertical while it falls (radians per second). Positive: the right side goes back. The left side spins
    // weaker because the body turns more easily that way; measured 2026-11-19: about 105° by 0.3 s on both
    // sides, by 1 s right 180°, left 220°.
    private static readonly float[] ZoneBodyTurn = { 0f, 0f, 55f, -55f };
    private static readonly float[] ZoneSpin = { 0f, 0f, 7.5f, -5.5f };
    // A head shot throws the head back on its own, radians per second.
    private const float HeadThrowBack = 9f;
    [SerializeField, Range(0f, 1f), Tooltip("Upward share of the shove, so the body is lifted and flies rather than slides.")]
    private float lift = 0.5f;
    [SerializeField, Range(0f, 1f), Tooltip("High up, share of the shove that goes out towards the street, so the body goes over the street-side railing more often.")]
    private float towardStreet = 0.6f;
    private static readonly string[] ZoneBone = { "spine2", "head1", "spine2", "spine2" };
    private static readonly string[] ZonePointBone = { "spine2", "head1", "arm1_R", "arm1_L" };

    [Header("From a height")]
    [SerializeField, Min(0f), Tooltip("An enemy standing this high or higher may end up hanging over a railing, metres.")]
    private float heightToFall = 1.5f;
    [SerializeField, Range(0f, 1f), Tooltip("Chance the body is caught by its hips when the shot throws them over a railing or a landing's edge; otherwise it goes over.")]
    private float hangChance = 0.65f;
    [SerializeField, Tooltip("Time between drops falling from a hanging body (min, max), game seconds.")]
    private Vector2 hangDripInterval = new Vector2(0.3f, 0.6f);
    [SerializeField, Min(0f), Tooltip("How long a hanging body keeps dripping, game seconds.")]
    private float hangDripTime = 5f;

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
    private HitZone zone;
    // Where the body is flung, level: along the shot, and high up partly out towards the street.
    private Vector3 fling;
    // A death from a height: the railing ahead along the shot, whether the hips catch on it, and the drips.
    private bool high;
    private bool hang;
    private bool pinned;
    private bool hasRail;
    private Vector3 railPlane;
    private float railTop;
    private float pinnedAt;
    private float nextHangDrip;

    private GameObject spray;
    private Mesh sprayMesh;
    private Vector3[] dropPositions;
    private Vector3[] dropVelocities;
    private float[] dropScales;
    private float[] dropAges;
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
        high = hang = pinned = false;
        // A stain that never got shown belongs to a death that was cut short.
        DropUnshown(ref stain);
    }

    private static void LaunchProp(ref Prop prop, Vector3 velocity, Vector3 spin, float mass)
    {
        if (prop.Item == null) return;
        prop.Item.SetParent(null, true);
        prop.Shape = prop.Item.gameObject.AddComponent<BoxCollider>();
        // A prop whose mesh sits on a child (the pistol hangs from a holder on its barrel's axis) gets a box
        // round that child instead of the unit default.
        if (prop.Item.GetComponent<MeshFilter>() == null) FitBoxToChildren(prop.Shape);
        prop.Body = prop.Item.gameObject.AddComponent<Rigidbody>();
        prop.Body.mass = mass;
        prop.Body.interpolation = RigidbodyInterpolation.Interpolate;
        prop.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        prop.Body.linearVelocity = velocity;
        prop.Body.angularVelocity = spin;
    }

    private static void FitBoxToChildren(BoxCollider box)
    {
        var holder = box.transform;
        bool any = false;
        var bounds = new Bounds();
        foreach (var child in holder.GetComponentsInChildren<MeshFilter>())
        {
            if (child.sharedMesh == null) continue;
            Bounds local = child.sharedMesh.bounds;
            Vector3 min = local.min, max = local.max;
            for (int corner = 0; corner < 8; corner++)
            {
                var point = new Vector3((corner & 1) == 0 ? min.x : max.x, (corner & 2) == 0 ? min.y : max.y,
                    (corner & 4) == 0 ? min.z : max.z);
                Vector3 inHolder = holder.InverseTransformPoint(child.transform.TransformPoint(point));
                if (!any) { bounds = new Bounds(inHolder, Vector3.zero); any = true; }
                else bounds.Encapsulate(inHolder);
            }
        }
        if (!any) return;
        box.center = bounds.center;
        box.size = Vector3.Max(bounds.size, Vector3.one * 0.02f);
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

    // The hit lands at a point of the body (hitPoint, in the given zone) along the shot's direction.
    public void Begin(Transform root, Vector3 shotDirection, Vector3 hitPoint, HitZone hitZone, float floorHeight,
        LayerMask wallLayers)
    {
        age = 0f;
        floor = floorHeight;
        walls = wallLayers;
        zone = hitZone;
        back = new Vector3(shotDirection.x, 0f, shotDirection.z);
        back = back.sqrMagnitude > 0.0001f ? back.normalized : -root.forward;
        sprayDirection = shotDirection.sqrMagnitude > 0.0001f ? shotDirection.normalized : back;
        var random = new System.Random(UnityEngine.Random.Range(int.MinValue, int.MaxValue));

        // High up, the shot may throw the hips over a railing or a landing's edge ahead; then they may catch.
        high = floorHeight >= heightToFall;
        fling = back;
        if (high && Mathf.Abs(root.position.x) > 5f)
            fling = (back + new Vector3(-Mathf.Sign(root.position.x), 0f, 0f) * towardStreet).normalized;
        hang = high && UnityEngine.Random.value < hangChance;
        pinned = false;
        hasRail = high && FindRail(root.position, floorHeight);

        // The hat and the gun leave at the hit, before the body goes limp; a head shot sends the hat higher.
        Vector3 side = root.right * UnityEngine.Random.Range(-0.6f, 0.6f);
        Vector3 hatSpinAxis = (root.right + UnityEngine.Random.insideUnitSphere * 0.5f).normalized;
        float hatLift = zone == HitZone.Head ? 1.5f : 1f;
        LaunchProp(ref hatProp, fling * hatLaunch.x + Vector3.up * (hatLaunch.y * hatLift) + side,
            hatSpinAxis * (hatSpin * hatLift * Mathf.Deg2Rad), 0.3f);
        LaunchProp(ref gunProp, fling * gunLaunch.x + Vector3.up * gunLaunch.y - side + root.right * 0.8f,
            UnityEngine.Random.onUnitSphere * 6f, 4f);

        // The blood bursts out where the bullet hit: chest, head or shoulder.
        if (splash == null) splash = CreateBloodObject("Blood Splash");
        if (splashMesh != null) UnityEngine.Object.Destroy(splashMesh);
        splashMesh = BuildSplat(random, 1.3f, 55f, 8, 0);
        splash.GetComponent<MeshFilter>().sharedMesh = splashMesh;
        splashCentre = hitPoint + back * splashBehind;
        splashRoll = Lerp(0f, 360f, random);
        flashStart = Time.unscaledTime;
        splash.transform.position = splashCentre;
        splash.transform.localScale = Vector3.zero;
        splash.SetActive(true);

        LaunchSpray(hitPoint + sprayDirection * 0.2f, random);
        PlaceStains(root, hitPoint, random);
    }

    // Where the body can hang: a railing ahead where it is flung, open bars (on the ground layer, which bullets
    // pass) or a solid parapet; on a fire escape, which has no rail colliders, the landing's edge that way.
    private bool FindRail(Vector3 feet, float floorHeight)
    {
        int surfaces = EnemyRagdoll.SurfaceMask(walls);
        bool onFloor = Physics.Raycast(feet + Vector3.up * 0.3f, Vector3.down, out RaycastHit landing, 0.6f, surfaces,
            QueryTriggerInteraction.Ignore);
        float edge = onFloor ? EdgeDistance(landing.collider.bounds, feet, fling) : float.PositiveInfinity;

        // Swept from knee to chest height, so a railing is met whatever the spacing of its bars; far enough for
        // the far side of the bridge's deck.
        RaycastHit[] hits = Physics.BoxCastAll(feet + Vector3.up * 0.75f, new Vector3(0.02f, 0.45f, 0.02f), fling,
            Quaternion.LookRotation(fling), RailReach, surfaces, QueryTriggerInteraction.Ignore);
        float nearest = float.PositiveInfinity;
        Vector3 nearestPoint = feet;
        foreach (RaycastHit hit in hits)
        {
            // Zero distance: something the sweep started inside, not met on the way.
            if (hit.distance <= 0f || hit.distance >= nearest) continue;
            nearest = hit.distance;
            nearestPoint = hit.point;
        }
        if (nearest < RailReach && nearest <= edge + 0.2f)
        {
            // Its top is the highest bar met at the same place.
            float top = float.NegativeInfinity;
            foreach (RaycastHit hit in hits)
                if (hit.distance > 0f && hit.distance < nearest + 0.15f) top = Mathf.Max(top, hit.collider.bounds.max.y);
            // Taller than a railing: a wall, which the body meets without hanging.
            if (top - floorHeight >= 1.6f) return false;
            railPlane = nearestPoint;
            railTop = top;
            return true;
        }
        if (!onFloor) return false;
        railPlane = feet + fling * edge;
        railTop = landing.collider.bounds.max.y;
        return true;
    }

    private const float RailReach = 3.5f;

    // A railing or parapet standing on the floor, as against a fire escape landing's bare edge.
    private bool RailAboveFloor => hasRail && railTop - floor > 0.3f;

    // The shove with enough lift for the hips to pass the railing at the given height over its top, as a
    // thrown body flies. A railing too far off for the capped lift (across the bridge's deck) gets a faster
    // shove as well, so the hips get there before they fall short and slip under its middle bar.
    private Vector3 ThrowToRail(Vector3 velocity, float overTop)
    {
        Vector3 pelvis = ragdoll.PelvisPosition;
        float level = Vector3.Dot(velocity, fling) * PelvisShare;
        float distance = Vector3.Dot(railPlane - pelvis, fling) + 0.15f;
        if (level < 0.5f || distance <= 0f) return velocity;
        float time = distance / level;
        float rise = railTop + overTop - pelvis.y;
        float gravity = -Physics.gravity.y;
        float reach = MaxClearLift * PelvisShare;
        float room = reach * reach - 2f * gravity * rise;
        if (room > 0f)
        {
            // The longest flight in which the capped lift still clears the top.
            float longest = (reach + Mathf.Sqrt(room)) / gravity;
            if (time > longest)
            {
                float faster = Mathf.Min(time / longest, MaxClearPush);
                velocity.x *= faster;
                velocity.z *= faster;
                time /= faster;
            }
        }
        float needed = (rise + 0.5f * gravity * time * time) / time / PelvisShare;
        velocity.y = Mathf.Clamp(Mathf.Max(velocity.y, needed), 0f, MaxClearLift);
        return velocity;
    }

    // The share of the shove EnemyRagdoll gives the pelvis.
    private const float PelvisShare = 0.8f;
    private const float MaxClearLift = 5f;
    private const float MaxClearPush = 2f;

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
        float facing = 0f;
        float elongation = 1f;
        float wallFit = 0f;
        RaycastHit hit = default;
        bool onWall = walls.value != 0 &&
            Physics.Raycast(chest, sprayDirection, out hit, stainReach, walls, QueryTriggerInteraction.Ignore);
        if (onWall)
        {
            facing = Mathf.Clamp01(Vector3.Dot(-sprayDirection, hit.normal));
            elongation = Mathf.Clamp(1f / Mathf.Max(facing, 0.25f), 1f, 4f);
            wallFit = FitOnSurface(hit, sprayDirection, elongation);
            // Too narrow for any stain (a slab's edge): the blood goes on to the floor behind the body instead.
            onWall = wallFit >= MinWallStain;
        }
        if (onWall)
        {
            float spread = Mathf.Lerp(40f, 8f, (elongation - 1f) / 3f);
            Quaternion rotation = SurfaceRotation(hit.normal, Vector3.ProjectOnPlane(sprayDirection, hit.normal), random);
            Mesh mesh = BuildSplat(random, elongation, spread, random.Next(10, 21), random.Next(1, 3) + Mathf.RoundToInt(elongation));
            float wallSize = Mathf.Min(size, wallFit);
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
        // Above the street (a balcony, the deck, a car's roof) the pool keeps to the top it lies on; a body
        // draped over a railing's bar gets none.
        var random = new System.Random(UnityEngine.Random.Range(int.MinValue, int.MaxValue));
        float elongation = Lerp(1.1f, 1.5f, random);
        float size = poolSize;
        if (ground.point.y > 0.5f)
        {
            Bounds top = ground.collider.bounds;
            size = Mathf.Min(size, Mathf.Min(RoomOnTop(top, ground.point) / SplatReach,
                EdgeDistance(top, ground.point, back) / SplatAhead(elongation)));
            if (size < MinFloorStain) return;
        }
        Mesh mesh = BuildSplat(random, elongation, 50f, random.Next(3, 7), 0);
        var pool = BloodStain.Create(mesh, bloodMaterial, ground.point + ground.normal * 0.012f,
            SurfaceRotation(ground.normal, back, random), size, ground.normal);
        BloodLanded?.Invoke(pool.transform.position, pool.Normal);
    }

    // A stain is a flat shape, not a decal: on a narrow pier or door, or at the end of a facade, it would hang
    // past the edge in the air. Its blob reaches SplatReach of its size from the centre, so it is kept within
    // the nearest side or top edge (or every edge, under a deck or a balcony), and its drops and streaks,
    // which run on along the blood's travel, within the edge that way.
    private static float FitOnSurface(RaycastHit hit, Vector3 travel, float elongation)
    {
        Bounds box = hit.collider.bounds;
        float room;
        Vector3 across = Vector3.Cross(Vector3.up, hit.normal);
        if (across.sqrMagnitude < 0.01f)
        {
            room = RoomOnTop(box, hit.point);
        }
        else
        {
            across.Normalize();
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, hit.normal).normalized;
            room = Mathf.Min(EdgeDistance(box, hit.point, across), EdgeDistance(box, hit.point, -across),
                EdgeDistance(box, hit.point, up));
        }
        float fits = room / SplatReach;
        // Head-on the splat bursts every way and has no run to speak of.
        Vector3 run = Vector3.ProjectOnPlane(travel, hit.normal);
        if (run.sqrMagnitude > 0.1f)
            fits = Mathf.Min(fits, EdgeDistance(box, hit.point, run.normalized) / SplatAhead(elongation));
        return fits;
    }

    // Smaller than this a stain on a wall would not read; such a surface gets none.
    private const float MinWallStain = 0.6f;

    // How far a splat's blob reaches from its centre, as a share of its size.
    private const float SplatReach = 0.45f;

    // How far its drops and streaks run on ahead along the blood's travel, as a share of its size (BuildSplat).
    private static float SplatAhead(float elongation) => Mathf.Max(0.77f + 0.3f * elongation, 0.32f + 0.45f * elongation);
    private const float MinFloorStain = 0.4f;

    // The size and the distance behind the feet at which a stain on the floor stays on its top. The splat's
    // drops and streaks run on ahead along the blood's travel (BuildSplat), its blob reaches SplatReach the
    // other ways. Tries the wanted distance first, then nearer the body; where nothing fits the wanted size,
    // takes the spot with the most room and shrinks the stain to it.
    private float FitOnFloor(Bounds top, Vector3 feet, float elongation, float size, ref float distance)
    {
        float ahead = SplatAhead(elongation);
        Vector3 across = new Vector3(-back.z, 0f, back.x);
        float bestSize = 0f;
        float bestDistance = 0f;
        for (float d = distance; ; d = Mathf.Max(0f, d - 0.1f))
        {
            Vector3 point = feet + back * d;
            float fits = Mathf.Min(EdgeDistance(top, point, back) / ahead,
                Mathf.Min(EdgeDistance(top, point, -back), Mathf.Min(EdgeDistance(top, point, across),
                    EdgeDistance(top, point, -across))) / SplatReach);
            if (fits >= size)
            {
                distance = d;
                return size;
            }
            if (fits > bestSize)
            {
                bestSize = fits;
                bestDistance = d;
            }
            if (d <= 0f) break;
        }
        distance = bestDistance;
        return bestSize;
    }

    // Room on a level top (a balcony, a deck, a landing, a car's roof) round a point: to its nearest side edge.
    private static float RoomOnTop(Bounds box, Vector3 point)
    {
        return Mathf.Max(0f, Mathf.Min(Mathf.Min(point.x - box.min.x, box.max.x - point.x),
            Mathf.Min(point.z - box.min.z, box.max.z - point.z)));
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
        // High up it stays on the floor it lies on (a balcony, the bridge's deck, a landing), never past the
        // edge in the air: nearer the body and smaller where the floor is narrow, or none at all.
        if (high && Physics.Raycast(feet + Vector3.up * 0.3f, Vector3.down, out RaycastHit under, 0.6f,
                EnemyRagdoll.SurfaceMask(walls), QueryTriggerInteraction.Ignore))
        {
            size = FitOnFloor(under.collider.bounds, feet, elongation, size, ref distance);
            if (size < MinFloorStain) return null;
            Vector3 at = feet + back * distance;
            at.y = under.point.y;
            Mesh floorMesh = BuildSplat(random, elongation, 14f, random.Next(6, 13), random.Next(1, 4));
            return BloodStain.Create(floorMesh, bloodMaterial, at + under.normal * 0.01f,
                SurfaceRotation(under.normal, back, random), size, under.normal);
        }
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
            dropAges = new float[count];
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
            dropAges[i] = 0f;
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
            if (hang) CatchOnRailing();
            if (pinned) DripFromHangingBody();
            if (poolPending && !pinned && age > hitPoseTime + 0.4f && (ragdoll.PelvisSpeed < 0.5f || age > PoolLatest))
                SpreadPool();
        }
        if (spray == null || !spray.activeSelf) return;
        Vector3 gravity = Physics.gravity;
        int surfaces = EnemyRagdoll.SurfaceMask(walls);
        for (int i = 0; i < dropsFlying.Length; i++)
        {
            if (!dropsFlying[i]) continue;
            Vector3 from = dropPositions[i];
            dropVelocities[i] += gravity * dt;
            Vector3 to = from + dropVelocities[i] * dt;
            dropPositions[i] = to;
            dropAges[i] += dt;
            // A drop ends where it meets a wall or the road; the stain stands for it there.
            // Drops thrown off a balcony fall on to the street below; the lifetime catches any that find nothing.
            if (dropAges[i] > SprayLifetime || Physics.Linecast(from, to, surfaces, QueryTriggerInteraction.Ignore))
                dropsFlying[i] = false;
        }
    }

    // When the shot throws the hips up over the railing (or the landing's edge) ahead, they are held right where
    // they are, never pulled there, and the body hangs folded over it. If they never get over, it goes on falling
    // or lies where it fell.
    private void CatchOnRailing()
    {
        if (pinned) return;
        if (!hasRail || age > hitPoseTime + 1.5f)
        {
            hang = false;
            return;
        }
        Vector3 pelvis = ragdoll.PelvisPosition;
        float across = Vector3.Dot(pelvis - railPlane, fling);
        // At a landing's edge once the hips are over it. At a railing as soon as they reach it above the
        // middle bar: the shot lifts them to about a metre, never over the top bar, and the body folds over it.
        float lowest = RailAboveFloor ? railTop - 0.5f : railTop - 0.05f;
        if (across > -0.2f && across < 0.45f && pelvis.y > lowest && pelvis.y < railTop + 0.7f)
        {
            ragdoll.HangByHips(pelvis);
            pinned = true;
            pinnedAt = age;
            nextHangDrip = age + Lerp(hangDripInterval.x, hangDripInterval.y);
        }
    }

    // Blood keeps dripping from the head of a body hanging over a railing for a while, down to the street.
    private void DripFromHangingBody()
    {
        if (age - pinnedAt > hangDripTime || age < nextHangDrip || dropsFlying == null) return;
        nextHangDrip = age + Lerp(hangDripInterval.x, hangDripInterval.y);
        for (int i = 0; i < dropsFlying.Length; i++)
        {
            if (dropsFlying[i]) continue;
            dropPositions[i] = ragdoll.HeadPosition + Vector3.down * 0.15f;
            dropVelocities[i] = new Vector3(UnityEngine.Random.Range(-0.1f, 0.1f), -0.3f, UnityEngine.Random.Range(-0.1f, 0.1f));
            dropScales[i] = Lerp(0.6f, 1f);
            dropAges[i] = 0f;
            dropsFlying[i] = true;
            spray.SetActive(true);
            return;
        }
    }

    private static float Lerp(float a, float b) => a + (b - a) * UnityEngine.Random.value;

    // Runs after the gunman has posed the living body for this frame: lays the hit pose over it and, once the
    // pose has had its moment, lets the rag doll take the body.
    public void PoseHit(Transform root)
    {
        if (!Posing) return;
        float weight = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / (hitPoseTime * 0.4f)));
        int z = (int)zone;
        // A shoulder hit turns the whole body at once (the gunman resets the root each frame of the pose).
        if (ZoneBodyTurn[z] != 0f) root.rotation = Quaternion.AngleAxis(ZoneBodyTurn[z] * weight, Vector3.up) * root.rotation;
        ragdoll.ApplyHitPose(root, back, weight, ZonePoses[z]);
        if (age < hitPoseTime) return;
        // The whole body is shoved along the shot as one heavy mass, lifted so it flies, then the blow lands
        // where the bullet hit.
        Vector3 along = (fling + Vector3.up * lift).normalized;
        // A body that is to hang over a railing goes a little softer, so its hips come down on the rail.
        float power = push * (hang ? 0.8f : 1f);
        Vector3 velocity = along * (ZoneShove[z] * power);
        // At a railing the body is thrown so its hips reach it where they should, never short of it or between
        // its bars: one that is to hang just under the top bar, where they are caught; the rest clear over it.
        if (RailAboveFloor) velocity = ThrowToRail(velocity, hang ? -0.25f : 0.2f);
        ragdoll.Begin(root, velocity, Vector3.up * ZoneSpin[z]);
        ragdoll.Strike(ZoneBone[z], ragdoll.BonePosition(ZonePointBone[z]), along * (ZoneBlow[z] * power));
        if (zone == HitZone.Head)
        {
            Vector3 tipBack = Vector3.Cross(Vector3.up, back);
            if (tipBack.sqrMagnitude > 0.0001f) ragdoll.AddSpin("head1", tipBack.normalized * HeadThrowBack);
        }
    }

    // The blood, every frame of a death: the flash, the drops, the stains as they land.
    public void AfterPose(Camera view)
    {
        if (age < 0f) return;
        ragdoll.DrapeCoat();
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
