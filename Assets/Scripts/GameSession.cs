using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Run state: counts distance, ends the run on a hit or a crash into an obstacle and restarts the scene. Points are ScoreKeeper's;
// the lettering (title, score, CLOSE ONE, TOO LATE and the report) is GameHud's; this only tells it what happened.
[DisallowMultipleComponent]
public sealed class GameSession : MonoBehaviour
{
    [SerializeField] private Transform player;
    [SerializeField, Min(0f), Tooltip("Real-time seconds before a tap restarts the run.")]
    private float restartDelay = 1.2f;

    [Header("Hit screen")]
    [SerializeField, Min(0.1f), Tooltip("Tip radius of the closed hole around the shooter, in multiples of his height on screen.")]
    private float shooterHoleScale = 1.4f;
    [SerializeField, Min(0f), Tooltip("Smallest tip radius of the closed hole, in screen heights.")]
    private float minShooterHole = 0.1f;
    [SerializeField, Min(0.01f), Tooltip("Real-time seconds the red closes in from the screen edges.")]
    private float hitScreenInDuration = 0.35f;
    [SerializeField, Tooltip("How closed the red is while it comes in: 0 is past the screen edges, 1 is the hole around the shooter.")]
    private AnimationCurve hitScreenIn = new AnimationCurve(new Keyframe(0f, 0f, 0f, 2.5f), new Keyframe(1f, 1f, 0f, 0f));
    [SerializeField, Min(0.01f), Tooltip("Real-time seconds the red takes to leave past the edges after the restart tap.")]
    private float hitScreenOutDuration = 0.3f;
    [SerializeField, Tooltip("How closed the red is while it leaves: starts at 1 around the shooter, ends at 0 past the edges.")]
    private AnimationCurve hitScreenOut = new AnimationCurve(new Keyframe(0f, 1f, 0f, 0f), new Keyframe(1f, 0f, -2.5f, 0f));
    [SerializeField] private Color red = new Color(0.85f, 0.04f, 0.04f);

    [Header("Shooter out of view (computer)")]
    [SerializeField, Min(0.01f), Tooltip("Real-time seconds the head takes to turn to a shooter the hole would not fit around on screen; the red closes in meanwhile.")]
    private float shooterTurnSeconds = 0.35f;
    [SerializeField, Range(0.3f, 1.2f), Tooltip("Share of the hole's tip radius that must stay on screen around the shooter, or the head turns to him. The tips reach 0.7 to 1.2 of it, so at 1.2 the whole star of red teeth shows, tips and all.")]
    private float shooterFitShare = 1.2f;

    [Header("Crash into an obstacle")]
    [SerializeField, Min(0f), Tooltip("How far a crash throws the eyes back against the run, metres, so the obstacle is seen whole.")]
    private float crashThrowBack = 3f;
    [SerializeField, Min(0f), Tooltip("How far the eyes drop on the way back, metres.")]
    private float crashDrop = 0.25f;
    [SerializeField, Tooltip("Roll of the head once thrown back, degrees, away from the side that hit.")]
    private float crashRoll = 6f;
    [SerializeField, Range(0f, 1f), Tooltip("How far the eyes turn from straight ahead towards the middle of the obstacle.")]
    private float crashLookAt = 0.5f;
    [SerializeField, Min(0.01f), Tooltip("Real-time seconds the throw takes; the red closes in meanwhile.")]
    private float crashThrowSeconds = 0.35f;
    [SerializeField, Min(0.1f), Tooltip("Tip radius of the closed hole around an obstacle, in multiples of half its diagonal on screen. The red notches reach in to about half the tip radius, so near 2 they frame the obstacle without biting into it.")]
    private float obstacleHoleScale = 2f;

    // Feet to hat top of a gunman, metres.
    private const float ShooterHeight = 1.95f;

    private static GameSession instance;

    // Hooks for the death-screen sound, both on real time: the red starts closing in on the shooter (over this
    // many seconds), right after the hit; and it starts leaving on the restart tap, the scene reloading this many
    // seconds later.
    public static event Action<float> HitScreenClosing;
    public static event Action<float> HitScreenLeaving;

