using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Shot visuals that are not part of a bullet: the Matrix-style rings a bullet leaves hanging in the air,
// the red aim glint on a levelling gun, the yellow muzzle flash, the sparks where a bullet strikes cover,
// and the shoot-back moment: the world darkened, the enemy and the pistol white, a yellow ring on the enemy,
// and on a computer a yellow cross in the middle of the screen.
// Created on first use, one per scene. Rings age in game time inside WaitASecond/ShotRings,
// so once a ring is placed the CPU never touches it again.
[DisallowMultipleComponent]
public sealed class ShotEffects : MonoBehaviour
{
    private const int RingCapacity = 256;
    private const float FlashDuration = 0.06f;
    private const float EnemyFlashRadius = 0.35f;
    private const float ReferenceScreenHeight = 1080f;
    // Tells sit this far towards the camera so the gun never cuts into them, metres.
    private const float TowardCamera = 0.15f;
    // The aim glint shows once the barrel points within this many degrees of the player,
    // or at this share of the warning at the latest.
    private const float LevelledAngle = 2f;
    private const float LateLevelProgress = 0.8f;
    private const float BoundsSize = 400f;
    // Sparks where a bullet strikes cover: they play out over this much game time, but never in less real
    // time than the minimum, so they still read when time runs almost normally.
    private const float SparkGameSeconds = 0.6f;
    private const float SparkMinRealSeconds = 0.4f;
    private const int SparkCount = 14;
    // Launch speed range, metres per second, and gravity a little stronger than Earth's so the fall reads.
    private static readonly Vector2 SparkSpeed = new Vector2(5f, 10f);
    private const float SparkGravity = 14.7f;
    // A spark is drawn as the streak it would leave in this much time: long while fast, short at the top.
    private const float SparkStreakSeconds = 0.035f;
    private const float SparkFlashRadius = 0.15f;
    // While the player may shoot back, the world darkens and the enemy and the pistol stand out white, a
    // comic-book key moment; the dark comes and goes over this much real time. The card blends in linear
    // colour, so 0.95 leaves white at about a fifth of its brightness to the eye, 0.8 at about half.
    private const float FocusDim = 0.95f;
    private const float FocusFadeSeconds = 0.15f;
    // Drawn after the street, before bullets, rings and tells (3060, 3210), so the danger stays in view.
    private const int FocusDimQueue = 3050;
    // A dry pull of the player's trigger (an early tap): a small yellow star and a few streaks thrown up from the
    // back of the slide, sized in pixels at a 1080-pixel-high screen and played out on real time.
    private const float DrySparkSeconds = 0.14f;
    private const float DrySparkStarPixels = 20f;
    private const float DrySparkReachPixels = 50f;
    private const float DrySparkStreakPixels = 18f;
    private const float DrySparkStreakHalfPixels = 2.5f;
    private const int DrySparkStreaks = 4;
    // Pulled this far towards the eyes so the gun does not cut it, metres, but never past the camera's near plane.
    private const float DrySparkTowardCamera = 0.06f;
    // On a computer the player aims by turning the view (Docs/pc-steam.md): a small yellow cross in the middle of the
    // screen, black-edged like the ring, sized in pixels at a 1080-pixel-high screen. Four arms around an open middle,
    // so the target stays in sight. It rides the camera, so it never lags a turn.
    private const float CrosshairGapPixels = 5f;
    private const float CrosshairArmPixels = 12f;
    private const float CrosshairHalfWidthPixels = 1.75f;
    private const float CrosshairEdgePixels = 1.5f;
    // Just past the camera's near plane, so the pistol (0.42 m) never covers it: this share of the near distance.
    private const float CrosshairNearShare = 1.1f;
    // On a computer the player may look away from a bullet coming at him: a wedge at the screen edge on the
    // bullet's side, pointing out at it, in the bullet's own hint colour and black-edged. Only for bullets that
    // would hit or pass close (white ones need nothing done); it grows as the bullet nears, shrinks away as a
    // bullet turns white, and is gone once the bullet is in the frame or past the eyes. Pixels at a 1080-pixel-high
    // screen; several bullets from one side stack inwards as a row of wedges instead of merging.
    private const float WedgeFarPixels = 22f;
    private const float WedgeNearPixels = 44f;
    // Game seconds before the eyes at which a wedge is still at its smallest: about the flight from 40 m.
    private const float WedgeFarSeconds = 0.5f;
    private const float WedgeWidthShare = 0.9f;
    private const float WedgeEdgePixels = 2f;
    private const float WedgeMarginPixels = 14f;
    private const float WedgeGapPixels = 6f;

    private static readonly int ShotTimeId = Shader.PropertyToID("_ShotTime");
    private static readonly Vector2[] Corners =
        { new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(1f, 1f), new Vector2(-1f, 1f) };

    private static ShotEffects instance;

    // Tells stay where they appeared: a mark riding the moving gun reads as a sticker, not a warning.
    // The player's own flash is the exception: it rides the camera, which runs on through it otherwise.
    private struct Flash
    {
        public Vector3 Position;   // world space, or the camera's space when Anchor is set
        public Transform Anchor;
        public float Radius;
        public float Born;
        public float Duration;
        public bool RealTime;
        public int Seed;

        public float Age => (RealTime ? Time.unscaledTime : Time.time) - Born;
        public Vector3 WorldPosition => Anchor != null ? Anchor.TransformPoint(Position) : Position;
    }

    // A bullet stopped by cover: a small flash and yellow streaks thrown back off the surface.
    private struct SparkBurst
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector3 Incoming;
        public float BornGame;
        public float BornReal;
        public int Seed;

