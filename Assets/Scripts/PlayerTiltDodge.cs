using UnityEngine;
using UnityEngine.InputSystem;

// Leans the player sideways and up/down with the device tilt so incoming shots can be dodged.
// The tilt sets where the player goes; how fast they get there thickens with slow motion (Dodge Time Share), so a dodge
// in bullet time is a heavy, deliberate move. At the default the body is even slower than the bullets: slow motion gives
// time to see and decide, not a faster body, and a dodge has to start early. The run's steps from CameraMovement on the same object are added on top,
// and so is the jolt of grazing an obstacle on the road (RoadObstacleSpawner.Scraped).
// On a computer (no tilt sensor) A and D lean the body sideways while held and it comes back to the middle when let go,
// and Ctrl ducks while held; the mouse turns the view the whole run (PlayerLook), and the keys keep working on close.
// Mouse Dodge switches back to the mouse as a paddle (TiltInput): then the view turns only on close, and the body
// stands while it does.
[DisallowMultipleComponent]
public sealed class PlayerTiltDodge : MonoBehaviour
{
    [SerializeField, Min(0.01f), Tooltip("Roll from the horizon in degrees that reaches the full sideways offset.")]
    private float maxRollAngle = 25f;
    [SerializeField, Min(0f), Tooltip("Roll from the horizon in degrees that is still straight, so a slightly crooked grip does not move the player.")]
    private float rollDeadZone = 2f;
    [SerializeField, Min(0.01f), Tooltip("Pitch in degrees that reaches the full vertical offset.")]
    private float maxPitchAngle = 20f;
    [SerializeField, Min(0f)] private float maxSideOffset = 1.4f;
    [SerializeField, Min(0f)] private float maxDuckOffset = 0.9f;
    [SerializeField, Min(0f)] private float maxRiseOffset = 0.3f;
    [SerializeField, Tooltip("Tilting the top edge away raises the player instead of ducking.")]
    private bool invertVertical;
    [SerializeField, Range(0f, 1f), Tooltip("Share of the device roll copied to the camera.")]
    private float cameraRollFactor = 0.4f;
    [SerializeField, Min(0f), Tooltip("Smoothing rate at normal time, per real-time second; higher follows the tilt more tightly.")]
    private float responsiveness = 18f;
    [SerializeField, Range(0f, 2f), Tooltip("How much the dodge slows down with time. 0: the player moves in real time whatever the slow-down. 1: as slowed as the bullets, so slow motion no longer helps the dodge itself. Above 1: slower than the bullets in slow motion, unchanged at normal time. Below 1: slower than in real time, yet quicker than the bullets.")]
    private float dodgeTimeShare = 1.3f;

    [Header("Grazing an obstacle")]
    [SerializeField, Min(0f), Tooltip("How far a graze throws the head away from the obstacle, metres. Kept well under the graze depth on RoadObstacles (0.2 m), so the jolt does not knock the body out of the touch and spark again and again.")]
    private float scrapeShove = 0.05f;
    [SerializeField, Min(0f), Tooltip("Camera roll away from the obstacle on a graze, degrees.")]
    private float scrapeRoll = 4f;
    [SerializeField, Min(0.01f), Tooltip("Game-time seconds the jolt takes to settle; slow motion slows it with the rest of the world.")]
    private float scrapeSettle = 0.3f;

    [Header("Keys (computer)")]
    [SerializeField, Min(0.1f), Tooltip("How fast the place the body heads for moves out to the side while A or D is held, and back to the middle when let go, metres per real-time second. The body follows it as thickly as a tilt, so in slow motion it lags behind.")]
    private float keySideSpeed = 2.8f;
    [SerializeField, Min(0.1f), Tooltip("How fast the place the body heads for goes down while Ctrl is held, and back up when let go, metres per real-time second. The body follows it as thickly as the sideways dodge. At 1.8, the full duck (0.9 m) takes as long as the middle to the side edge.")]
    private float keyDuckSpeed = 1.8f;