    private float startZ;
    private float endTime;
    private bool isOver;
    private bool restartPromptShown;
    private GameHud hud;
    private JaggedHole hitScreen;
    private float openHoleRadius;
    private float closedHoleRadius;
    private float leaveTime = float.PositiveInfinity;
    private float runDistance;
    // A crash throws the eyes back from where they hit to where the whole obstacle is in view; a shooter out of
    // view turns the head to him, the eyes staying where they are. Over throwSeconds of real time.
    private Transform thrownEyes;
    private Vector3 throwFrom;
    private Vector3 throwTo;
    private Quaternion throwFromRotation;
    private Quaternion throwToRotation;
    private float throwSeconds;

    // Shooter is the enemy whose bullet hit, and the hit screen closes on him. Anything else is an obstacle the
    // player ran into at point: the crash throws the eyes back and the hit screen closes on the whole obstacle.
    public static void ReportPlayerHit(Vector3 point, Transform shooter)
    {
        if (instance != null && !instance.isOver) instance.EndRun(point, shooter);
    }

    // A dodged shot. A close one (the bullet decides) stamps CLOSE ONE and returns true,
    // so the player fires back at the shooter.
    public static bool ReportDodge(bool close)
    {
        if (instance == null || instance.isOver || !close) return false;
        instance.hud.CloseOne();
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        HitScreenClosing = null;
        HitScreenLeaving = null;
    }

    private void Awake()
    {
        if (player == null && Camera.main != null) player = Camera.main.transform;
        BuildHud();
    }

    private void OnEnable()
    {
        if (instance != null && instance != this)
            Debug.LogWarning("Only one GameSession should be active.", this);
        instance = this;
        startZ = player != null ? player.position.z : 0f;
    }

    private void OnDisable()
    {
        if (instance == this) instance = null;
    }