        // 0 to 1 over the burst; it lasts the game time or the minimum real time, whichever is longer.
        public float Progress => Mathf.Min((Time.time - BornGame) / SparkGameSeconds,
            (Time.unscaledTime - BornReal) / SparkMinRealSeconds);
    }

    // A dry-fire spark at the player's gun, kept in the camera's space: the gun rides the camera, not the street.
    private struct DrySparkBurst
    {
        public Vector3 Position;   // the camera's space
        public float Born;         // real time
        public int Seed;

        public float Progress => (Time.unscaledTime - Born) / DrySparkSeconds;
    }

    // One counter-shot waiting for the player's tap: its enemy, and the yellow ring closing on the enemy.
    private sealed class Focus
    {
        public EnemyGunman Enemy;
        public Renderer[] EnemyParts;
        public bool HasRing;
        public float RingClosing;
        public bool HasCrosshair;
    }

    // The raise from the waiting pose reads as lowering the gun, so the glint waits until it is levelled.
    private sealed class AimGlint
    {
        public EnemyGunman Enemy;
        public bool Levelled;
        public Vector3 Anchor;
        public float LevelProgress;
    }

    private Mesh ringMesh;
    private readonly List<Vector3> ringPositions = new List<Vector3>(new Vector3[RingCapacity * 4]);
    private readonly List<Vector4> ringShapes = new List<Vector4>(new Vector4[RingCapacity * 4]);
    private readonly List<Vector4> ringLives = new List<Vector4>(new Vector4[RingCapacity * 4]);
    private readonly List<Vector4> ringGrowth = new List<Vector4>(new Vector4[RingCapacity * 4]);
    private readonly int[] ringOwners = new int[RingCapacity];
    private int nextRing;
    private int ringSeed;
    private bool ringsDirty;

    private Mesh inkMesh;
    private readonly List<Vector3> inkVertices = new List<Vector3>();
    private readonly List<Color> inkColors = new List<Color>();
    private readonly List<int> inkTriangles = new List<int>();
    private readonly List<Vector2> starPoints = new List<Vector2>();
    private readonly List<AimGlint> glints = new List<AimGlint>();
    private readonly List<Flash> flashes = new List<Flash>();
    private readonly List<SparkBurst> sparks = new List<SparkBurst>();
    private readonly List<DrySparkBurst> drySparks = new List<DrySparkBurst>();
    private readonly Dictionary<object, Focus> focuses = new Dictionary<object, Focus>();
    private readonly Dictionary<Renderer, Material[]> whitened = new Dictionary<Renderer, Material[]>();
    private readonly HashSet<Renderer> wantWhite = new HashSet<Renderer>();
    private readonly List<Renderer> stopWhite = new List<Renderer>();
    private Renderer[] focusGunParts;
    private GameObject dimCard;
    private Material dimMaterial;
    private Material killerMaterial;
    private Material inkMaterial;
    private GameObject crosshair;
    private Mesh crosshairMesh;
    private float crosshairFov = -1f;
    private float crosshairDistance;
    private GameObject wedges;
    private Mesh wedgeMesh;
    private readonly List<Vector3> wedgeVertices = new List<Vector3>();
    private readonly List<Color> wedgeColors = new List<Color>();
    private readonly List<int> wedgeTriangles = new List<int>();
    private readonly List<Vector3> placedWedges = new List<Vector3>();
    private bool runOver;
    private float dimAmount;
    private EnemyGunman steppingShooter;
    private Color red = new Color(0.89f, 0.09f, 0.04f);
    private Color yellow = new Color(0.95f, 0.76f, 0.11f);
    private Color black = Color.black;

    // Leaves a ring across the flight path; birthTime is in Time.time (game) seconds, owner identifies the shot.
    public static void AddRing(int owner, Vector3 centre, Vector3 direction, float radius, float lineWidth,
        float strength, float birthTime, float lifetime, float openTime)
    {
        var effects = Current;
        if (effects != null) effects.PutRing(owner, centre, direction, radius, lineWidth, strength, birthTime, lifetime, openTime);
    }

    // Removes every ring a shot has left.
    public static void ClearRings(int owner)
    {
        if (instance != null) instance.RemoveRings(owner);
    }

    // For lettering that lives inside a ring (the close points): the ring still in the air nearest to a point,
    // within maxDistance metres, as a handle for TryGetRing. False when there is none.
    public static bool TryFindRing(Vector3 near, out int ring, float maxDistance = float.PositiveInfinity)
    {
        ring = -1;
        return instance != null && instance.FindRing(near, maxDistance, out ring);
    }

    // A ring found by TryFindRing as it is drawn now: its centre; the bullet's direction through it; its radius,
    // opening included; and the share of its arc still standing, 1 until it starts to crumble into dashes and
    // falling to 0. False once it has crumbled away, was cleared, or its place went to a newer ring.
    public static bool TryGetRing(int ring, out Vector3 centre, out Vector3 axis, out float radius, out float standing)
    {
        centre = Vector3.zero;
        axis = Vector3.forward;
        radius = 0f;
        standing = 0f;
        return instance != null && instance.ReadRing(ring, out centre, out axis, out radius, out standing);
    }

    // Death: the world goes black and only the shooter stays, drawn as a flat silhouette on top.
    // Though time has stopped, he steps out to where he fired from, gun raised over the shoulder.
    public static void Spotlight(Transform shooter)
    {
        var effects = Current;
        if (effects != null && shooter != null) effects.ShowSpotlight(shooter);
    }

    private static ShotEffects Current
    {
        get
        {
            if (instance == null && Application.isPlaying)
                instance = new GameObject("Shot Effects").AddComponent<ShotEffects>();
            return instance;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Subscribe()
    {
        instance = null;
        EnemyGunman.AimStarted -= OnAimStarted;
        EnemyGunman.AimStarted += OnAimStarted;
        EnemyGunman.ShotFired -= OnShotFired;
        EnemyGunman.ShotFired += OnShotFired;
    }

    private static void OnAimStarted(EnemyGunman enemy, float warningSeconds)
    {
        var effects = Current;
        if (effects == null || enemy == null) return;
        effects.glints.RemoveAll(glint => glint.Enemy == enemy);
        effects.glints.Add(new AimGlint { Enemy = enemy });
    }

    private static void OnShotFired(EnemyGunman enemy)
    {
        var effects = Current;
        if (effects == null || enemy == null || enemy.Muzzle == null) return;
        effects.flashes.Add(new Flash
        {
            Position = enemy.Muzzle.position, Radius = EnemyFlashRadius,
            Born = Time.time, Duration = FlashDuration, Seed = Random.Range(0, int.MaxValue)
        });
    }

    // The player's muzzle flash: held in view for a stretch of real time, because his shot sets time
    // running at full speed at once and the camera would pass a flash left in the street.
    public static void PlayerFlash(Camera view, Vector3 position, float radius, float realSeconds)
    {
        var effects = Current;
        if (effects == null || view == null) return;
        effects.flashes.Add(new Flash
        {
            Position = view.transform.InverseTransformPoint(position), Anchor = view.transform, Radius = radius,
            Born = Time.unscaledTime, Duration = realSeconds, RealTime = true, Seed = Random.Range(0, int.MaxValue)
        });
    }

    // The spark of a dry trigger pull at the player's gun (an early tap): it rides the camera, as the gun does,
    // and plays out on real time.
    public static void DrySpark(Camera view, Vector3 position)
    {
        var effects = Current;
        if (effects == null || view == null) return;
        effects.drySparks.Add(new DrySparkBurst
        {
            Position = view.transform.InverseTransformPoint(position), Born = Time.unscaledTime,
            Seed = Random.Range(0, int.MaxValue)
        });
    }

    // The player may shoot back at this enemy: the world darkens, the enemy and the pistol stand out white.
    // Owner is the counter-shot; it ends the focus when it fires or the chance is gone.
    public static void BeginFocus(object owner, EnemyGunman enemy, Renderer[] gunParts)
    {
        var effects = Current;
        if (effects == null || owner == null || enemy == null) return;
        effects.focuses[owner] = new Focus { Enemy = enemy, EnemyParts = enemy.GetComponentsInChildren<Renderer>() };
        if (gunParts != null) effects.focusGunParts = gunParts;
    }

    // The yellow ring on the focused enemy's chest: closing runs from 0 when the chance opens to 1 when it is gone.
    public static void TargetRing(object owner, float closing)
    {
        if (instance == null || owner == null || !instance.focuses.TryGetValue(owner, out var focus)) return;
        focus.HasRing = true;
        focus.RingClosing = closing;
    }

    // While the player aims by turning the view (a computer): the cross in the middle of the screen, shown until
    // this is called with false or the focus ends.
    public static void Crosshair(object owner, bool show)
    {
        if (instance == null || owner == null || !instance.focuses.TryGetValue(owner, out var focus)) return;
        focus.HasCrosshair = show;
    }

    public static void EndFocus(object owner)
    {
        if (instance != null && owner != null) instance.focuses.Remove(owner);
    }

    // Sparks where a bullet struck cover; normal is the surface's, incoming the bullet's direction of flight.
    public static void CoverSparks(Vector3 position, Vector3 normal, Vector3 incoming)
    {
        var effects = Current;
        if (effects == null) return;
        effects.sparks.Add(new SparkBurst
        {
            Position = position, Normal = normal.sqrMagnitude > 0f ? normal.normalized : -incoming.normalized,
            Incoming = incoming.normalized, BornGame = Time.time, BornReal = Time.unscaledTime,
            Seed = Random.Range(0, int.MaxValue)
        });
    }

    // The game clock stands still on the death screen, so the shooter walks on real time: his own side
    // step or stand-up, ending where he fired from with the gun over the shoulder, because a gun levelled
    // at the camera hides behind the body.
    private void UpdateStepOut()
    {
        if (steppingShooter == null) return;
        if (steppingShooter.StepToReadyPose(Time.unscaledDeltaTime)) steppingShooter = null;
    }

    private void Awake()
    {
        var ringMaterial = Resources.Load<Material>("ShotRings");
        inkMaterial = Resources.Load<Material>("ShotInk");
        if (ringMaterial == null || inkMaterial == null)
        {
            Debug.LogError("ShotEffects requires the ShotRings and ShotInk materials in a Resources folder.", this);
            enabled = false;
            return;
        }
        if (QualitySettings.activeColorSpace == ColorSpace.Linear)
        {
            // Vertex colours reach the shader untouched, so they are converted like material colours are.
            red = red.linear;
            yellow = yellow.linear;
        }

        ringMesh = CreateLayer("Rings", ringMaterial);
        var triangles = new int[RingCapacity * 6];
        for (int i = 0; i < RingCapacity; i++)
        {
            for (int corner = 0; corner < 4; corner++)
                ringLives[i * 4 + corner] = new Vector4(-1e6f, 1f, 0f, 0f);
            int v = i * 4;
            triangles[i * 6] = v;
            triangles[i * 6 + 1] = v + 1;
            triangles[i * 6 + 2] = v + 2;
            triangles[i * 6 + 3] = v;
            triangles[i * 6 + 4] = v + 2;
            triangles[i * 6 + 5] = v + 3;
        }
        UploadRings();
        ringMesh.SetTriangles(triangles, 0);
        inkMesh = CreateLayer("Tells", inkMaterial);
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        if (ringMesh != null) Destroy(ringMesh);
        if (inkMesh != null) Destroy(inkMesh);
        if (dimMaterial != null) Destroy(dimMaterial);
        if (crosshair != null) Destroy(crosshair);
        if (crosshairMesh != null) Destroy(crosshairMesh);
        if (wedges != null) Destroy(wedges);
        if (wedgeMesh != null) Destroy(wedgeMesh);
    }

    private Mesh CreateLayer(string layerName, Material material)
    {
        var layer = new GameObject(layerName, typeof(MeshFilter), typeof(MeshRenderer));
        layer.transform.SetParent(transform, false);
        var mesh = new Mesh { name = layerName };
        mesh.MarkDynamic();
        layer.GetComponent<MeshFilter>().sharedMesh = mesh;
        var meshRenderer = layer.GetComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = material;
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        return mesh;
    }

    private void PutRing(int owner, Vector3 centre, Vector3 direction, float radius, float lineWidth,
        float strength, float birthTime, float lifetime, float openTime)
    {
        if (ringMesh == null || direction.sqrMagnitude <= 0f) return;
        ringOwners[nextRing] = owner;
        Vector3 axis = direction.normalized;
        Vector3 side = Vector3.Cross(Vector3.up, axis);
        if (side.sqrMagnitude < 1e-6f) side = Vector3.Cross(Vector3.right, axis);
        side.Normalize();
        Vector3 up = Vector3.Cross(axis, side);
        // The quad leaves room for the outline, which can be wider than the line on a distant ring.
        float halfSize = radius * 1.4f + lineWidth;
        ringSeed = (ringSeed + 1) % 10000;

        int first = nextRing * 4;
        nextRing = (nextRing + 1) % RingCapacity;
        for (int corner = 0; corner < 4; corner++)
        {
            Vector2 c = Corners[corner];
            ringPositions[first + corner] = centre + (side * c.x + up * c.y) * halfSize;
            ringShapes[first + corner] = new Vector4(c.x, c.y, halfSize, radius);
            ringLives[first + corner] = new Vector4(birthTime, lifetime, strength, ringSeed);
            ringGrowth[first + corner] = new Vector4(openTime, lineWidth, 0f, 0f);
        }
        ringsDirty = true;
    }

    // A ring handle is its slot and its seed: a slot taken by a newer ring has a new seed (seeds run up to 9999).
    private const int RingHandleStride = 10000;

    private bool FindRing(Vector3 near, float maxDistance, out int ring)
    {
        ring = -1;
        float best = maxDistance * maxDistance;
        for (int slot = 0; slot < RingCapacity; slot++)
        {
            if (!RingAge(slot, out _, out _)) continue;
            float distance = (RingCentre(slot) - near).sqrMagnitude;
            if (distance > best) continue;
            best = distance;
            ring = slot * RingHandleStride + (int)ringLives[slot * 4].w;
        }
        return ring >= 0;
    }

    // The same sums ShotRings runs on the ring, on the CPU: opening, and arc segments dropping out with age.
    private bool ReadRing(int ring, out Vector3 centre, out Vector3 axis, out float radius, out float standing)
    {
        centre = Vector3.zero;
        axis = Vector3.forward;
        radius = 0f;
        standing = 0f;
        int slot = ring / RingHandleStride;
        if (ring < 0 || slot >= RingCapacity || (int)ringLives[slot * 4].w != ring % RingHandleStride) return false;
        if (!RingAge(slot, out float alive, out float age)) return false;
        int first = slot * 4;
        centre = RingCentre(slot);
        Vector3 side = ringPositions[first + 1] - ringPositions[first];
        Vector3 up = ringPositions[first + 3] - ringPositions[first];
        axis = Vector3.Cross(side, up).normalized;
        float open = Mathf.Clamp01(alive / Mathf.Max(ringGrowth[first].x, 1e-4f));
        radius = ringShapes[first].w * (0.3f + 0.7f * open);
        standing = 1f - Mathf.Clamp01(Mathf.Pow(age, 1.6f) * 1.05f);
        return true;
    }

    // Game seconds since the ring was born and its age as a share of its life; false unless it is in the air.
    private bool RingAge(int slot, out float alive, out float age)
    {
        Vector4 life = ringLives[slot * 4];
        alive = Time.time - life.x;
        age = alive / Mathf.Max(life.y, 1e-4f);
        return age >= 0f && age < 1f;
    }

    private Vector3 RingCentre(int slot)
    {
        int first = slot * 4;
        return (ringPositions[first] + ringPositions[first + 1] + ringPositions[first + 2] + ringPositions[first + 3]) * 0.25f;
    }

    private void RemoveRings(int owner)
    {
        for (int ring = 0; ring < RingCapacity; ring++)
        {
            if (ringOwners[ring] != owner) continue;
            ringOwners[ring] = 0;
            for (int corner = 0; corner < 4; corner++)
                ringLives[ring * 4 + corner] = new Vector4(-1e6f, 1f, 0f, 0f);
            ringsDirty = true;
        }
    }

    private void ShowSpotlight(Transform shooter)
    {
        // Death outranks every other tell: no aim marks, flashes, sparks, shoot-back focus or edge wedges on the
        // death screen.
        runOver = true;
        if (wedges != null) wedges.SetActive(false);
        glints.Clear();
        flashes.Clear();
        sparks.Clear();
        drySparks.Clear();
        ClearFocus();

        var gunman = shooter.GetComponent<EnemyGunman>();
        if (gunman != null)
        {
            gunman.enabled = false;
            steppingShooter = gunman;
        }

        var blackout = Resources.Load<Material>("ShotBlackout");
        var killer = Resources.Load<Material>("ShotKiller");
        var view = Camera.main;
        if (blackout == null || killer == null || view == null)
        {
            Debug.LogError("ShotEffects needs the ShotBlackout and ShotKiller materials in a Resources folder and a main camera.", this);
            return;
        }

        // A black card just past the near plane hides the world; it draws after everything else in the scene.
        CreateCard(view, "Blackout", blackout);

        // The shooter is drawn once more over the card where it is not hidden behind cover.
        foreach (var part in shooter.GetComponentsInChildren<Renderer>())
        {
            var materials = part.sharedMaterials;
            System.Array.Resize(ref materials, materials.Length + 1);
            materials[materials.Length - 1] = killer;
            part.sharedMaterials = materials;
        }
    }

    private void UploadRings()
    {
        ringMesh.SetVertices(ringPositions);
        ringMesh.SetUVs(0, ringShapes);
        ringMesh.SetUVs(1, ringLives);
        ringMesh.SetUVs(2, ringGrowth);
    }

    private void LateUpdate()
    {
        Shader.SetGlobalFloat(ShotTimeId, Time.time);
        UpdateStepOut();
        var view = Camera.main;
        Vector3 focus = view != null ? view.transform.position : Vector3.zero;
        if (ringsDirty)
        {
            UploadRings();
            ringsDirty = false;
        }
        // Rings are stored in world space; the bounds just follow the camera so they are never culled.
        ringMesh.bounds = new Bounds(focus, Vector3.one * BoundsSize);
        UpdateFocus(view);
        UpdateCrosshair(view);
        UpdateWedges(view);
        BuildTells(view);
        inkMesh.bounds = new Bounds(focus, Vector3.one * BoundsSize);
    }

    // The dark comes in while any counter-shot waits for the tap and goes once none does; the enemy and the
    // pistol stay white while it is dark. Fades run on real time, as the moment itself is held slow.
    private void UpdateFocus(Camera view)
    {
        float target = focuses.Count > 0 ? FocusDim : 0f;
        dimAmount = Mathf.MoveTowards(dimAmount, target, Time.unscaledDeltaTime * FocusDim / FocusFadeSeconds);
        if (dimAmount > 0f && view != null && EnsureDimCard(view))
        {
            dimCard.SetActive(true);
            dimMaterial.SetColor("_Color", new Color(0f, 0f, 0f, dimAmount));
        }
        else if (dimCard != null)
        {
            dimCard.SetActive(false);
        }

        // Figures stay white until the dark has gone, so they do not drop back into the world mid-fade.
        if (focuses.Count == 0 && dimAmount > 0f) return;
        wantWhite.Clear();
        foreach (var entry in focuses.Values)
        {
            if (entry.Enemy == null || entry.EnemyParts == null) continue;
            foreach (var part in entry.EnemyParts) if (part != null) wantWhite.Add(part);
        }
        if (focuses.Count > 0 && focusGunParts != null)
            foreach (var part in focusGunParts) if (part != null) wantWhite.Add(part);
        foreach (var part in wantWhite) Whiten(part);
        stopWhite.Clear();
        foreach (var part in whitened.Keys) if (!wantWhite.Contains(part)) stopWhite.Add(part);
        foreach (var part in stopWhite) Unwhiten(part);
    }

    // The cross shows while any waiting counter-shot asks for it. It is a child of the camera, built in the camera's
    // own space, and rebuilt only when the field of view changes.
    private void UpdateCrosshair(Camera view)
    {
        bool show = false;
        foreach (var entry in focuses.Values) show |= entry.HasCrosshair;
        if (!show || view == null || inkMaterial == null)
        {
            if (crosshair != null) crosshair.SetActive(false);
            return;
        }
        if (EnsureCameraLayer(view, ref crosshair, ref crosshairMesh, "Crosshair")) crosshairFov = -1f;
        float distance = view.nearClipPlane * CrosshairNearShare;
        if (crosshairFov != view.fieldOfView || crosshairDistance != distance) BuildCrosshair(view.fieldOfView, distance);
        crosshair.SetActive(true);
    }

    // A mesh of ink that rides the camera, built in the camera's own space: true when it was made anew.
    private bool EnsureCameraLayer(Camera view, ref GameObject layer, ref Mesh mesh, string layerName)
    {
        if (layer != null && layer.transform.parent == view.transform) return false;
        if (layer != null) Destroy(layer);
        layer = new GameObject(layerName, typeof(MeshFilter), typeof(MeshRenderer));
        layer.transform.SetParent(view.transform, false);
        if (mesh == null)
        {
            mesh = new Mesh { name = layerName };
            mesh.MarkDynamic();
        }
        layer.GetComponent<MeshFilter>().sharedMesh = mesh;
        var layerRenderer = layer.GetComponent<MeshRenderer>();
        layerRenderer.sharedMaterial = inkMaterial;
        layerRenderer.shadowCastingMode = ShadowCastingMode.Off;
        layerRenderer.receiveShadows = false;
        return true;
    }

    // Wedges for the bullets out of view, rebuilt every frame while any shows. On a computer only (a phone has no
    // look to turn away with), and never on the death screen, nor while time stands still.
    private void UpdateWedges(Camera view)
    {
        wedgeVertices.Clear();
        wedgeColors.Clear();
        wedgeTriangles.Clear();
        placedWedges.Clear();
        if (view != null && inkMaterial != null && !runOver && Time.timeScale > 0f && PlayerLook.Active)
        {
            Transform eyes = view.transform;
            float tanVertical = Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float tanHorizontal = tanVertical * view.aspect;
            float halfHeight = ReferenceScreenHeight * 0.5f;
            float halfWidth = halfHeight * view.aspect;
            foreach (var bullet in Projectile.Approaching)
            {
                if (bullet == null) continue;
                float danger = bullet.HintDanger;
                if (danger < 0.02f) continue;
                Vector3 local = eyes.InverseTransformPoint(bullet.transform.position);
                if (local.z > view.nearClipPlane && Mathf.Abs(local.x) <= local.z * tanHorizontal &&
                    Mathf.Abs(local.y) <= local.z * tanVertical) continue;
                // Its side in screen pixels, without dividing by depth: a bullet beside the eyes keeps its side.
                var side = new Vector2(local.x / tanHorizontal * halfWidth, local.y / tanVertical * halfHeight);
                if (side.sqrMagnitude < 1e-6f) continue;
                side.Normalize();
                bullet.PredictMeeting(view, out float seconds, out _, out _);
                float length = danger * Mathf.Lerp(WedgeNearPixels, WedgeFarPixels, Mathf.Clamp01(seconds / WedgeFarSeconds));
                PlaceWedge(side, length, halfWidth, halfHeight, bullet.HintColor);
            }
        }
        if (wedgeTriangles.Count == 0)
        {
            if (wedges != null) wedges.SetActive(false);
            return;
        }
        EnsureCameraLayer(view, ref wedges, ref wedgeMesh, "Offscreen Bullets");
        // Pixels to the camera's space, on a plane just past the near plane, like the crosshair.
        float distance = view.nearClipPlane * CrosshairNearShare;
        float pixel = 2f * distance * Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad) / ReferenceScreenHeight;
        for (int i = 0; i < wedgeVertices.Count; i++)
        {
            Vector3 v = wedgeVertices[i];
            wedgeVertices[i] = new Vector3(v.x * pixel, v.y * pixel, distance);
        }
        wedgeMesh.Clear();
        wedgeMesh.SetVertices(wedgeVertices);
        wedgeMesh.SetColors(wedgeColors);
        wedgeMesh.SetTriangles(wedgeTriangles, 0);
        wedges.SetActive(true);
    }

    // On the edge where the line from the middle of the screen towards the bullet leaves it, inset by a margin;
    // a wedge that would cover one already placed moves inwards along the same line. Pixels from the middle.
    private void PlaceWedge(Vector2 side, float length, float halfWidth, float halfHeight, Color tone)
    {
        float reachX = halfWidth - WedgeMarginPixels - length * 0.5f;
        float reachY = halfHeight - WedgeMarginPixels - length * 0.5f;
        float reach = Mathf.Min(Mathf.Abs(side.x) > 1e-4f ? reachX / Mathf.Abs(side.x) : float.MaxValue,
            Mathf.Abs(side.y) > 1e-4f ? reachY / Mathf.Abs(side.y) : float.MaxValue);
        Vector2 centre = side * Mathf.Max(0f, reach);
        for (int tries = 0; tries < 6; tries++)
        {
            bool clear = true;
            foreach (var placed in placedWedges)
            {
                if (Vector2.Distance(centre, placed) < (length + placed.z) * 0.5f + WedgeGapPixels)
                {
                    clear = false;
                    break;
                }
            }
            if (clear) break;
            centre -= side * (length + WedgeGapPixels);
        }
        placedWedges.Add(new Vector3(centre.x, centre.y, length));
        if (QualitySettings.activeColorSpace == ColorSpace.Linear) tone = tone.linear;
        AddWedge(centre, side, length, WedgeEdgePixels, black);
        AddWedge(centre, side, length, 0f, tone);
    }

    // An arrowhead pointing out along the side, with a notch at the back, in pixels; grow widens it for the edge.
    private void AddWedge(Vector2 centre, Vector2 along, float length, float grow, Color color)
    {
        var across = new Vector2(-along.y, along.x);
        float half = length * 0.5f;
        float width = length * WedgeWidthShare * 0.5f;
        Vector2 tip = centre + along * (half + grow * 2f);
        Vector2 left = centre - along * (half + grow) + across * (width + grow * 1.5f);
        Vector2 right = centre - along * (half + grow) - across * (width + grow * 1.5f);
        Vector2 notch = centre - along * (length * 0.2f + grow * 1.5f);
        int first = wedgeVertices.Count;
        wedgeVertices.Add(tip);
        wedgeVertices.Add(left);
        wedgeVertices.Add(notch);
        wedgeVertices.Add(right);
        for (int i = 0; i < 4; i++) wedgeColors.Add(color);
        wedgeTriangles.Add(first);
        wedgeTriangles.Add(first + 1);
        wedgeTriangles.Add(first + 2);
        wedgeTriangles.Add(first);
        wedgeTriangles.Add(first + 2);
        wedgeTriangles.Add(first + 3);
    }

    // The black edge first, the yellow drawn over it, as the other tells are.
    private void BuildCrosshair(float fieldOfView, float distance)
    {
        crosshairFov = fieldOfView;
        crosshairDistance = distance;
        float pixel = 2f * Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad) * distance / ReferenceScreenHeight;
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var triangles = new List<int>();
        AddCross(vertices, colors, triangles, distance, pixel, CrosshairEdgePixels * pixel, black);
        AddCross(vertices, colors, triangles, distance, pixel, 0f, yellow);
        crosshairMesh.Clear();
        crosshairMesh.SetVertices(vertices);
        crosshairMesh.SetColors(colors);
        crosshairMesh.SetTriangles(triangles, 0);
    }

    private static void AddCross(List<Vector3> vertices, List<Color> colors, List<int> triangles, float distance,
        float pixel, float grow, Color color)
    {
        float from = CrosshairGapPixels * pixel - grow;
        float to = (CrosshairGapPixels + CrosshairArmPixels) * pixel + grow;
        float halfWidth = CrosshairHalfWidthPixels * pixel + grow;
        for (int arm = 0; arm < 4; arm++)
        {
            float angle = arm * 0.5f * Mathf.PI;
            var along = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            var across = new Vector3(-along.y, along.x, 0f);
            var depth = new Vector3(0f, 0f, distance);
            int first = vertices.Count;
            vertices.Add(depth + along * from - across * halfWidth);
            vertices.Add(depth + along * from + across * halfWidth);
            vertices.Add(depth + along * to + across * halfWidth);
            vertices.Add(depth + along * to - across * halfWidth);
            for (int i = 0; i < 4; i++) colors.Add(color);
            triangles.Add(first);
            triangles.Add(first + 1);
            triangles.Add(first + 2);
            triangles.Add(first);
            triangles.Add(first + 2);
            triangles.Add(first + 3);
        }
    }

    // A flat card covering the view just past the near plane; its material decides when it draws and how dark.
    private static GameObject CreateCard(Camera view, string cardName, Material material)
    {
        float distance = view.nearClipPlane * 1.5f;
        float halfHeight = distance * Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.5f;
        float halfWidth = halfHeight * Mathf.Max(1f, view.aspect);
        var card = new GameObject(cardName, typeof(MeshFilter), typeof(MeshRenderer));
        card.transform.SetParent(view.transform, false);
        card.transform.localPosition = new Vector3(0f, 0f, distance);
        var mesh = new Mesh { name = cardName };
        mesh.SetVertices(new List<Vector3>
        {
            new Vector3(-halfWidth, -halfHeight, 0f), new Vector3(halfWidth, -halfHeight, 0f),
            new Vector3(halfWidth, halfHeight, 0f), new Vector3(-halfWidth, halfHeight, 0f)
        });
        mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
        card.GetComponent<MeshFilter>().sharedMesh = mesh;
        var cardRenderer = card.GetComponent<MeshRenderer>();
        cardRenderer.sharedMaterial = material;
        cardRenderer.shadowCastingMode = ShadowCastingMode.Off;
        cardRenderer.receiveShadows = false;
        return card;
    }

    private bool EnsureDimCard(Camera view)
    {
        if (dimCard != null && dimCard.transform.parent == view.transform) return true;
        if (dimCard != null) Destroy(dimCard);
        var blackout = Resources.Load<Material>("ShotBlackout");
        if (blackout == null) return false;
        if (dimMaterial == null) dimMaterial = new Material(blackout) { renderQueue = FocusDimQueue };
        dimCard = CreateCard(view, "Focus Dim", dimMaterial);
        return true;
    }

    private void Whiten(Renderer part)
    {
        if (whitened.ContainsKey(part)) return;
        if (killerMaterial == null) killerMaterial = Resources.Load<Material>("ShotKiller");
        if (killerMaterial == null) return;
        var original = part.sharedMaterials;
        var materials = new Material[original.Length + 1];
        original.CopyTo(materials, 0);
        materials[original.Length] = killerMaterial;
        part.sharedMaterials = materials;
        whitened[part] = original;
    }

    private void Unwhiten(Renderer part)
    {
        if (part != null && whitened.TryGetValue(part, out var original)) part.sharedMaterials = original;
        whitened.Remove(part);
    }

    private void ClearFocus()
    {
        focuses.Clear();
        dimAmount = 0f;
        if (dimCard != null) dimCard.SetActive(false);
        if (crosshair != null) crosshair.SetActive(false);
        stopWhite.Clear();
        stopWhite.AddRange(whitened.Keys);
        foreach (var part in stopWhite) Unwhiten(part);
    }

    private void BuildTells(Camera view)
    {
        for (int i = glints.Count - 1; i >= 0; i--)
        {
            var enemy = glints[i].Enemy;
            if (enemy == null || !enemy.isActiveAndEnabled || !enemy.IsAiming || enemy.Muzzle == null)
                glints.RemoveAt(i);
        }
        for (int i = flashes.Count - 1; i >= 0; i--)
        {
            if (flashes[i].Age > flashes[i].Duration)
                flashes.RemoveAt(i);
        }
        for (int i = sparks.Count - 1; i >= 0; i--)
        {
            if (sparks[i].Progress >= 1f)
                sparks.RemoveAt(i);
        }
        for (int i = drySparks.Count - 1; i >= 0; i--)
        {
            if (drySparks[i].Progress >= 1f)
                drySparks.RemoveAt(i);
        }

        inkVertices.Clear();
        inkColors.Clear();
        inkTriangles.Clear();
        if (view != null)
        {
            float pixelAtOneMetre = 2f * Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad) / ReferenceScreenHeight;
            foreach (var glint in glints)
            {
                if (!glint.Levelled) TryLevel(glint, view.transform.position);
                if (!glint.Levelled) continue;
                float closing = Mathf.InverseLerp(glint.LevelProgress, 1f, glint.Enemy.AimProgress);
                AddGlint(view.transform, glint.Anchor, closing, pixelAtOneMetre);
            }
            foreach (var flash in flashes) DrawFlash(view.transform, flash, pixelAtOneMetre);
            foreach (var burst in sparks) DrawSparks(view.transform, burst, pixelAtOneMetre);
            foreach (var burst in drySparks) DrawDrySpark(view, burst, pixelAtOneMetre);
            foreach (var entry in focuses.Values)
            {
                if (entry.HasRing && entry.Enemy != null)
                    AddTargetRing(view.transform, entry.Enemy.TargetPoint, entry.RingClosing, pixelAtOneMetre);
            }
        }
        inkMesh.Clear();
        inkMesh.SetVertices(inkVertices);
        inkMesh.SetColors(inkColors);
        inkMesh.SetTriangles(inkTriangles, 0);
    }

    // Pins the glint where the muzzle is once the barrel lines up with the player.
    private static void TryLevel(AimGlint glint, Vector3 viewer)
    {
        Transform muzzle = glint.Enemy.Muzzle;
        float progress = glint.Enemy.AimProgress;
        Vector3 barrel = muzzle.parent != null ? muzzle.position - muzzle.parent.position : muzzle.forward;
        if (progress < LateLevelProgress && Vector3.Angle(barrel, viewer - muzzle.position) > LevelledAngle) return;
        glint.Levelled = true;
        glint.Anchor = muzzle.position;
        glint.LevelProgress = Mathf.Min(progress, 0.99f);
    }

    // Sizes are in metres but never drop below a size in pixels, so a distant tell stays readable.
    private static Vector3 TowardViewer(Transform view, Vector3 point, float pixelAtOneMetre, out float pixel)
    {
        Vector3 centre = point + (view.position - point).normalized * TowardCamera;
        pixel = pixelAtOneMetre * Mathf.Max(0.01f, Vector3.Dot(centre - view.position, view.forward));
        return centre;
    }

    // Red dot on the muzzle and a red ring closing in on it; the ring collapses as the bullet leaves.
    private void AddGlint(Transform view, Vector3 muzzle, float progress, float pixelAtOneMetre)
    {
        Vector3 centre = TowardViewer(view, muzzle, pixelAtOneMetre, out float pixel);
        float dot = Mathf.Max(0.05f, 4f * pixel);
        float ring = Mathf.Lerp(Mathf.Max(0.6f, 34f * pixel), dot * 1.5f, Mathf.Clamp01(progress));
        float halfWidth = 1.25f * pixel;
        AddDisc(centre, view.right, view.up, dot, red);
        AddAnnulus(centre, view.right, view.up, ring - halfWidth, ring + halfWidth, red);
    }

    // Where the shoot-back ring on this chest is drawn and the radius it starts at, metres, so a prompt can
    // stand beside it.
    public static void TargetRingStart(Camera view, Vector3 chest, out Vector3 centre, out float startRadius)
    {
        float pixelAtOneMetre = 2f * Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad) / ReferenceScreenHeight;
        centre = TowardViewer(view.transform, chest, pixelAtOneMetre, out float pixel);
        startRadius = TargetRingStartRadius(pixel);
    }

    // The ring starts about half a metre wide, but never under a few dozen pixels on a distant enemy.
    private static float TargetRingStartRadius(float pixel) => Mathf.Max(0.55f, 34f * pixel);

    // The player's answer to the enemy's red glint: a yellow ring closing on the enemy's chest while the player
    // may shoot back, down to a dot as the chance runs out. Black-edged, so it reads on the white figure.
    private void AddTargetRing(Transform view, Vector3 chest, float closing, float pixelAtOneMetre)
    {
        Vector3 centre = TowardViewer(view, chest, pixelAtOneMetre, out float pixel);
        float edge = 1.5f * pixel;
        float dot = Mathf.Max(0.035f, 3.5f * pixel);
        float halfWidth = Mathf.Max(0.012f, 2f * pixel);
        float ring = Mathf.Lerp(TargetRingStartRadius(pixel), dot * 1.8f + halfWidth, Mathf.Clamp01(closing));
        AddAnnulus(centre, view.right, view.up, ring - halfWidth - edge, ring + halfWidth + edge, black);
        AddAnnulus(centre, view.right, view.up, ring - halfWidth, ring + halfWidth, yellow);
        AddDisc(centre, view.right, view.up, dot + edge, black);
        AddDisc(centre, view.right, view.up, dot, yellow);
    }

    // A flat jagged star with a black edge; every shot gets its own rays.
    private void DrawFlash(Transform view, Flash flash, float pixelAtOneMetre)
    {
        Vector3 centre = TowardViewer(view, flash.WorldPosition, pixelAtOneMetre, out float pixel);
        float outer = Mathf.Max(flash.Radius, 26f * pixel);
        var random = new System.Random(flash.Seed);
        const int points = 16;
        float step = 2f * Mathf.PI / points;
        starPoints.Clear();
        for (int i = 0; i < points; i++)
        {
            float angle = i * step + ((float)random.NextDouble() - 0.5f) * step * 0.6f;
            float radius = outer * (i % 2 == 0 ? 0.65f + 0.55f * (float)random.NextDouble()
                : 0.32f + 0.12f * (float)random.NextDouble());
            starPoints.Add(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
        }
        AddStar(centre, view.right, view.up, 2.2f * pixel, black);
        AddStar(centre, view.right, view.up, 0f, yellow);
    }

    // A small flash at the strike, gone in the first quarter, and a fan of yellow sparks with a black edge that
    // fly out on arcs under gravity: up, slowing at the top, then falling. Each spark is a streak along its
    // motion, long while fast and short at the top of its arc, and it shrinks to nothing at the end of its own
    // life: no fading, the comic way.
    private void DrawSparks(Transform view, SparkBurst burst, float pixelAtOneMetre)
    {
        float progress = Mathf.Clamp01(burst.Progress);
        Vector3 centre = TowardViewer(view, burst.Position, pixelAtOneMetre, out float pixel);
        Vector3 shift = centre - burst.Position;
        var random = new System.Random(burst.Seed);

        if (progress < 0.25f)
        {
            float outer = Mathf.Max(SparkFlashRadius * (1f - progress / 0.25f), 8f * pixel);
            starPoints.Clear();
            const int points = 10;
            float step = 2f * Mathf.PI / points;
            for (int i = 0; i < points; i++)
            {
                float angle = i * step + ((float)random.NextDouble() - 0.5f) * step * 0.6f;
                float radius = outer * (i % 2 == 0 ? 0.7f + 0.5f * (float)random.NextDouble() : 0.3f);
                starPoints.Add(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
            }
            AddStar(centre, view.right, view.up, 2f * pixel, black);
            AddStar(centre, view.right, view.up, 0f, yellow);
        }

        // Thrown back the way the bullet bounced and above all upwards: the bullet strikes the side of the cover
        // that faces the shooter, so only sparks that fly up over it or past its edges reach the player's eyes.
        Vector3 bounce = Vector3.Reflect(burst.Incoming, burst.Normal);
        Vector3 spray = (bounce * 0.35f + burst.Normal * 0.15f + Vector3.up).normalized;
        Vector3 gravity = Vector3.down * SparkGravity;
        // The burst's own clock in game seconds: it runs with game time, or faster when time is almost still.
        float clock = progress * SparkGameSeconds;
        float baseHalfWidth = Mathf.Max(0.008f, 1.5f * pixel);
        for (int i = 0; i < SparkCount; i++)
        {
            Vector3 jitter = new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f,
                (float)random.NextDouble() - 0.5f) * 1.2f;
            Vector3 direction = (spray + jitter).normalized;
            if (Vector3.Dot(direction, burst.Normal) < 0.1f) direction = (direction + burst.Normal * 0.6f).normalized;
            Vector3 launch = direction * Mathf.Lerp(SparkSpeed.x, SparkSpeed.y, (float)random.NextDouble());
            float life = SparkGameSeconds * Mathf.Lerp(0.6f, 1f, (float)random.NextDouble());
            if (clock >= life) continue;

            Vector3 position = burst.Position + shift + launch * clock + 0.5f * clock * clock * gravity;
            Vector3 velocity = launch + gravity * clock;
            float speed = velocity.magnitude;
            // Shrinks to nothing over the last third of its life.
            float size = 1f - Mathf.InverseLerp(life * 0.66f, life, clock);
            float length = Mathf.Max(speed * SparkStreakSeconds, 3f * pixel) * size;
            Vector3 along = speed > 1e-4f ? velocity / speed : direction;
            Vector3 tail = position - along * length;
            float halfWidth = baseHalfWidth * size;
            if (length < 1e-4f || halfWidth < 1e-5f) continue;
            AddStreak(view, tail, position, halfWidth + 1.5f * pixel * size, black);
            AddStreak(view, tail, position, halfWidth, yellow);
        }
    }

    // A dry pull: a small jagged star that shrinks away and a few short streaks thrown up and out, no fading.
    private void DrawDrySpark(Camera view, DrySparkBurst burst, float pixelAtOneMetre)
    {
        float progress = Mathf.Clamp01(burst.Progress);
        Transform eyes = view.transform;
        // Pulled along the line of sight, so it stays where it was on screen; never past the near plane.
        Vector3 at = eyes.TransformPoint(burst.Position);
        Vector3 toEyes = eyes.position - at;
        float distance = toEyes.magnitude;
        float depth = Vector3.Dot(at - eyes.position, eyes.forward);
        if (distance < 1e-4f || depth <= 0f) return;
        float pull = Mathf.Clamp((depth - view.nearClipPlane - 0.01f) * distance / depth, 0f, DrySparkTowardCamera);
        Vector3 centre = at + toEyes / distance * pull;
        float pixel = pixelAtOneMetre * Mathf.Max(0.01f, depth * (1f - pull / distance));
        var random = new System.Random(burst.Seed);

        float outer = DrySparkStarPixels * pixel * (1f - progress);
        if (outer > pixel)
        {
            starPoints.Clear();
            const int points = 8;
            float step = 2f * Mathf.PI / points;
            for (int i = 0; i < points; i++)
            {
                float angle = i * step + ((float)random.NextDouble() - 0.5f) * step * 0.6f;
                float radius = outer * (i % 2 == 0 ? 0.75f + 0.45f * (float)random.NextDouble() : 0.3f);
                starPoints.Add(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
            }
            AddStar(centre, eyes.right, eyes.up, 2f * pixel, black);
            AddStar(centre, eyes.right, eyes.up, 0f, yellow);
        }

        // Thrown out fast and slowing, upwards and to the sides, each streak shrinking to nothing at the end.
        float reach = DrySparkReachPixels * pixel * (1f - (1f - progress) * (1f - progress));
        float size = 1f - progress;
        float halfWidth = DrySparkStreakHalfPixels * pixel * size;
        for (int i = 0; i < DrySparkStreaks; i++)
        {
            float angle = Mathf.Lerp(25f, 155f, (i + 0.5f) / DrySparkStreaks) + ((float)random.NextDouble() - 0.5f) * 30f;
            float spread = Mathf.Lerp(0.7f, 1f, (float)random.NextDouble());
            Vector3 direction = eyes.right * Mathf.Cos(angle * Mathf.Deg2Rad) + eyes.up * Mathf.Sin(angle * Mathf.Deg2Rad);
            Vector3 head = centre + direction * reach * spread;
            Vector3 tail = head - direction * DrySparkStreakPixels * pixel * size;
            if (halfWidth < 1e-5f || size <= 0f) continue;
            AddStreak(eyes, tail, head, halfWidth + 1.5f * pixel * size, black);
            AddStreak(eyes, tail, head, halfWidth, yellow);
        }
    }

    // A flat line between two points, turned to face the camera.
    private void AddStreak(Transform view, Vector3 from, Vector3 to, float halfWidth, Color color)
    {
        Vector3 along = to - from;
        Vector3 side = Vector3.Cross(along, view.position - (from + to) * 0.5f);
        if (side.sqrMagnitude < 1e-8f) return;
        side = side.normalized * halfWidth;
        Vector3 cap = along.normalized * halfWidth;
        int first = inkVertices.Count;
        AddVertex(from - side - cap, color);
        AddVertex(from + side - cap, color);
        AddVertex(to + side + cap, color);
        AddVertex(to - side + cap, color);
        AddTriangle(first, first + 1, first + 2);
        AddTriangle(first, first + 2, first + 3);
    }

    private void AddStar(Vector3 centre, Vector3 right, Vector3 up, float grow, Color color)
    {
        int hub = inkVertices.Count;
        AddVertex(centre, color);
        foreach (var point in starPoints)
        {
            Vector2 p = point + point.normalized * grow;
            AddVertex(centre + right * p.x + up * p.y, color);
        }
        for (int i = 0; i < starPoints.Count; i++)
            AddTriangle(hub, hub + 1 + i, hub + 1 + (i + 1) % starPoints.Count);
    }

    private void AddDisc(Vector3 centre, Vector3 right, Vector3 up, float radius, Color color)
    {
        const int segments = 20;
        int hub = inkVertices.Count;
        AddVertex(centre, color);
        for (int i = 0; i < segments; i++)
        {
            float angle = i * 2f * Mathf.PI / segments;
            AddVertex(centre + (right * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * radius, color);
        }
        for (int i = 0; i < segments; i++)
            AddTriangle(hub, hub + 1 + i, hub + 1 + (i + 1) % segments);
    }

    private void AddAnnulus(Vector3 centre, Vector3 right, Vector3 up, float inner, float outer, Color color)
    {
        const int segments = 40;
        int first = inkVertices.Count;
        for (int i = 0; i < segments; i++)
        {
            float angle = i * 2f * Mathf.PI / segments;
            Vector3 direction = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
            AddVertex(centre + direction * Mathf.Max(0f, inner), color);
            AddVertex(centre + direction * outer, color);
        }
        for (int i = 0; i < segments; i++)
        {
            int a = first + i * 2, b = first + (i + 1) % segments * 2;
            AddTriangle(a, a + 1, b + 1);
            AddTriangle(a, b + 1, b);
        }
    }

    private void AddVertex(Vector3 position, Color color)
    {
        inkVertices.Add(position);
        inkColors.Add(color);
    }

    private void AddTriangle(int a, int b, int c)
    {
        inkTriangles.Add(a);
        inkTriangles.Add(b);
        inkTriangles.Add(c);
    }
}
