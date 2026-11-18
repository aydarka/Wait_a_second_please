using System;
using UnityEngine;

// Runs the player forward along Z in game time and gives the run its steps: the head drops as each foot lands
// and sways over the foot it stands on. The steps follow the distance run, so slow motion slows them with the run.
// PlayerTiltDodge puts the step on the camera on top of the dodge; without it the run has no steps.
[DisallowMultipleComponent]
public sealed class CameraMovement : MonoBehaviour
{
    [SerializeField, Min(0f)] private float speed = 6f;
    [SerializeField, Min(0.1f), Tooltip("Distance run per step, metres. At 6 m/s, 2 m gives three steps a second, a running stride.")]
    private float stepLength = 2f;
    [SerializeField, Min(0f), Tooltip("How far the head drops as a foot lands, metres.")]
    private float stepDip = 0.035f;
    [SerializeField, Min(0f), Tooltip("How far the head sways over the foot it stands on, metres; one sway covers two steps.")]
    private float stepSway = 0.02f;
    [SerializeField, Min(0f), Tooltip("Camera roll that goes with the sway, degrees.")]
    private float stepRoll = 0.5f;

    // Steps from the start, counted from half a step, so the run starts in the neutral pose between two landings.
    private float stepPhase = 0.5f;

    public float Speed => isActiveAndEnabled ? Mathf.Max(0f, speed) : 0f;

    // The step's pull on the head: sideways (x) and down (y), metres, and the roll that goes with it, degrees.
    public Vector2 StepOffset { get; private set; }
    public float StepRollAngle { get; private set; }

    // A foot hit the ground, at the lowest point of the head: true for the right foot. Comes in game time.
    public static event Action<bool> FootLanded;

    private void Update()
    {
        float run = Speed * Time.deltaTime;
        transform.position += Vector3.forward * run;

        int landedBefore = Mathf.FloorToInt(stepPhase);
        stepPhase += run / Mathf.Max(0.1f, stepLength);
        for (int step = landedBefore + 1; step <= Mathf.FloorToInt(stepPhase); step++)
            FootLanded?.Invoke((step & 1) == 0);

        // The head bounces like a ball: a sharp low at each landing, a round top in between. The sway swings
        // over the left foot on odd steps and the right one on even steps.
        float sway = Mathf.Cos(Mathf.PI * stepPhase);
        StepOffset = new Vector2(
            stepSway * sway,
            -stepDip * (1f - Mathf.Abs(Mathf.Sin(Mathf.PI * stepPhase))));
        // Same sense as the dodge roll for the same sideways shift.
        StepRollAngle = -stepRoll * sway;
    }
}