    private void Update()
    {
        float now = Time.unscaledTime;
        // The distance stops with the run: a crash throws the eyes back, not the run.
        if (!isOver) runDistance = player != null ? Mathf.Max(0f, player.position.z - startZ) : 0f;
        hud.SetScore(runDistance);
        if (!isOver) return;

        float age = now - endTime;
        if (thrownEyes != null)
        {
            // Out fast, settling where the obstacle or the shooter is seen whole; time stands still, so nothing
            // else moves the eyes.
            float thrown = 1f - Mathf.Pow(1f - Mathf.Clamp01(age / Mathf.Max(0.01f, throwSeconds)), 3f);
            thrownEyes.SetPositionAndRotation(
                Vector3.Lerp(throwFrom, throwTo, thrown),
                Quaternion.Slerp(throwFromRotation, throwToRotation, thrown));
        }
        bool leaving = now >= leaveTime;
        var pointer = Pointer.current;
        bool tapped = pointer != null && pointer.press.wasPressedThisFrame && !ControlsPanel.Covers(pointer.position.ReadValue());
        // Only the player's tap restarts the run; a tap on the controls menu belongs to the menu.
        if (!leaving && age >= restartDelay && tapped)
        {
            leaveTime = now;
            leaving = true;
            hud.Leave(hitScreenOutDuration);
            HitScreenLeaving?.Invoke(hitScreenOutDuration);
        }
        if (!restartPromptShown && !leaving && age >= restartDelay)
        {
            restartPromptShown = true;
            hud.ShowRestartPrompt();
        }

        // Pistol Whip-style hit: the red comes in from the screen edges and closes on the shooter,
        // and on restart it leaves the same way.
        float closed = leaving
            ? hitScreenOut.Evaluate(Mathf.Clamp01((now - leaveTime) / hitScreenOutDuration))
            : hitScreenIn.Evaluate(Mathf.Clamp01(age / hitScreenInDuration));
        // Radii far past the edges change nothing on screen, so the curve runs on a log scale.
        hitScreen.HoleRadius = Mathf.Exp(Mathf.LerpUnclamped(Mathf.Log(openHoleRadius), Mathf.Log(closedHoleRadius), closed));

        if (leaving && now - leaveTime >= hitScreenOutDuration)
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void EndRun(Vector3 point, Transform shooter)
    {
        isOver = true;
        endTime = Time.unscaledTime;
        Vector2 centre = new Vector2(0.5f, 0.5f);
        closedHoleRadius = Mathf.Max(0.01f, minShooterHole);
        var view = Camera.main;
        if (view != null && shooter != null)
        {
            var gunman = shooter.GetComponent<EnemyGunman>();
            if (gunman != null) FrameShooter(view, gunman, ref centre);
            else FrameCrash(view, point, shooter, ref centre);
            ShotEffects.Spotlight(shooter);
        }
        hitScreen.HoleCentre = centre;
        openHoleRadius = Mathf.Max(hitScreen.ClearRadius, closedHoleRadius);
        hitScreen.HoleRadius = openHoleRadius;
        hitScreen.enabled = true;
        // TOO LATE takes the half of the screen the hole leaves free.
        hud.Death(centre);
        HitScreenClosing?.Invoke(hitScreenInDuration);
        // Time stops: the player no longer runs on, and the time controller cannot answer the flinch.
        foreach (var controller in FindObjectsByType<TimeScaleController>(FindObjectsSortMode.None))
            controller.enabled = false;
        foreach (var dodge in FindObjectsByType<PlayerTiltDodge>(FindObjectsSortMode.None))
            dodge.enabled = false;
        Time.timeScale = 0f;
    }

    // The hole closes on the shooter: centred between his feet and hat, sized to his height on screen. He steps
    // back to where he fired from, so the hole opens there and not behind his cover. On a computer the player
    // may be looking away: if the hole would not fit on screen around him, the head turns to him while the red
    // closes in, only as far as it takes. On a phone, or with the hole on screen, the eyes stay as they are.
    private void FrameShooter(Camera view, EnemyGunman gunman, ref Vector2 centre)
    {
        Vector3 stand = gunman.ShootingPosition;
        Transform eyes = view.transform;
        if (PlayerLook.Active && !ShooterFits(view, stand, out float keep))
        {
            throwFrom = eyes.position;
            throwTo = eyes.position;
            throwFromRotation = eyes.rotation;
            throwToRotation = TurnTo(view, stand + Vector3.up * ShooterHeight * 0.5f, keep);
            throwSeconds = shooterTurnSeconds;
            thrownEyes = eyes;
            // Measured from where the head ends up: it turns there for the measure and comes straight back.
            eyes.rotation = throwToRotation;
            MeasureShooter(view, stand, ref centre);
            eyes.rotation = throwFromRotation;
            return;
        }
        MeasureShooter(view, stand, ref centre);
    }

    private void MeasureShooter(Camera view, Vector3 stand, ref Vector2 centre)
    {
        Vector3 feet = view.WorldToViewportPoint(stand);
        Vector3 hat = view.WorldToViewportPoint(stand + Vector3.up * ShooterHeight);
        if (feet.z <= 0f || hat.z <= 0f) return;
        centre = ClampCentre(Vector2.Lerp(feet, hat, 0.5f));
        closedHoleRadius = Mathf.Max(closedHoleRadius, Mathf.Abs(hat.y - feet.y) * shooterHoleScale);
    }

    // Whether shooterFitShare of the hole's tip radius (keep, in screen heights) stays on screen around the
    // shooter's middle as the eyes look now. False too when he is behind the eyes.
    private bool ShooterFits(Camera view, Vector3 stand, out float keep)
    {
        Vector3 feet = view.WorldToViewportPoint(stand);
        Vector3 hat = view.WorldToViewportPoint(stand + Vector3.up * ShooterHeight);
        float tanVertical = Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float distance = Vector3.Distance(view.transform.position, stand + Vector3.up * ShooterHeight * 0.5f);
        // His height on screen, in screen heights: as projected when in front, by distance otherwise.
        float height = feet.z > 0f && hat.z > 0f ? Mathf.Abs(hat.y - feet.y)
            : ShooterHeight / Mathf.Max(0.1f, distance * 2f * tanVertical);
        keep = Mathf.Max(minShooterHole, height * shooterHoleScale) * shooterFitShare;
        if (feet.z <= 0f || hat.z <= 0f) return false;
        Vector2 middle = Vector2.Lerp(feet, hat, 0.5f);
        Vector2 fit = FitOnScreen(middle, keep, view.aspect);
        return Mathf.Abs(fit.x - middle.x) < 1e-4f && Mathf.Abs(fit.y - middle.y) < 1e-4f;
    }

    // The nearest place on screen (viewport) where a point keeps keep screen heights from every edge; the middle
    // of the screen along an axis too short for it. Counted in screen heights across too, so the round hole fits
    // the same both ways.
    private static Vector2 FitOnScreen(Vector2 onScreen, float keep, float aspect)
    {
        float x = keep <= aspect - keep ? Mathf.Clamp(onScreen.x * aspect, keep, aspect - keep) / aspect : 0.5f;
        float y = keep <= 1f - keep ? Mathf.Clamp(onScreen.y, keep, 1f - keep) : 0.5f;
        return new Vector2(x, y);
    }

    // The head's rotation, the eyes where they are, that brings a point to the nearest place on screen where it
    // keeps keep from the edges: first sideways about the street's up, then up or down about the head's own right
    // only if it still sits too high or low, so the horizon stays as it is. A few rounds settle the perspective.
    private static Quaternion TurnTo(Camera view, Vector3 point, float keep)
    {
        Transform eyes = view.transform;
        Quaternion start = eyes.rotation;
        Quaternion rotation = start;
        Vector3 toPoint = point - eyes.position;
        for (int round = 0; round < 4 && toPoint.sqrMagnitude > 0.0001f; round++)
        {
            eyes.rotation = rotation;
            Vector3 seen = view.WorldToViewportPoint(point);
            Vector2 target = seen.z > 0f ? FitOnScreen(seen, keep, view.aspect) : new Vector2(0.5f, 0.5f);
            if (seen.z > 0f && Mathf.Abs(target.x - seen.x) < 0.002f && Mathf.Abs(target.y - seen.y) < 0.002f) break;
            Vector3 ray = view.ViewportPointToRay(new Vector3(target.x, seen.z > 0f ? seen.y : 0.5f, 0f)).direction;
            float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(ray, Vector3.up), Vector3.ProjectOnPlane(toPoint, Vector3.up), Vector3.up);
            rotation = Quaternion.AngleAxis(yaw, Vector3.up) * rotation;

            eyes.rotation = rotation;
            seen = view.WorldToViewportPoint(point);
            if (seen.z <= 0f) continue;
            target = FitOnScreen(seen, keep, view.aspect);
            if (Mathf.Abs(target.y - seen.y) < 0.002f) continue;
            ray = view.ViewportPointToRay(new Vector3(seen.x, target.y, 0f)).direction;
            Vector3 right = rotation * Vector3.right;
            float pitch = Vector3.SignedAngle(Vector3.ProjectOnPlane(ray, right), Vector3.ProjectOnPlane(toPoint, right), right);
            rotation = Quaternion.AngleAxis(pitch, right) * rotation;
        }
        eyes.rotation = start;
        return rotation;
    }

