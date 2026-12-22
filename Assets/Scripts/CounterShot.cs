using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// The player's answer to a close dodge, played as one slow-motion beat: the enemy bullet slips past the ear and
// the pistol comes up from below the frame, aimed at the enemy who fired, while time is held slow. Once it is up
// the world darkens, the enemy and the pistol stand out white and a yellow ring closes on the enemy's chest: a tap
// anywhere fires, and only after the shot does time pick up. If the ring closes first the chance is gone, the
// pistol drops away and the enemy goes back into cover.
// On a computer (Docs/pc-steam.md) there is no tap: the mouse turns the view (PlayerLook; with the keys dodging it
// does so the whole run, and only Mouse Dodge has the body stand from the close), a yellow cross sits in the middle
// of the screen while the ring is up, and the shot goes off by itself the moment the cross is on the enemy, from the
// feet to the top of the hat (a little wider when he is far), with no cover in between. Turning takes longer than a
// tap, so the window is longer there. A click does nothing.
// The shot flies in game time with the same air rings as enemy shots, always lands, and the enemy dies the
// moment it arrives. As in Superhot the flight runs at normal speed in tilt time control, but only while no
// enemy bullet is still coming at the player: another shot in the air keeps time in the player's hands.
[DisallowMultipleComponent]
public sealed class CounterShot : MonoBehaviour
{
    [SerializeField, Min(0.01f), Tooltip("Flight speed, metres per game second.")]
    private float speed = 50f;
    [SerializeField, Tooltip("Launch point on screen (0 to 1 across and up) when there is no pistol to fire from.")]
    private Vector2 hipOnScreen = new Vector2(0.78f, 0.12f);
    [SerializeField, Min(0.05f), Tooltip("Launch point distance in front of the eyes without a pistol, metres.")]
    private float hipDepth = 0.6f;
    [SerializeField, Min(0.1f), Tooltip("Real-time seconds the player has to tap once the pistol is up; the yellow ring on the enemy closes over this time.")]
    private float tapWindow = 1.25f;
    [SerializeField, Min(0f), Tooltip("Muzzle flash radius, metres.")]
    private float flashRadius = 0.16f;
    [SerializeField, Min(0f), Tooltip("Real-time seconds the muzzle flash stays on screen.")]
    private float flashSeconds = 0.18f;
    [SerializeField, Min(0f), Tooltip("Real-time seconds the slow motion lasts after the shot leaves, so the flash and the kick read before time picks up.")]
    private float slowAfterShot = 0.1f;
    [SerializeField, Min(0.01f), Tooltip("Bullet size at the muzzle relative to the model; it shrinks back to the model size at the enemy.")]
    private float launchScale = 2.5f;
    [SerializeField] private AirRingTrail rings = new AirRingTrail();

    [Header("Aiming by turning the view (computer)")]
    [SerializeField, Min(0.1f), Tooltip("Real-time seconds the player has to bring the cross onto the enemy once the pistol is up, in place of the tap window: turning the view takes longer than a tap.")]
    private float lookWindow = 2f;
    [SerializeField, Min(0f), Tooltip("Real-time seconds from the ring's appearance before the shot may go off by itself, so an enemy already under the cross is not shot the very instant the chance opens.")]
    private float autoFireDelay = 0.15f;
    [SerializeField, Min(0.05f), Tooltip("Half the width of the enemy's silhouette for the cross, metres.")]
    private float silhouetteRadius = 0.25f;
    [SerializeField, Range(0f, 5f), Tooltip("The cross catches the enemy at least this many degrees from his body's axis, so a distant enemy, a few pixels wide, can still be caught. Near ones keep their silhouette.")]
    private float minCatchAngle = 1f;
    [SerializeField, Min(0f), Tooltip("How far the silhouette reaches above the head bone, metres: the hat.")]
    private float hatHeight = 0.2f;
    [SerializeField, Min(0.5f), Tooltip("Silhouette height from the feet when the enemy has no head bone, metres.")]
    private float standingHeight = 1.95f;