    [Header("Mouse dodge (computer, for comparison)")]
    [SerializeField, Tooltip("Off: A / D and Ctrl dodge and the mouse turns the view the whole run. On: the mouse moves the body like a paddle, the view turns only on close, and the body stands while it does.")]
    private bool mouseDodge;
    [SerializeField, Min(0.1f), Tooltip("Mouse travel that takes the body from the full dodge left to the full dodge right, centimetres (an 800-DPI mouse). Ducking and rising, when on, go at the same rate per degree.")]
    private float mouseDodgeTravel = 10f;

    [Header("Look (computer)")]
    [SerializeField, Min(0.1f), Tooltip("Mouse travel for a full turn of the view, centimetres (an 800-DPI mouse). The view turns in real time, whatever the slow-down.")]
    private float lookMouseTravel = 35f;
    [SerializeField, Tooltip("With the keys: when the counter-shot lets the look go (after the shot or when its window ends), the view eases back to straight ahead. Off: the view stays where the player looks. With Mouse Dodge the view always comes back.")]
    private bool lookReturnsAfterShot;
    [SerializeField, Range(0f, 90f), Tooltip("How far the view turns left or right from the run view, degrees.")]
    private float lookSideLimit = 45f;
    [SerializeField, Range(0f, 90f), Tooltip("How far the view turns up, degrees.")]
    private float lookUpLimit = 30f;
    [SerializeField, Range(0f, 90f), Tooltip("How far the view turns down, degrees.")]
    private float lookDownLimit = 20f;
    [SerializeField, Min(0f), Tooltip("Real-time seconds the view takes to ease back to the run view after the look is released; no overshoot.")]
    private float lookReturnTime = 0.25f;

    private Vector2 basePosition;
    private Quaternion baseRotation;
    private Vector2 offset;
    private float roll;
    private float keyTarget;
    private float keyDuckTarget;
    private CameraMovement run;
    // -1: thrown to the left, +1: to the right. Game seconds since the last graze; no jolt before the first one.
    private float scrapeSide;
    private float scrapeTime = float.MaxValue;

    // Current sideways/vertical offset of the dodge from the run line, in metres; the run's steps are not in it.
    public Vector2 Offset => offset;

    private void Awake()
    {
        basePosition = new Vector2(transform.position.x, transform.position.y);
        baseRotation = transform.rotation;
        run = GetComponent<CameraMovement>();
        ConfigureMouse();
        PlayerLook.StartRun();
    }

    private void OnValidate()
    {
        ConfigureMouse();
        if (Application.isPlaying && isActiveAndEnabled) PlayerLook.FreeLook = !mouseDodge;
    }

    // The mouse stops at the full dodge; the travel covers it from one side to the other, ducking and rising at the same rate.
    private void ConfigureMouse()
    {
        float degreesPerCount = 2f * maxRollAngle / (Mathf.Max(0.1f, mouseDodgeTravel) * TiltInput.MouseCountsPerCm);
        TiltInput.ConfigureMouse(mouseDodge, maxRollAngle, maxPitchAngle, degreesPerCount);
    }

    // With the keys the mouse turns the view the whole run; off (the death screen) it turns nothing.
    private void OnEnable()
    {
        RoadObstacleSpawner.Scraped += OnScraped;
        PlayerLook.FreeLook = !mouseDodge;
    }

    private void OnDisable()
    {
        RoadObstacleSpawner.Scraped -= OnScraped;
        PlayerLook.FreeLook = false;
    }

    // The normal points from the obstacle to the runner; the run goes along Z, so only its sideways part throws the head.
    private void OnScraped(Vector3 point, Vector3 normal)
    {
        if (Mathf.Abs(normal.x) < 0.05f) return;
        scrapeSide = Mathf.Sign(normal.x);
        scrapeTime = 0f;
    }

