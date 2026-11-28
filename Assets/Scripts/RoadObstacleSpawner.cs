using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Random = UnityEngine.Random;

// Puts obstacles in the middle of the road ahead of the player (Docs/obstacles.md). For now it is the vintage
// bus from Against; the van built in Blender lost the comparison (2026-11-29) and its slot is empty, but a model
// slot left empty simply falls back to the other one. Each takes one half of the road with its nearest point at the middle,
// so the runner sways to the free half. Most stand along the street, nose ahead or back like the parked cars,
// turned a few degrees; some are left at an angle, like the abandoned cars. An obstacle stands only inside the
// road and where nothing on StreetCover and no enemy spot is in its way; since its own colliders are on
// StreetCover, bullets strike it with sparks and enemies behind it hold fire.
// The runner's body (a circle around the camera, seen from above) hits an obstacle by depth, like a bullet's
// hit / close / dodge: a graze strikes yellow sparks and the run goes on; deeper is a crash, the death screen
// with the obstacle in white. The hit zone sits a little inside what is seen, so only a clear mistake kills.
// Creates itself in every scene with a street and a run (the restart reloads the scene) and keeps its own
// placement along Z and its own pools: the street generator is not touched.
[DisallowMultipleComponent]
public sealed class RoadObstacleSpawner : MonoBehaviour
{
    private const string CoverLayerName = "StreetCover";
    private const float GroundSpotHeight = 1f;   // spots above this are on balconies and bridges

    private sealed class Kind
    {
        public GameObject Prefab;
        public Bounds Bounds;           // mesh bounds in its own space: front along +Z, wheels at y = 0
        public Vector2 HitHalfSize;     // half width and half length of the hit zone
        public float MaxSkew;           // the largest angle to the street that still keeps it on the road
        public readonly Stack<Transform> Spare = new Stack<Transform>();
    }

    private struct Placed
    {
        public Transform Body;
        public Kind Kind;
        public float FarZ;   // the end farthest down the street
    }

    private static RoadObstacleSpawner instance;

    // The runner grazed an obstacle: the contact point (at spark height) and the obstacle's outward normal there.
    // For the camera jolt, the scrape sound and the vibration.
    public static event Action<Vector3, Vector3> Scraped;
    // The runner ran into an obstacle: the contact point. The death screen itself comes from GameSession.
    public static event Action<Vector3> Crashed;

    private RoadObstacleSettings settings;
    private Transform player;
    private int coverMask;
    private float startZ;
    private float nextZ;
    private Kind van;
    private Kind bus;
    private RoadObstacleSettings.Model model;
    private readonly List<Placed> active = new List<Placed>();
    // The obstacle being grazed right now: one shower of sparks per touch, not one per frame.
    private Transform grazing;
    private bool crashed;

    // Distance run since this spawner started, metres.
    public float DistanceRun => player != null ? Mathf.Max(0f, player.position.z - startZ) : 0f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        Scraped = null;
        Crashed = null;
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Ensure();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Ensure();

    // Only a scene with a street and a run gets obstacles.
    private static void Ensure()
    {
        if (instance != null) return;
        if (FindAnyObjectByType<CityStreetSpawner>() == null || FindAnyObjectByType<GameSession>() == null) return;
        new GameObject("Road Obstacles").AddComponent<RoadObstacleSpawner>();
    }

    private void Awake()
    {
        settings = Resources.Load<RoadObstacleSettings>(RoadObstacleSettings.ResourceName);
        if (Camera.main != null) player = Camera.main.transform;
        coverMask = LayerMask.GetMask(CoverLayerName);
        if (settings != null)
        {
            van = MakeKind(settings.van, settings.vanHitHalfSize, settings);
            bus = MakeKind(settings.bus, settings.busHitHalfSize, settings);
            model = settings.model;
            // A missing model falls back to the other one.
            if (van == null && model != RoadObstacleSettings.Model.Bus) model = RoadObstacleSettings.Model.Bus;
            if (bus == null && model != RoadObstacleSettings.Model.Van) model = RoadObstacleSettings.Model.Van;
        }
        if (settings == null || player == null || coverMask == 0 || (van == null && bus == null))
        {
            Debug.LogError($"RoadObstacleSpawner needs Resources/{RoadObstacleSettings.ResourceName} with a van or bus prefab, " +
                $"a main camera and the {CoverLayerName} layer.", this);
            enabled = false;
        }
    }