    // Hooks for sound and effects: the shot leaves the muzzle (at that point); it reaches the enemy, who dies.
    public static event Action<Vector3> Fired;
    public static event Action<EnemyGunman> Landed;
    // Hooks for the tap prompt: the chance to shoot back opens (for this many real seconds: tapWindow, or lookWindow
    // on a computer), and it closes, fired or missed.
    public static event Action<float> TapWindowOpened;
    public static event Action<bool> TapWindowClosed;
    // Hook for the score: the tap that fires a shot, raised just before TapWindowClosed(true) and Fired. Gives the
    // enemy it is fired at, the real seconds from the ring's appearance to the tap, and the early taps this shot
    // saw: taps from the close until its ring appeared, while the pistol was coming up (none of them fired).
    // On a computer it is raised when the shot goes off by itself: the seconds are those until the cross found
    // the enemy, and there are no early taps.
    public static event Action<EnemyGunman, float, int> Tapped;
    // Hook for the dry click and the points lost: a tap in the run that fired nothing, once per tap. While a shot's
    // pistol is still coming up the tap is early for it: target is that shot's enemy (the oldest, if several) and
    // earlyTaps its count with this tap. Otherwise target is null and earlyTaps 0.
    public static event Action<EnemyGunman, int> DryTap;

    // Shots waiting for the tap, oldest first: one tap fires one of them.
    private static readonly List<CounterShot> waiting = new List<CounterShot>();
    // Shots whose pistol is still coming up, oldest first: a tap now is early for them.
    private static readonly List<CounterShot> drawing = new List<CounterShot>();
    private static int tapUsedFrame = -1;
    private const string CoverLayer = "StreetCover";

    private EnemyGunman target;
    private Transform head;
    private int coverMask;
    private PlayerGun gun;
    private Renderer[] parts;
    private bool windowOpen;
    private float windowOpenedAt;
    private float windowSeconds;
    private int earlyTaps;
    private bool launched;
    private bool slowHeld;
    private float launchedAt;
    private Vector3 launchPosition;
    private Vector3 initialScale;
    private float flown;

    // True while the player may tap to shoot back.
    public static bool AwaitingTap => waiting.Count > 0;
    // Where the yellow ring of the shot the next tap fires sits on screen, in pixels, and the radius it starts
    // at, in pixels, so the tap prompt can stand beside it. False while no shot waits for a tap.
    public static bool TryGetTapRing(out Vector2 screenCentre, out float startRadiusPixels)
    {
        screenCentre = Vector2.zero;
        startRadiusPixels = 0f;
        var view = Camera.main;
        if (waiting.Count == 0 || view == null || waiting[0].target == null) return false;
        ShotEffects.TargetRingStart(view, waiting[0].target.TargetPoint, out Vector3 centre, out float radius);
        Vector3 screen = view.WorldToScreenPoint(centre);
        if (screen.z <= 0f) return false;
        Vector3 edge = view.WorldToScreenPoint(centre + view.transform.right * radius);
        screenCentre = screen;
        startRadiusPixels = Vector2.Distance(screen, edge);
        return true;
    }

    // Answers the enemy; one already dead or gone gets no answer.
    public static void Fire(EnemyGunman enemy)
    {
        if (enemy == null || enemy.IsDead || !enemy.isActiveAndEnabled) return;
        var prefab = Resources.Load<CounterShot>("PlayerBullet");
        if (prefab == null)
        {
            Debug.LogError("CounterShot needs the PlayerBullet prefab in a Resources folder.");
            return;
        }
        // He stays out of cover from now on, while the pistol comes up.
        enemy.HoldExposed();
        Instantiate(prefab).Prepare(enemy);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Fired = null;
        Landed = null;
        TapWindowOpened = null;
        TapWindowClosed = null;
        Tapped = null;
        DryTap = null;
        waiting.Clear();
        drawing.Clear();
        tapUsedFrame = -1;
    }

    // The dodge has just counted: time is held slow while the bullet slips past and the pistol comes up.
    // The shot waits unseen until the player taps.
    private void Prepare(EnemyGunman enemy)
    {
        target = enemy;
        // The same head bone EnemyGunman aims a head shot at: the silhouette follows it out of a crouch.
        foreach (var bone in enemy.GetComponentsInChildren<Transform>(true))
            if (bone.name == "head1") { head = bone; break; }
        coverMask = LayerMask.GetMask(CoverLayer);
        // On a computer the look is held until the shot: with Mouse Dodge this is what lets the mouse turn the view
        // (and the body stand); with the keys the view is free anyway. With a tilt sensor nothing changes.
        PlayerLook.Hold(this);
        initialScale = transform.localScale;
        parts = GetComponentsInChildren<Renderer>();
        SetVisible(false);
        rings.Restart();
        HoldSlowMotion(true);
        drawing.Add(this);
        gun = PlayerGun.Draw(this, enemy.TargetPoint);
        ShotEffects.BeginFocus(this, enemy, gun != null ? gun.Parts : null);
    }

