using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// The run's score. Points come only from risk and reaction:
// - a close dodge is worth more the nearer the bullet passed (the shot's own HitRadius and CloseDistance);
// - a counter-shot kill is worth more the faster the tap came after the ring appeared, and every tap while the
//   pistol was still coming up lowers what it can be worth;
// both times a chain multiplier that grows with each kill and drops back to x1 when a tap window is missed.
// Far misses, bullets stopped by cover and distance give nothing. The best score stays on the phone.
// It only listens to the shot's events and changes nothing in them; the lettering reads it.
[DisallowMultipleComponent]
public sealed class ScoreKeeper : MonoBehaviour
{
    public enum Kind { Close, Kill }

    [Header("Close")]
    [SerializeField, Min(0), Tooltip("Points for a bullet passing right at the close distance.")]
    private int closeMin = 50;
    [SerializeField, Min(0), Tooltip("Points for a bullet passing at the hit radius or nearer.")]
    private int closeMax = 200;
    [SerializeField, Tooltip("Metres before the eyes along a close bullet's trail where its points sit: the nearest spot from the first value on that the camera sees, up to the second.")]
    private Vector2 closeAnchorRange = new Vector2(1.5f, 6f);
    [SerializeField, Range(0f, 0.45f), Tooltip("How far inside the screen edges, as a share of the screen, a close one's points must sit, so the number fits.")]
    private float closeAnchorMargin = 0.18f;

    [Header("Kill")]
    [SerializeField, Min(0), Tooltip("Points for a tap at the very end of the window.")]
    private int killMin = 50;
    [SerializeField, Min(0), Tooltip("Points for a tap within the quick tap time.")]
    private int killMax = 200;
    [SerializeField, Min(0f), Tooltip("Real seconds after the ring appears within which a tap gets the most.")]
    private float quickTap = 0.3f;
    [SerializeField, Min(0), Tooltip("How much each tap while the pistol is still coming up lowers the most a kill can give.")]
    private int earlyTapCost = 50;

    [Header("Chain")]
    [SerializeField, Min(1), Tooltip("Highest chain multiplier; each kill adds one.")]
    private int maxMultiplier = 5;
    [SerializeField, Min(1), Tooltip("Points are rounded to this before the multiplier.")]
    private int roundTo = 10;

    private const string BestKey = "Score.Best";
    // The tap window's length until the first window says otherwise; CounterShot's is 1.25 s.
    private const float DefaultTapWindow = 1.25f;

    private static ScoreKeeper instance;

    // Points awarded, with the multiplier already in them, and where in the world they were earned: for a close one a
    // spot on the bullet's trail just before the eyes, among its rings and in the frame; for a kill the enemy's hit point.
    public static event Action<Kind, int, Vector3> Scored;
    // The chain multiplier changed: up after a kill, back to 1 after a missed tap window.
    public static event Action<int> MultiplierChanged;
    // A tap while the pistol was still coming up lowered what this kill can give, by this many points with the
    // multiplier in them; it comes at the tap. Once the cap is at its floor, early taps cost nothing and say nothing.
    public static event Action<int> PointsLost;

    public static int Score => instance != null ? instance.score : 0;
    public static int Multiplier => instance != null ? instance.multiplier : 1;
    public static int Closes => instance != null ? instance.closes : 0;
    public static int Kills => instance != null ? instance.kills : 0;
    // The best score before this run, and whether this run has beaten it.
    public static int BestBefore => instance != null ? instance.bestBefore : PlayerPrefs.GetInt(BestKey, 0);
    public static bool IsNewBest => instance != null && instance.score > instance.bestBefore;
    public static int Best => Mathf.Max(BestBefore, Score);

    private int score;
    private int multiplier = 1;
    private int closes;
    private int kills;
    private int bestBefore;
    private bool over;
    private float tapWindow = DefaultTapWindow;
    // What each enemy's kill is worth once the counter-shot lands, set at the tap; before the multiplier.
    private readonly Dictionary<EnemyGunman, int> pendingKills = new Dictionary<EnemyGunman, int>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        Scored = null;
        MultiplierChanged = null;
        PointsLost = null;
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

    // Only a scene with a run keeps score; the restart reloads the scene, so each run starts from nothing.
    private static void Ensure()
    {
        if (instance != null) return;
        var session = FindAnyObjectByType<GameSession>();
        if (session != null) session.gameObject.AddComponent<ScoreKeeper>();
    }

    private void OnEnable()
    {
        if (instance != null && instance != this)
        {
            Debug.LogWarning("Only one ScoreKeeper should be active.", this);
            return;
        }
        instance = this;
        bestBefore = PlayerPrefs.GetInt(BestKey, 0);
        Projectile.PassedPlayer += OnPassed;
        CounterShot.TapWindowOpened += OnWindowOpened;
        CounterShot.TapWindowClosed += OnWindowClosed;
        CounterShot.Tapped += OnTapped;
        CounterShot.DryTap += OnDryTap;
        CounterShot.Landed += OnLanded;
        GameSession.HitScreenClosing += OnRunOver;
    }