    private static Kind MakeKind(GameObject prefab, Vector2 hitHalfSize, RoadObstacleSettings settings)
    {
        MeshFilter shape = prefab != null ? prefab.GetComponentInChildren<MeshFilter>(true) : null;
        if (shape == null || shape.sharedMesh == null) return null;
        Bounds bounds = shape.sharedMesh.bounds;
        // A long body turned too far would reach past the kerb: the bus leans less than the van.
        float widest = settings.roadEdge + settings.nearEndPastMiddle.y;
        float maxSkew = settings.skewAngle.y;
        while (maxSkew > 0f && 2f * Reach(bounds, maxSkew) > widest) maxSkew -= 0.5f;
        return new Kind { Prefab = prefab, Bounds = bounds, HitHalfSize = hitHalfSize, MaxSkew = Mathf.Max(0f, maxSkew) };
    }

    // How far a body turned by yaw reaches across the street from its middle.
    private static float Reach(Bounds bounds, float yaw)
    {
        float radians = yaw * Mathf.Deg2Rad;
        return Mathf.Abs(Mathf.Cos(radians)) * bounds.extents.x + Mathf.Abs(Mathf.Sin(radians)) * bounds.extents.z;
    }

    private void OnEnable()
    {
        if (instance != null && instance != this)
        {
            Debug.LogWarning("Only one RoadObstacleSpawner should be active.", this);
            return;
        }
        instance = this;
        if (player == null) return;
        startZ = player.position.z;
        float firstZ = startZ + settings.emptyStart;
        nextZ = firstZ + Random.Range(0f, Gap(firstZ));
    }

    private void OnDisable()
    {
        if (instance == this) instance = null;
    }

    // The street builds its segments in LateUpdate up to 130 m ahead; obstacles go in at 100 m, already built.
    private void LateUpdate()
    {
        float playerZ = player.position.z;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            if (active[i].FarZ + settings.keepBehind > playerZ) continue;
            active[i].Body.gameObject.SetActive(false);
            active[i].Kind.Spare.Push(active[i].Body);
            active.RemoveAt(i);
        }

        while (playerZ + settings.placeAhead >= nextZ)
        {
            TryPlace(nextZ, PickKind());
            nextZ += Gap(nextZ);
        }