    // The eyes are right at the obstacle when the body hits it, so the crash throws them back against the run
    // and a little down, the head turned partly towards the obstacle and rolled away from the side that hit. The
    // hole closes on the whole obstacle as it is seen from there.
    private void FrameCrash(Camera view, Vector3 point, Transform obstacle, ref Vector2 centre)
    {
        Transform eyes = view.transform;
        throwFrom = eyes.position;
        throwFromRotation = eyes.rotation;

        // Each part's own box turns with it, so a car left at an angle is measured by its outline and not by the
        // much larger world-aligned box around it.
        var corners = new List<Vector3>();
        foreach (var part in obstacle.GetComponentsInChildren<Renderer>())
        {
            Bounds local = part.localBounds;
            for (int corner = 0; corner < 8; corner++)
                corners.Add(part.transform.TransformPoint(local.center + Vector3.Scale(local.extents, CornerSign(corner))));
        }
        if (corners.Count == 0) corners.Add(obstacle.position);
        var body = new Bounds(corners[0], Vector3.zero);
        foreach (var corner in corners) body.Encapsulate(corner);

        throwTo = throwFrom + Vector3.back * crashThrowBack + Vector3.down * crashDrop;
        // From the run view, not where the player happens to look on a computer: the obstacle is ahead on the road.
        Quaternion run = PlayerLook.RunRotation;
        Vector3 ahead = Vector3.ProjectOnPlane(run * Vector3.forward, Vector3.up);
        if (ahead.sqrMagnitude < 0.0001f) ahead = Vector3.forward;
        Vector3 toObstacle = body.center - throwTo;
        Vector3 look = toObstacle.sqrMagnitude > 0.0001f
            ? Vector3.Slerp(ahead.normalized, toObstacle.normalized, crashLookAt)
            : ahead.normalized;
        float side = Vector3.Dot(point - throwFrom, run * Vector3.right) >= 0f ? 1f : -1f;
        throwToRotation = Quaternion.LookRotation(look, Vector3.up) * Quaternion.AngleAxis(side * crashRoll, Vector3.forward);
        throwSeconds = crashThrowSeconds;
        thrownEyes = eyes;

        // Measured from where the eyes end up: the eyes go there for the measure and come straight back.
        eyes.SetPositionAndRotation(throwTo, throwToRotation);
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);
        bool seen = false;
        foreach (var corner in corners)
        {
            Vector3 onScreen = view.WorldToViewportPoint(corner);
            if (onScreen.z <= 0f) continue;
            min = Vector2.Min(min, onScreen);
            max = Vector2.Max(max, onScreen);
            seen = true;
        }
        eyes.SetPositionAndRotation(throwFrom, throwFromRotation);
        if (!seen) return;