    private void Update()
    {
        if (target == null || target.IsDead || !target.isActiveAndEnabled)
        {
            Destroy(gameObject);
            return;
        }
        // The enemy may still be stepping out of cover, so the aim follows his chest every frame. While the player
        // turns the view, the pistol points where the cross is instead.
        var view = Camera.main;
        if (gun != null) gun.Aim(PlayerLook.Active && view != null ? CrossPoint(view) : target.TargetPoint);
        if (!launched)
        {
            WaitForTap(view);
            return;
        }
        // The shot is out: a moment later the slow motion and the look let go (what the view does then is
        // PlayerTiltDodge's: back to the run with Mouse Dodge, or where the player looks with the keys).
        if (slowHeld && Time.unscaledTime - launchedAt >= slowAfterShot)
        {
            HoldSlowMotion(false);
            PlayerLook.Release(this);
        }
        if (!slowHeld) HoldTimeWhileSafe();

        Vector3 path = target.TargetPoint - launchPosition;
        float length = path.magnitude;
        flown += speed * Time.deltaTime;
        if (flown >= length)
        {
            Landed?.Invoke(target);
            target.Die(path);
            Destroy(gameObject);
            return;
        }
        Place(launchPosition + path / length * flown, path, flown / length);
        rings.Emit(launchPosition, path / length * speed, flown, launchScale, 1f, length);
    }

    // The chance opens once the pistol is up; the ring closes over the window in real time, as the moment is
    // held slow. The oldest waiting shot takes the tap. On a computer each waiting shot goes off by itself once
    // the cross is on its enemy, one shot a frame; the window is longer there. The cross shows only while a shot is
    // possible: with the ring, gone with the shot or the end of the window.
    private void WaitForTap(Camera view)
    {
        bool aimsByLook = PlayerLook.Active;
        if (!windowOpen)
        {
            if (gun != null && !gun.IsUp) return;
            windowOpen = true;
            windowOpenedAt = Time.unscaledTime;
            windowSeconds = aimsByLook ? lookWindow : tapWindow;
            drawing.Remove(this);
            waiting.Add(this);
            TapWindowOpened?.Invoke(windowSeconds);
        }
        float open = Time.unscaledTime - windowOpenedAt;
        float closing = open / windowSeconds;
        ShotEffects.TargetRing(this, closing);
        ShotEffects.Crosshair(this, aimsByLook);
        bool fire = view != null && (aimsByLook
            ? tapUsedFrame != Time.frameCount && open >= autoFireDelay && UnderCross(view)
            : waiting.Count > 0 && waiting[0] == this && TappedThisFrame());
        if (fire)
        {
            tapUsedFrame = Time.frameCount;
            Tapped?.Invoke(target, Time.unscaledTime - windowOpenedAt, earlyTaps);
            CloseWindow(true);
            Launch(view);
        }
        else if (closing >= 1f)
        {
            // Too late: the pistol drops away and the enemy goes back into cover, free to shoot again.
            CloseWindow(false);
            target.ReleaseExposed();
            Destroy(gameObject);
        }
    }

    // A tap that fired nothing: GameSession calls this once a frame during the run, after every shot's Update, so a
    // tap that fired a waiting shot this frame is not counted. While a pistol is coming up the tap is early for
    // every such shot (counted against its score) and the pistol jerks like a dry trigger pull.
    public static void JudgeDryTap()
    {
        if (tapUsedFrame == Time.frameCount || !PressedThisFrame()) return;
        tapUsedFrame = Time.frameCount;
        CounterShot early = null;
        foreach (var shot in drawing)
        {
            if (shot == null) continue;
            shot.earlyTaps++;
            if (early == null) early = shot;
        }
        if (early != null) PlayerGun.DryFire();
        DryTap?.Invoke(early != null ? early.target : null, early != null ? early.earlyTaps : 0);
    }

    // A tap anywhere but on the controls menu, not one another shot already took this frame.
    private static bool TappedThisFrame() => tapUsedFrame != Time.frameCount && PressedThisFrame();

    // Never with the mouse: on a computer the shot goes off by itself, and a click is neither a shot nor a dry tap.
    private static bool PressedThisFrame()
    {
        if (TiltInput.UsesMouse) return false;
        var pointer = Pointer.current;
        return pointer != null && pointer.press.wasPressedThisFrame && !ControlsPanel.Covers(pointer.position.ReadValue());
    }