    private void LateUpdate()
    {
        bool keys = TiltInput.UsesMouse && !mouseDodge;
        // With the mouse as the paddle the body stands on close, the mouse turning the view instead (below).
        // With the keys the body keeps dodging while the player aims, to get out of another bullet's way.
        if (keys || !PlayerLook.Active)
        {
            Vector2 target;
            float rollTilt;
            if (keys)
            {
                target = KeyTarget(out float side);
                rollTilt = side * Mathf.Max(0.01f, maxRollAngle - rollDeadZone);
            }
            else
            {
                Vector2 tilt = TiltInput.Angles;
                // A crooked grip needs a dead zone; the mouse has none, so the body follows it from the first count.
                float deadZone = TiltInput.UsesMouse ? 0f : rollDeadZone;
                float rollRange = Mathf.Max(0.01f, maxRollAngle - deadZone);
                rollTilt = Mathf.Clamp(Mathf.Sign(tilt.x) * Mathf.Max(0f, Mathf.Abs(tilt.x) - deadZone), -rollRange, rollRange);
                float side = rollTilt / rollRange;
                // ControlOptions.VerticalDodge switches ducking and rising off entirely.
                float vertical = ControlOptions.VerticalDodge ? Mathf.Clamp(tilt.y / Mathf.Max(0.01f, maxPitchAngle), -1f, 1f) : 0f;
                if (invertVertical) vertical = -vertical;
                target = new Vector2(
                    side * maxSideOffset,
                    vertical >= 0f ? vertical * maxRiseOffset : vertical * maxDuckOffset);
            }

            // In slow motion the same tilt still leads to the same pose, only the way there is thicker.
            float timeFactor = Mathf.Pow(Mathf.Clamp(Time.timeScale, 0.0001f, 1f), dodgeTimeShare);
            float blend = responsiveness > 0f ? 1f - Mathf.Exp(-responsiveness * timeFactor * Time.unscaledDeltaTime) : 1f;
            offset = Vector2.Lerp(offset, target, blend);
            roll = Mathf.Lerp(roll, -rollTilt * cameraRollFactor, blend);
        }
        float degreesPerCount = 360f / (Mathf.Max(0.1f, lookMouseTravel) * TiltInput.MouseCountsPerCm);
        Vector2 look = PlayerLook.Advance(degreesPerCount, lookSideLimit, lookUpLimit, lookDownLimit, lookReturnTime, lookReturnsAfterShot);

        // Only X and Y belong to this component; forward motion along Z is left to CameraMovement.
        // The run's step rides on top of the dodge, unsmoothed: it already follows the run in game time.
        Vector2 step = run != null ? run.StepOffset : Vector2.zero;
        float stepRoll = run != null ? run.StepRollAngle : 0f;
        // A graze throws the head away from the obstacle at once and lets it settle in game time, also unsmoothed.
        float jolt = scrapeTime < scrapeSettle ? Mathf.Pow(1f - scrapeTime / scrapeSettle, 2f) : 0f;
        scrapeTime += Time.deltaTime;
        Vector3 position = transform.position;
        position.x = basePosition.x + offset.x + step.x + scrapeSide * scrapeShove * jolt;
        position.y = basePosition.y + offset.y + step.y;
        // A positive roll tips the top of the view to the left, the way the head goes when thrown left.
        float scrapeTilt = -scrapeSide * scrapeRoll * jolt;
        float totalRoll = roll + stepRoll + scrapeTilt;
        PlayerLook.SetRunRotation(baseRotation * Quaternion.Euler(0f, 0f, totalRoll));
        // Unity applies roll, then pitch, then yaw: the look turns the leaning head around the street's up and its own right.
        transform.SetPositionAndRotation(position, baseRotation * Quaternion.Euler(-look.y, look.x, totalRoll));
    }

    // Where the keys send the body. Held A or D moves that place out to the full dodge in real time, let go it moves back
    // to the middle, and the body follows it thickly, as it follows a tilt. Ctrl does the same downwards, to the full duck
    // and back up, whatever DUCK / RISE says; there is no rising on a computer.
    // side: the place across the dodge, -1 left to 1 right, for the camera lean.
    private Vector2 KeyTarget(out float side)
    {
        var keyboard = Keyboard.current;
        bool usable = keyboard != null && Application.isFocused;
        float input = usable ? (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f) : 0f;
        keyTarget = Mathf.MoveTowards(keyTarget, input * maxSideOffset, keySideSpeed * Time.unscaledDeltaTime);
        side = maxSideOffset > 0f ? keyTarget / maxSideOffset : 0f;
        bool duck = usable && keyboard.ctrlKey.isPressed;
        keyDuckTarget = Mathf.MoveTowards(keyDuckTarget, duck ? -maxDuckOffset : 0f, keyDuckSpeed * Time.unscaledDeltaTime);
        return new Vector2(keyTarget, keyDuckTarget);
    }
}