        CheckHits();
    }

    private Kind PickKind()
    {
        switch (model)
        {
            case RoadObstacleSettings.Model.Van: return van;
            case RoadObstacleSettings.Model.Bus: return bus;
            default: return Random.value < settings.busShare ? bus : van;
        }
    }

    // How deep the runner's body is in an obstacle's hit zone decides between a graze and a crash.
    private void CheckHits()
    {
        // After a crash the clock stands still on the death screen; nothing more to judge.
        if (crashed || Time.timeScale <= 0f) return;
        Vector3 body = player.position;
        float radius = settings.bodyRadius;
        Transform touched = null;
        for (int i = 0; i < active.Count; i++)
        {
            Transform obstacle = active[i].Body;
            Kind kind = active[i].Kind;
            float halfWidth = kind.HitHalfSize.x;
            float halfLength = kind.HitHalfSize.y;
            Quaternion rotation = obstacle.rotation;
            Vector3 centre = obstacle.position + rotation * new Vector3(kind.Bounds.center.x, 0f, kind.Bounds.center.z);
            Vector3 local = Quaternion.Inverse(rotation) * (body - centre);
            float outX = Mathf.Abs(local.x) - halfWidth;
            float outZ = Mathf.Abs(local.z) - halfLength;
            float depth;
            Vector3 nearest;   // the point of the zone's outline nearest the body, in the obstacle's space
            if (outX <= 0f && outZ <= 0f)
            {
                // The middle of the body is already inside: as deep as the radius and then some.
                depth = radius + Mathf.Min(-outX, -outZ);
                nearest = -outX < -outZ
                    ? new Vector3(Mathf.Sign(local.x) * halfWidth, 0f, local.z)
                    : new Vector3(local.x, 0f, Mathf.Sign(local.z) * halfLength);
            }
            else
            {
                depth = radius - new Vector2(Mathf.Max(outX, 0f), Mathf.Max(outZ, 0f)).magnitude;
                nearest = new Vector3(Mathf.Clamp(local.x, -halfWidth, halfWidth), 0f, Mathf.Clamp(local.z, -halfLength, halfLength));
            }
            if (depth <= 0f) continue;

            touched = obstacle;
            Vector3 point = centre + rotation * nearest;
            point.y = settings.sparkHeight;
            Vector3 normal = body - point;
            normal.y = 0f;
            normal = normal.sqrMagnitude > 0.0001f ? normal.normalized : Vector3.back;
            if (depth > settings.crashDepth)
            {
                crashed = true;
                Crashed?.Invoke(point);
                GameSession.ReportPlayerHit(point, obstacle);
                return;
            }
            if (grazing != obstacle)
            {
                grazing = obstacle;
                ShotEffects.CoverSparks(point, normal, Vector3.forward);
                Scraped?.Invoke(point, normal);
            }
        }
        if (touched == null) grazing = null;
    }

    private float Gap(float z)
    {
        float t = Mathf.Clamp01((z - startZ) / Mathf.Max(1f, settings.peakDistance));
        float average = Mathf.Lerp(settings.gapAtStart, settings.gapAtPeak, t);
        return Mathf.Max(settings.minGap, average * Random.Range(1f - settings.gapJitter, 1f + settings.gapJitter));
    }

    private void TryPlace(float z, Kind kind)
    {
        if (kind == null) return;
        // Pieces of freshly laid segments move without a physics step in between.
        Physics.SyncTransforms();
        bool skewed = Random.value < settings.skewedShare;
        float firstSide = Random.value < 0.5f ? -1f : 1f;
        for (int attempt = 0; attempt <= settings.retries; attempt++)
        {
            float at = z + attempt * settings.retryStep;
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? firstSide : -firstSide;
                // At an angle an obstacle reaches the kerb, where cover may stand; along the street it fits more often.
                if ((skewed && Fit(kind, side, at, SkewedYaw(kind), out Vector3 position, out Quaternion rotation)) ||
                    Fit(kind, side, at, AlongYaw(), out position, out rotation))
                {
                    Spawn(kind, position, rotation);
                    return;
                }
            }
        }
    }

    // Nose ahead or back, a few degrees off the street's line.
    private float AlongYaw()
    {
        return (Random.value < 0.5f ? 0f : 180f) + Random.Range(-settings.alongWobble, settings.alongWobble);
    }

    // Nose to the middle or to the kerb, ahead or back: the four ways the abandoned cars lie. A long body
    // keeps to the angles that leave it on the road.
    private float SkewedYaw(Kind kind)
    {
        float most = Mathf.Min(settings.skewAngle.y, kind.MaxSkew);
        float angle = Random.Range(Mathf.Min(settings.skewAngle.x, most), most);
        return (Random.value < 0.5f ? angle : -angle) + (Random.value < 0.5f ? 0f : 180f);
    }

    // side: the half of the road the obstacle takes (-1 left, 1 right). Fails past the kerb or where its
    // footprint meets cover or a spot.
    private bool Fit(Kind kind, float side, float z, float yaw, out Vector3 position, out Quaternion rotation)
    {
        rotation = Quaternion.Euler(0f, yaw, 0f);
        Bounds bounds = kind.Bounds;
        float halfWidth = bounds.extents.x;
        float halfLength = bounds.extents.z;
        float reachX = Reach(bounds, yaw);

        // Its nearest point to the middle reaches past it towards the free half; the far side stays on the road.
        float nearX = -side * Random.Range(settings.nearEndPastMiddle.x, settings.nearEndPastMiddle.y);
        var centre = new Vector3(nearX + side * reachX, bounds.center.y, z);
        Vector3 centreOffset = rotation * new Vector3(bounds.center.x, 0f, bounds.center.z);
        position = new Vector3(centre.x, 0f, centre.z) - centreOffset;
        if (Mathf.Abs(centre.x) + reachX > settings.roadEdge) return false;

        float margin = settings.clearance;
        var halfSize = new Vector3(halfWidth + margin, bounds.extents.y, halfLength + margin);
        if (Physics.CheckBox(centre, halfSize, rotation, coverMask, QueryTriggerInteraction.Ignore))
            return false;

        Quaternion toLocal = Quaternion.Inverse(rotation);
        var spots = EnemySpot.Active;
        for (int i = 0; i < spots.Count; i++)
        {
            Vector3 spot = spots[i].transform.position;
            if (spot.y > GroundSpotHeight) continue;
            Vector3 local = toLocal * (spot - centre);
            if (Mathf.Abs(local.x) < halfSize.x && Mathf.Abs(local.z) < halfSize.z) return false;
        }
        return true;
    }

    private void Spawn(Kind kind, Vector3 position, Quaternion rotation)
    {
        Transform body = kind.Spare.Count > 0 ? kind.Spare.Pop() : Instantiate(kind.Prefab, transform).transform;
        body.SetPositionAndRotation(position, rotation);
        body.gameObject.SetActive(true);
        // The far end down the street, for handing the obstacle back once the player is past it.
        Bounds bounds = kind.Bounds;
        float farZ = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? -bounds.extents.x : bounds.extents.x, 0f,
                (i & 2) == 0 ? -bounds.extents.z : bounds.extents.z);
            Vector3 world = position + rotation * (new Vector3(bounds.center.x, 0f, bounds.center.z) + corner);
            farZ = Mathf.Max(farZ, world.z);
        }
        active.Add(new Placed { Body = body, Kind = kind, FarZ = farZ });
    }
}