    // Whether the middle of the screen is on this enemy, a body from the feet to the top of the hat, or within
    // minCatchAngle of it when he is far, and the part of him nearest the cross is not behind anything on the cover
    // layer: legs behind a car do not count. Judged on the frame the player last saw.
    private bool UnderCross(Camera view)
    {
        Transform eyes = view.transform;
        Vector3 feet = target.transform.position;
        Vector3 top = head != null ? head.position + Vector3.up * hatHeight : feet + Vector3.up * standingHeight;
        ClosestOnRay(eyes.position, eyes.forward, feet, top, out float along, out Vector3 nearest, out float miss);
        float catchRadius = Mathf.Max(silhouetteRadius, along * Mathf.Tan(minCatchAngle * Mathf.Deg2Rad));
        if (miss > catchRadius) return false;
        // The line of sight to that part of the body, not the cross's own ray: past the edge of his cover the ray
        // would strike the wall beside him.
        Vector3 toBody = nearest - eyes.position;
        float clear = toBody.magnitude - silhouetteRadius;
        return coverMask == 0 || clear <= 0f ||
            !Physics.Raycast(eyes.position, toBody.normalized, clear, coverMask, QueryTriggerInteraction.Ignore);
    }

    // Where the cross points, as far away as the enemy is: the pistol turns to it.
    private Vector3 CrossPoint(Camera view)
    {
        Transform eyes = view.transform;
        return eyes.position + eyes.forward * Vector3.Distance(eyes.position, target.TargetPoint);
    }

    // Where a ray (unit direction) comes closest to a segment from a to b: how far along the ray, the point on the
    // segment, and how far apart they are there. The nearest pair of points on the two lines, kept on the segment
    // and in front of the eyes.
    private static void ClosestOnRay(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, out float along,
        out Vector3 nearest, out float miss)
    {
        Vector3 segment = b - a;
        Vector3 offset = origin - a;
        float lengthSquared = Mathf.Max(segment.sqrMagnitude, 1e-6f);
        float lean = Vector3.Dot(direction, segment);
        float ahead = Vector3.Dot(direction, offset);
        float side = Vector3.Dot(segment, offset);
        float parallel = lengthSquared - lean * lean;
        float s = parallel > 1e-6f ? Mathf.Clamp01((side - ahead * lean) / parallel) : 0f;
        along = Mathf.Max(0f, s * lean - ahead);
        s = Mathf.Clamp01((side + along * lean) / lengthSquared);
        along = Mathf.Max(0f, s * lean - ahead);
        nearest = a + segment * s;
        miss = Vector3.Distance(origin + direction * along, nearest);
    }

    private void CloseWindow(bool fired)
    {
        if (!windowOpen) return;
        windowOpen = false;
        waiting.Remove(this);
        ShotEffects.EndFocus(this);
        TapWindowClosed?.Invoke(fired);
    }

    private void Launch(Camera view)
    {
        launched = true;
        launchedAt = Time.unscaledTime;
        launchPosition = gun != null
            ? gun.MuzzlePosition
            : view.ViewportToWorldPoint(new Vector3(hipOnScreen.x, hipOnScreen.y, hipDepth));
        flown = 0f;
        ShotEffects.PlayerFlash(view, launchPosition, flashRadius, flashSeconds);
        if (gun != null) gun.Kick();
        SetVisible(true);
        Place(launchPosition, target.TargetPoint - launchPosition, 0f);
        Fired?.Invoke(launchPosition);
    }

    // Landing, a missed chance, losing the target or a scene reload all end the shot here.
    private void OnDestroy()
    {
        drawing.Remove(this);
        CloseWindow(false);
        ShotEffects.EndFocus(this);
        HoldSlowMotion(false);
        TimeScaleController.ReleaseNormalTime(this);
        PlayerGun.Holster(this);
        PlayerLook.Release(this);
    }

    // Slow motion from the dodge until just after the shot, in both time controls.
    private void HoldSlowMotion(bool hold)
    {
        slowHeld = hold;
        if (hold) TimeScaleController.HoldSlowMotion(this);
        else TimeScaleController.ReleaseSlowMotion(this);
    }

    // Normal time while the shot flies, unless an enemy bullet is still on its way to the player. Once that
    // bullet has passed, normal time comes back for the rest of the flight; a bullet fired meanwhile lets
    // time settle back to slow.
    private void HoldTimeWhileSafe()
    {
        if (Projectile.AnyApproaching) TimeScaleController.ReleaseNormalTime(this);
        else TimeScaleController.HoldNormalTime(this);
    }

    private void Place(Vector3 position, Vector3 direction, float progress)
    {
        if (direction.sqrMagnitude > 0f) transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction));
        else transform.position = position;
        transform.localScale = initialScale * Mathf.Lerp(launchScale, 1f, progress);
    }

    private void SetVisible(bool visible)
    {
        foreach (var part in parts) part.enabled = visible;
    }
}