        // Only what is on screen counts, or a long car seen at an angle would push the hole past the edges.
        min = Vector2.Max(min, Vector2.zero);
        max = Vector2.Min(max, Vector2.one);
        if (max.x <= min.x || max.y <= min.y) return;
        centre = ClampCentre((min + max) * 0.5f);
        // The hole is round in screen heights, so the width counts by the screen's aspect.
        float halfWidth = (max.x - min.x) * 0.5f * view.aspect;
        float halfHeight = (max.y - min.y) * 0.5f;
        closedHoleRadius = Mathf.Max(closedHoleRadius, Mathf.Sqrt(halfWidth * halfWidth + halfHeight * halfHeight) * obstacleHoleScale);
    }

    private static Vector3 CornerSign(int corner) =>
        new Vector3((corner & 1) != 0 ? 1f : -1f, (corner & 2) != 0 ? 1f : -1f, (corner & 4) != 0 ? 1f : -1f);

    private static Vector2 ClampCentre(Vector2 centre) =>
        new Vector2(Mathf.Clamp(centre.x, 0.05f, 0.95f), Mathf.Clamp(centre.y, 0.05f, 0.95f));

    // During the run, once every shot has had its Update to take a tap, the counter-shot judges the taps that
    // fired nothing (the dry click). The death screen's tap only restarts.
    private void LateUpdate()
    {
        if (!isOver) CounterShot.JudgeDryTap();
    }

    private void OnDestroy()
    {
        // Scene reloads must not inherit the stopped time of a death if no controller takes over.
        if (isOver) Time.timeScale = 1f;
    }

    private void BuildHud()
    {
        var canvasObject = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler));
        canvasObject.transform.SetParent(transform, false);
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        hitScreen = new GameObject("Hit Screen", typeof(RectTransform), typeof(JaggedHole)).GetComponent<JaggedHole>();
        hitScreen.transform.SetParent(canvasObject.transform, false);
        Stretch(hitScreen.rectTransform, Vector2.zero, Vector2.one);
        hitScreen.color = red;
        hitScreen.raycastTarget = false;
        hitScreen.enabled = false;

        // Lettering draws over the red.
        hud = GameHud.Create(canvasObject.transform);
    }

    private static void Stretch(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
