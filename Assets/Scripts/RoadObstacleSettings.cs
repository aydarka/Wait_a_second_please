using UnityEngine;

// Tuning of the obstacles in the middle of the road (Docs/obstacles.md). Lives in Resources so the
// spawner, which creates itself in any scene with a street, finds it without touching the scene.
[CreateAssetMenu(menuName = "Noir/Road Obstacles", fileName = ResourceName)]
public sealed class RoadObstacleSettings : ScriptableObject
{
    public const string ResourceName = "RoadObstacles";

    // The user compared the van built in Blender with the bus from Against in the game and kept the bus
    // (2026-11-29): the van slot is empty, and any choice then falls back to the bus.
    public enum Model { Van = 0, Bus = 1, Both = 2 }

    [Tooltip("Which tall obstacle stands on the road; an empty model slot falls back to the other one.")]
    public Model model = Model.Bus;
    [Range(0f, 1f), Tooltip("With both models: the share of buses.")]
    public float busShare = 0.5f;

    [Header("Models (colliders on StreetCover)")]
    [Tooltip("The 1940s panel van built in Blender (Tools/Blender/obstacle_van.py, Prefabs/Obstacles/PanelVan). " +
        "Empty since 2026-11-29: out of the game, the bus won.")]
    public GameObject van;
    [Tooltip("Half width and half length of the van's hit zone, metres: the body at the belt and the bumpers, a little " +
        "inside what is seen (fenders reach 1.12, mirrors 1.21, overriders 2.78), so only a clear mistake kills.")]
    public Vector2 vanHitHalfSize = new Vector2(1f, 2.68f);
    [Tooltip("The vintage bus from Against, its lowest LOD (Tools/Blender/obstacle_bus.py).")]
    public GameObject bus;
    [Tooltip("Half width and half length of the bus's hit zone, metres; it is 2.45 m wide (mirrors) and 7.73 m long.")]
    public Vector2 busHitHalfSize = new Vector2(1.1f, 3.8f);

    [Header("Where along the street")]
    [Min(0f), Tooltip("Obstacles are put this far ahead of the player, metres: inside the built street (130 m) and before enemies take their spots (50 m).")]
    public float placeAhead = 100f;
    [Min(0f), Tooltip("No obstacles over the first metres of a run.")]
    public float emptyStart = 100f;
    [Min(1f), Tooltip("Average distance between obstacles at the start of a run, metres.")]
    public float gapAtStart = 60f;
    [Min(1f), Tooltip("Average distance between obstacles at the peak, metres.")]
    public float gapAtPeak = 25f;
    [Min(1f), Tooltip("Distance run where the gap reaches its peak value; the same 1000 m as the enemies and the slow-down.")]
    public float peakDistance = 1000f;
    [Range(0f, 0.9f), Tooltip("Each gap varies by this share either way.")]
    public float gapJitter = 0.25f;
    [Min(0f), Tooltip("Obstacles never closer to each other than this, metres.")]
    public float minGap = 10f;

    [Header("How an obstacle stands")]
    [Range(0f, 1f), Tooltip("Share of obstacles left at an angle to the street; the rest stand along it.")]
    public float skewedShare = 0.3f;
    [Tooltip("Angle to the street of an obstacle left at an angle (min, max), degrees. Its nose points to the middle or " +
        "to the kerb, ahead or back, like the abandoned cars.")]
    public Vector2 skewAngle = new Vector2(20f, 35f);
    [Range(0f, 15f), Tooltip("An obstacle along the street turns up to this many degrees either way, so they never line up.")]
    public float alongWobble = 5f;

    [Header("Across the road")]
    [Tooltip("How far past the middle of the road the obstacle's nearest point reaches towards the free half (min, max), " +
        "metres. The runner sways up to 1.4 m and is about 0.5 m wide.")]
    public Vector2 nearEndPastMiddle = new Vector2(-0.1f, 0.5f);
    [Min(0f), Tooltip("No part of an obstacle reaches farther from the middle than this, metres: the kerb is at 5.")]
    public float roadEdge = 4.95f;
    [Min(0f), Tooltip("Room kept between an obstacle and the cover at the kerb or an enemy spot, metres.")]
    public float clearance = 0.4f;
    [Min(0f), Tooltip("When both halves are taken by cover, the place moves on by this step, metres.")]
    public float retryStep = 3f;
    [Min(0), Tooltip("How many times the place moves on before this obstacle is skipped.")]
    public int retries = 3;
    [Min(0f), Tooltip("An obstacle goes back to the pool once it is this far behind the player, metres.")]
    public float keepBehind = 8f;

    [Header("Hitting an obstacle")]
    [Min(0.05f), Tooltip("The runner's body around the camera, seen from above, metres.")]
    public float bodyRadius = 0.25f;
    [Min(0f), Tooltip("How deep the body may enter the hit zone and only graze it (sparks, no death), metres; deeper is a crash.")]
    public float crashDepth = 0.2f;
    [Tooltip("Height of the grazing sparks above the road, metres.")]
    public float sparkHeight = 1.2f;

    private void OnValidate()
    {
        nearEndPastMiddle.y = Mathf.Max(nearEndPastMiddle.x, nearEndPastMiddle.y);
        skewAngle.x = Mathf.Clamp(skewAngle.x, 0f, 90f);
        skewAngle.y = Mathf.Clamp(skewAngle.y, skewAngle.x, 90f);
    }
}