    private void OnDisable()
    {
        if (instance != this) return;
        Projectile.PassedPlayer -= OnPassed;
        CounterShot.TapWindowOpened -= OnWindowOpened;
        CounterShot.TapWindowClosed -= OnWindowClosed;
        CounterShot.Tapped -= OnTapped;
        CounterShot.DryTap -= OnDryTap;
        CounterShot.Landed -= OnLanded;
        GameSession.HitScreenClosing -= OnRunOver;
        PlayerPrefs.Save();
        instance = null;
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) PlayerPrefs.Save();
    }

    private void OnPassed(Projectile bullet, bool close)
    {
        if (over || !close) return;
        closes++;
        Award(Kind.Close, ClosePoints(bullet.MissDistance, bullet.HitRadius, bullet.CloseDistance), CloseAnchor(bullet));
    }

    // The bullet has just crossed the plane of the eyes, mostly out of the frame by then. Its rings hang along the
    // way it came, ahead of the player, so the points go there: back along its flight to the nearest spot in view.
    private Vector3 CloseAnchor(Projectile bullet)
    {
        // The bullet faces along its flight from launch, so backwards is towards the shooter.
        Vector3 back = -bullet.transform.forward;
        Vector3 crossing = bullet.transform.position;
        float near = Mathf.Max(0f, closeAnchorRange.x);
        float far = Mathf.Max(near, closeAnchorRange.y);
        var view = Camera.main;
        if (view == null) return crossing + back * near;
        // In near-normal time a bullet moves a metre or more a frame, so step back to where it crossed the eyes.
        if (back.z > 0.01f) crossing += back * Mathf.Max(0f, (view.transform.position.z - crossing.z) / back.z);
        for (float d = near; d <= far; d += 0.25f)
        {
            Vector3 point = crossing + back * d;
            Vector3 v = view.WorldToViewportPoint(point);
            float m = closeAnchorMargin;
            if (v.z > 0f && v.x > m && v.x < 1f - m && v.y > m && v.y < 1f - m) return point;
        }
        return crossing + back * far;
    }

    private void OnWindowOpened(float realSeconds)
    {
        if (realSeconds > 0f) tapWindow = realSeconds;
    }

    private void OnTapped(EnemyGunman target, float reactionSeconds, int earlyTaps)
    {
        if (over || target == null) return;
        pendingKills[target] = KillPoints(reactionSeconds, tapWindow, earlyTaps);
    }

    // A tap that fired nothing. Only one counted against a counter-shot still coming up (target set, earlyTaps
    // including this one) can lower anything.
    private void OnDryTap(EnemyGunman target, int earlyTaps)
    {
        if (over || target == null || earlyTaps <= 0) return;
        int lost = (KillCap(earlyTaps - 1) - KillCap(earlyTaps)) * multiplier;
        if (lost > 0) PointsLost?.Invoke(lost);
    }

    private void OnLanded(EnemyGunman target)
    {
        if (over || target == null || !pendingKills.TryGetValue(target, out int points)) return;
        pendingKills.Remove(target);
        kills++;
        // The kill is paid at the chain it extends; the next points get the higher multiplier.
        Award(Kind.Kill, points, target.TargetPoint);
        SetMultiplier(Mathf.Min(maxMultiplier, multiplier + 1));
    }

    private void OnWindowClosed(bool fired)
    {
        if (!over && !fired) SetMultiplier(1);
    }

    private void OnRunOver(float realSeconds)
    {
        over = true;
        PlayerPrefs.Save();
    }

    private void Award(Kind kind, int points, Vector3 at)
    {
        if (points <= 0) return;
        int total = points * multiplier;
        score += total;
        if (score > PlayerPrefs.GetInt(BestKey, 0)) PlayerPrefs.SetInt(BestKey, score);
        Scored?.Invoke(kind, total, at);
    }

    private void SetMultiplier(int value)
    {
        if (value == multiplier) return;
        multiplier = value;
        MultiplierChanged?.Invoke(multiplier);
    }

    // From closeMin at the close distance to closeMax at the hit radius. A bullet that left the frame early may pass
    // even nearer than the hit radius and still be a dodge; it gets the most.
    private int ClosePoints(float miss, float hitRadius, float closeDistance)
    {
        float nearness = closeDistance > hitRadius ? Mathf.InverseLerp(closeDistance, hitRadius, miss) : 1f;
        return Round(Mathf.Lerp(closeMin, closeMax, nearness));
    }

    // killMax for a tap within quickTap of the ring appearing, down to killMin at the end of the window; never more
    // than the cap that each early tap lowers by earlyTapCost, and never below killMin.
    private int KillPoints(float reactionSeconds, float window, int earlyTaps)
    {
        float late = window > quickTap ? Mathf.InverseLerp(quickTap, window, reactionSeconds) : 0f;
        float byReaction = Mathf.Lerp(killMax, killMin, late);
        return Round(Mathf.Min(byReaction, KillCap(earlyTaps)));
    }

    // The most a kill can give after this many early taps.
    private int KillCap(int earlyTaps) => Mathf.Max(killMin, killMax - earlyTapCost * Mathf.Max(0, earlyTaps));

    private int Round(float points) => Mathf.RoundToInt(points / roundTo) * roundTo;
}
