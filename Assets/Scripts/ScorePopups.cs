using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;

// Points as they are earned, each on the screen where it comes from, then into the score (the user's choices,
// 2026-11-28/29):
// - a kill: red, big and solid; it swells in the wound at the counter-shot's hit and is knocked out of it like a
//   splash of blood, with a spurt of red drops, the way the bullet was going across the screen, fast and braking;
//   it holds a moment to be read, then flies into the score. Its size follows the enemy's distance only a little.
//   It and its drops are drawn by the camera into the street's picture (a Screen Space Camera canvas): over
//   everything there but enemies, who hide them where they stand in front (they mark their pixels in the stencil;
//   WaitASecond/Lettering In View for the number);
// - a close dodge: white like the rings, it comes with the bullet: small at the far end of the trail, it rushes
//   along it to the point by the player, growing as the bullet did, and lands with a slam and a ring bursting out;
//   it stays where it struck, then flies into the score;
// - an early tap: the dry fire's biggest spark, hot yellow, flung up out of the spark on the slide, falling and
//   burning out; the loss leaves the score at once.
// The score counts points only as they arrive (PointsInFlight), and GameHud kicks it then. Awards carry no plus
// sign, the multiplier is already in them (ScoreKeeper.Scored, ScoreKeeper.PointsLost). Everything moves in real
// time and stays inside the safe area.
[DisallowMultipleComponent]
public sealed class ScorePopups : MonoBehaviour
{
    private sealed class Award
    {
        public TMP_Text Text;
        public LetterMotion Motion;
        public bool Kill;
        // The area it lives in and the camera that draws it (none for the HUD).
        public RectTransform Area;
        public Camera Drawer;
        public int Points;
        public float Size;
        // The source point: the wound a kill's number comes out of, the trail point a close dodge's lands on.
        public Vector3 World;
        // A kill's number is knocked out of the wound as it was on screen at the hit, along Flight.
        public Vector2 Start;
        public Vector2 Flight;
        // A close dodge rushes from From to World.
        public Vector3 From;
        public float Born;
        public Vector2 Pinned;
        public bool Landed;
        public bool Flying;
        public Vector2 FlyFrom;
        public float FlyScale;
        public float FlyStart;
        public bool Done = true;
    }

    private sealed class Drop
    {
        public RectTransform Rect;
        public Vector2 Position;
        public Vector2 Velocity;
        public float Born;
        public float Life;
        public float Width;
    }

    private sealed class Burst
    {
        public InkRing Ring;
        public float Born;
        public float Size;
    }

    private sealed class Spark
    {
        public TMP_Text Text;
        public LetterMotion Motion;
        public Vector2 Start;
        public float Born;
    }

    private static readonly NumberFormatInfo Spaced = new NumberFormatInfo { NumberGroupSeparator = " ", NumberGroupSizes = new[] { 3 } };
    // The enemies' blood.
    private static readonly Color Blood = new Color(0.89f, 0.09f, 0.04f);
    // Hot metal: near white at the top, orange at the bottom.
    private static readonly VertexGradient Hot = new VertexGradient(
        new Color(1f, 0.96f, 0.6f), new Color(1f, 0.96f, 0.6f), new Color(1f, 0.6f, 0.08f), new Color(1f, 0.6f, 0.08f));

    // A kill's number is this big for an enemy this far away, a little bigger nearer and smaller farther, within
    // these shares.
    private const float KillSize = 72f;
    private const float KillSizeDistance = 20f;
    private const float KillSizeLeast = 0.85f;
    private const float KillSizeMost = 1.2f;
    private const float CloseSize = 56f;
    private const float KillTilt = -4f;
    private const float CloseTilt = 4f;

    // A kill swells in the wound: from this share of its size past full size, then settles.
    private const float KillBirthScale = 0.3f;
    private const float KillSwellScale = 1.25f;
    private const float KillSwellSeconds = 0.1f;
    private const float KillSettleSeconds = 0.1f;
    // It is knocked out along the shot this many of its em, most of the way at once and then braking: the distance
    // left shrinks by e every this many seconds.
    private const float KillSplashEm = 2.5f;
    private const float KillSplashBrake = 0.1f;
    // It holds till then and flies into the score.
    private const float KillFliesAt = 0.75f;
    // Where the shot comes from when the muzzle is unknown: the pistol's place, bottom right.
    private static readonly Vector2 PistolOnScreen = new Vector2(0.78f, 0.12f);
    // A muzzle older than this many game seconds was not this kill's shot.
    private const float ShotLongest = 3f;

    // The spurt of blood with a kill: drops thrown out of the wound along the shot, falling and thinning away.
    // Canvas units and seconds, for a number of KillSize; bigger and faster with a bigger number.
    private const int DropCount = 9;
    private const float DropSpread = 24f;
    private static readonly Vector2 DropSpeed = new Vector2(700f, 1600f);
    private const float DropGravity = 2200f;
    private static readonly Vector2 DropLife = new Vector2(0.3f, 0.55f);
    private static readonly Vector2 DropWidth = new Vector2(8f, 15f);
    // A drop is drawn longer the faster it flies.
    private const float DropStretch = 0.03f;

    // A close dodge comes along the bullet's trail from this far back, this fast, growing with the nearness, from
    // no less than this share of its size.
    private const float CloseRushMetres = 6f;
    private const float CloseRushSeconds = 0.15f;
    private const float CloseSmallest = 0.2f;
    // It lands with a slam: from this size and an extra tilt, with a jolt of three hard steps in shares of its size.
    private const float CloseSlamScale = 1.35f;
    private const float CloseSlamTilt = 10f;
    private const float CloseSlamSeconds = 0.1f;
    private const float CloseJoltSeconds = 0.12f;
    private static readonly Vector2[] CloseJolt = { new Vector2(-0.12f, -0.08f), new Vector2(0.08f, 0.05f), Vector2.zero };
    // The ring bursting out of it, in shares of its size: radius from and to, line width; the line thins away.
    private const float BurstFrom = 0.5f;
    private const float BurstTo = 2.4f;
    private const float BurstWidth = 0.22f;
    private const float BurstInk = 3f;
    private const float BurstSeconds = 0.25f;
    // A close dodge leaves for the score after this long; the flight takes this long, speeding up, and the number
    // arrives the size of the score's digits.
    private const float CloseFliesAt = 0.75f;
    private const float FlySeconds = 0.32f;
    private const float ScoreSize = 64f;
    private const float ArrivalShare = 0.8f;

    private const float SparkSize = 80f;
    // The spark's flight in canvas units per second: flung up and a little to the left, then falling.
    private static readonly Vector2 SparkVelocity = new Vector2(-260f, 980f);
    private const float SparkGravity = 2600f;
    private const float SparkTilt = 8f;
    private const float SparkSpin = 30f;
    // It burns out: shrinking to this share over its life, hatching away at the end.
    private const float SparkLife = 0.75f;
    private const float SparkEndScale = 0.45f;
    private const float SparkHatchAt = 0.45f;
    private const float HatchSeconds = 0.3f;
    // The dry spark never sits lower than this share of the screen height (the shot's own clamp).
    private const float SparkLowest = 0.05f;

    // Kill numbers behind enemies and over everything; the drops behind enemies.
    private static Material behindEnemies;
    private static Material overAll;
    private static Material dropsBehindEnemies;

    private readonly List<Award> awards = new List<Award>();
    private readonly List<Drop> drops = new List<Drop>();
    private readonly List<Burst> bursts = new List<Burst>();
    private readonly List<Spark> sparks = new List<Spark>();
    private readonly System.Random random = new System.Random();
    private RectTransform area;
    private RectTransform viewArea;
    private RectTransform backLayer;
    private RectTransform bloodLayer;
    private Func<Vector2> scoreOnScreen;
    private bool shotKnown;
    private Vector2 shotFromScreen;
    private float shotAt;

    // Points shown on the way but not yet arrived; the score shows ScoreKeeper.Score less these.
    public int PointsInFlight { get; private set; }

    // Close dodges and sparks live inside the HUD's safe area, kills inside the camera-drawn canvas's (viewArea);
    // scoreOnScreen gives where the numbers land, in screen pixels.
    public static ScorePopups Create(RectTransform safeArea, RectTransform viewArea, Func<Vector2> scoreOnScreen)
    {
        var host = new GameObject("Score Popups", typeof(RectTransform));
        var rect = (RectTransform)host.transform;
        rect.SetParent(safeArea, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var popups = host.AddComponent<ScorePopups>();
        popups.area = safeArea;
        popups.viewArea = viewArea;
        popups.scoreOnScreen = scoreOnScreen;
        // First children, so the rings and the blood stay behind the numbers.
        popups.backLayer = (RectTransform)new GameObject("Rings", typeof(RectTransform)).transform;
        popups.backLayer.SetParent(rect, false);
        popups.bloodLayer = (RectTransform)new GameObject("Blood", typeof(RectTransform)).transform;
        popups.bloodLayer.SetParent(viewArea != null ? viewArea : rect, false);
        popups.bloodLayer.SetAsFirstSibling();
        return popups;
    }

    // Gone at once, for the death screen; points on the way count at once.
    public void CutAll()
    {
        foreach (var award in awards)
        {
            award.Motion.Cut();
            award.Done = true;
        }
        PointsInFlight = 0;
        foreach (var drop in drops) drop.Rect.gameObject.SetActive(false);
        foreach (var burst in bursts) burst.Ring.gameObject.SetActive(false);
        foreach (var spark in sparks) spark.Motion.Cut();
    }

    private void OnEnable()
    {
        ScoreKeeper.Scored += Scored;
        ScoreKeeper.PointsLost += PointsLost;
        CounterShot.Fired += Fired;
    }

    private void OnDisable()
    {
        ScoreKeeper.Scored -= Scored;
        ScoreKeeper.PointsLost -= PointsLost;
        CounterShot.Fired -= Fired;
    }

    // Where and when the counter-shot left, as the player saw it: the bullet's way across the screen starts here.
    private void Fired(Vector3 muzzle)
    {
        var view = Camera.main;
        if (view == null) return;
        Vector3 screen = view.WorldToScreenPoint(muzzle);
        shotKnown = screen.z > 0f;
        shotFromScreen = screen;
        shotAt = Time.time;
    }

    private void Scored(ScoreKeeper.Kind kind, int points, Vector3 world)
    {
        var view = Camera.main;
        bool kill = kind == ScoreKeeper.Kind.Kill;
        float size = CloseSize;
        if (kill)
        {
            float distance = view != null ? Vector3.Distance(view.transform.position, world) : KillSizeDistance;
            size = KillSize * Mathf.Clamp(KillSizeDistance / Mathf.Max(0.1f, distance), KillSizeLeast, KillSizeMost);
        }
        var award = Take(kill, size);
        award.Points = points;
        award.World = world;
        award.Born = Time.unscaledTime;
        award.Landed = false;
        award.Flying = false;
        award.Done = false;
        award.Pinned = Vector2.zero;
        PointsInFlight += points;

        if (kill) KnockOut(award, view);
        else award.From = TrailBehind(world, view != null ? view.transform.position : world - Vector3.forward);

        award.Text.color = kill ? Blood : Color.white;
        award.Motion.Tilt = kill ? KillTilt : CloseTilt;
        award.Motion.Show(points.ToString("#,0", Spaced));
        Move(award, Time.unscaledTime, view);
        if (kill) Spurt(award);
    }

    // Where the number is knocked out from and which way: the wound as it is on screen at the hit, and the way the
    // bullet crossed the screen from the muzzle to it.
    private void KnockOut(Award award, Camera view)
    {
        award.Flight = new Vector2(-0.6f, 0.8f);
        award.Start = Vector2.zero;
        if (view == null) return;
        Vector3 hit = view.WorldToScreenPoint(award.World);
        if (hit.z <= 0f) return;
        award.Start = ToArea(award, hit);
        bool known = shotKnown && Time.time - shotAt < ShotLongest;
        Vector2 from = known ? shotFromScreen
            : new Vector2(PistolOnScreen.x * Screen.width, PistolOnScreen.y * Screen.height);
        Vector2 way = award.Start - ToArea(award, from);
        if (way.sqrMagnitude > 1f) award.Flight = way.normalized;
    }

    // Where the bullet that passed came from: back along its trail, or straight away from the eye if no ring of it
    // is left there.
    private static Vector3 TrailBehind(Vector3 point, Vector3 eye)
    {
        Vector3 away = (point - eye).normalized;
        if (ShotEffects.TryFindRing(point, out int ring, 1.5f)
            && ShotEffects.TryGetRing(ring, out _, out Vector3 axis, out _, out _) && axis.sqrMagnitude > 1e-6f)
        {
            axis.Normalize();
            // Whichever way along the trail leads away from the eye.
            away = Vector3.Dot(axis, point - eye) >= 0f ? axis : -axis;
        }
        return point + away * CloseRushMetres;
    }

    private void PointsLost(int points)
    {
        var view = Camera.main;
        if (view == null) return;
        Vector3 spark = view.WorldToViewportPoint(PlayerGun.DrySparkPoint);
        spark.y = Mathf.Max(spark.y, SparkLowest);
        Vector2 screen = new Vector2(spark.x * Screen.width, spark.y * Screen.height);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screen, null, out Vector2 local);

        var popup = TakeSpark();
        popup.Start = local - area.rect.center;
        popup.Born = Time.unscaledTime;
        popup.Motion.Pop("−" + points.ToString("#,0", Spaced));
        popup.Motion.HatchOut(HatchSeconds, SparkHatchAt);
        Fly(popup, 0f);
    }

    private void LateUpdate()
    {
        float now = Time.unscaledTime;
        var view = Camera.main;
        foreach (var award in awards)
            if (!award.Done) Move(award, now, view);
        foreach (var drop in drops)
            if (drop.Rect.gameObject.activeSelf) Fall(drop, now);
        foreach (var burst in bursts)
            if (burst.Ring.gameObject.activeSelf) Spread(burst, now);
        foreach (var spark in sparks)
            if (spark.Motion.Visible) Fly(spark, now - spark.Born);
    }

    private void Move(Award award, float now, Camera view)
    {
        if (award.Flying) FlyToScore(award, now);
        else if (award.Kill) Splash(award, now);
        else Strike(award, now, view);
    }

    // A kill's number: it swells in the wound, is knocked out along the shot and brakes, holds, then leaves.
    private void Splash(Award award, float now)
    {
        float age = now - award.Born;
        var rect = award.Text.rectTransform;
        // On top of what LetterMotion has applied this frame.
        float entrance = rect.localScale.x;
        float scale = age < KillSwellSeconds
            ? Mathf.Lerp(KillBirthScale, KillSwellScale, EaseOut(age / KillSwellSeconds))
            : Mathf.Lerp(KillSwellScale, 1f, EaseOut((age - KillSwellSeconds) / KillSettleSeconds));
        float knocked = 1f - Mathf.Exp(-age / KillSplashBrake);
        Vector2 at = Inside(award, award.Start + award.Flight * (KillSplashEm * award.Size * knocked), scale);
        award.Motion.RestPosition = at;
        rect.localScale = new Vector3(entrance * scale, entrance * scale, 1f);
        if (age < KillFliesAt) return;
        Leave(award, at, scale, now);
        // On the way to the score nothing in the street hides it.
        if (overAll != null && award.Area == viewArea) award.Text.fontSharedMaterial = overAll;
    }

    private static void Leave(Award award, Vector2 at, float scale, float now)
    {
        award.Flying = true;
        award.FlyFrom = at;
        award.FlyScale = scale;
        award.FlyStart = now;
    }

    // Into the score, speeding up, down to the size of its digits.
    private void FlyToScore(Award award, float now)
    {
        var rect = award.Text.rectTransform;
        float entrance = rect.localScale.x;
        float t = Mathf.Clamp01((now - award.FlyStart) / FlySeconds);
        Vector2 to = scoreOnScreen != null ? ToArea(award, scoreOnScreen()) : award.FlyFrom;
        award.Motion.RestPosition = Vector2.Lerp(award.FlyFrom, to, t * t);
        float size = Mathf.Lerp(award.FlyScale, ScoreSize / award.Size * ArrivalShare, t);
        rect.localScale = new Vector3(entrance * size, entrance * size, 1f);
        if (t >= 1f) Arrive(award);
    }

    // A close dodge's number: along the trail, the slam, a moment where it struck, then into the score.
    private void Strike(Award award, float now, Camera view)
    {
        float age = now - award.Born;
        var rect = award.Text.rectTransform;
        // On top of what LetterMotion has applied this frame.
        float entrance = rect.localScale.x;
        {
            Vector3 world = Vector3.Lerp(award.From, award.World, Mathf.Clamp01(age / CloseRushSeconds));
            float scale = 1f;
            Vector2 offset = Vector2.zero;
            float slam = age - CloseRushSeconds;
            if (slam >= 0f)
            {
                float settle = EaseOut(slam / CloseSlamSeconds);
                scale = Mathf.Lerp(CloseSlamScale, 1f, settle);
                award.Motion.Tilt = CloseTilt + Mathf.Lerp(CloseSlamTilt, 0f, settle);
                if (slam < CloseJoltSeconds)
                    offset = CloseJolt[Mathf.Min(CloseJolt.Length - 1, Mathf.FloorToInt(slam / CloseJoltSeconds * CloseJolt.Length))]
                        * award.Size;
            }

            // A landed close dodge stays where it struck: its point is by the player, and the camera running past it
            // would drag the number off to the edge.
            if (view != null && !award.Landed)
            {
                Vector3 screen = view.WorldToScreenPoint(world);
                if (screen.z > 0f)
                {
                    award.Pinned = ToArea(award, screen);
                    // It grows as it nears, the way the bullet did.
                    Vector3 source = view.WorldToScreenPoint(award.World);
                    if (source.z > 0f) scale *= Mathf.Clamp(source.z / screen.z, CloseSmallest, 1f);
                }
            }

            Vector2 at = Inside(award, award.Pinned + offset, scale);
            if (!award.Landed && age >= CloseRushSeconds)
            {
                award.Landed = true;
                Ring(at, award.Size);
            }
            award.Motion.RestPosition = at;
            rect.localScale = new Vector3(entrance * scale, entrance * scale, 1f);
            if (age >= CloseFliesAt) Leave(award, at, scale, now);
        }
    }

    // Red drops thrown out of the wound along the shot, bigger and faster with a bigger number.
    private void Spurt(Award award)
    {
        float now = Time.unscaledTime;
        float size = award.Size / KillSize;
        for (int i = 0; i < DropCount; i++)
        {
            var drop = TakeDrop();
            float turn = Range(-DropSpread, DropSpread) * Mathf.Deg2Rad;
            Vector2 way = award.Flight;
            Vector2 heading = new Vector2(way.x * Mathf.Cos(turn) - way.y * Mathf.Sin(turn), way.x * Mathf.Sin(turn) + way.y * Mathf.Cos(turn));
            drop.Position = award.Start;
            drop.Velocity = heading * (Range(DropSpeed.x, DropSpeed.y) * size);
            drop.Born = now;
            drop.Life = Range(DropLife.x, DropLife.y);
            drop.Width = Range(DropWidth.x, DropWidth.y) * size;
            drop.Rect.gameObject.SetActive(true);
            Fall(drop, now);
        }
    }

    private static void Fall(Drop drop, float now)
    {
        float age = now - drop.Born;
        if (age >= drop.Life)
        {
            drop.Rect.gameObject.SetActive(false);
            return;
        }
        Vector2 velocity = drop.Velocity + Vector2.down * (DropGravity * age);
        Vector2 at = drop.Position + drop.Velocity * age + 0.5f * DropGravity * age * age * Vector2.down;
        float left = 1f - age / drop.Life;
        float width = drop.Width * left;
        drop.Rect.anchoredPosition = at;
        drop.Rect.sizeDelta = new Vector2(width + velocity.magnitude * DropStretch * left, width);
        drop.Rect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(velocity.y, velocity.x) * Mathf.Rad2Deg);
    }

    // A drop from the pool, or a new one; on the camera-drawn canvas it hides behind enemies like the number.
    private Drop TakeDrop()
    {
        foreach (var candidate in drops)
            if (!candidate.Rect.gameObject.activeSelf) return candidate;
        var host = new GameObject("Blood Drop", typeof(RectTransform), typeof(UnityEngine.UI.Image));
        var rect = (RectTransform)host.transform;
        rect.SetParent(bloodLayer, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        var image = host.GetComponent<UnityEngine.UI.Image>();
        image.color = Blood;
        image.raycastTarget = false;
        if (bloodLayer.parent == viewArea)
        {
            if (dropsBehindEnemies == null)
            {
                dropsBehindEnemies = new Material(Canvas.GetDefaultCanvasMaterial());
                dropsBehindEnemies.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.NotEqual);
                dropsBehindEnemies.SetFloat("_Stencil", 64f);
                dropsBehindEnemies.SetFloat("_StencilReadMask", 64f);
                dropsBehindEnemies.SetFloat("_StencilWriteMask", 0f);
                dropsBehindEnemies.SetFloat("_StencilOp", 0f);
            }
            image.material = dropsBehindEnemies;
        }
        var drop = new Drop { Rect = rect };
        host.SetActive(false);
        drops.Add(drop);
        return drop;
    }

    // In the score: gone, and its points count.
    private void Arrive(Award award)
    {
        award.Motion.Cut();
        award.Done = true;
        PointsInFlight = Mathf.Max(0, PointsInFlight - award.Points);
    }

    // A screen point in the award's own area, from the area's centre.
    private static Vector2 ToArea(Award award, Vector2 screen)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(award.Area, screen, award.Drawer, out Vector2 local);
        return local - award.Area.rect.center;
    }

    // Kept whole inside the safe area at this scale.
    private static Vector2 Inside(Award award, Vector2 at, float scale)
    {
        Rect bounds = award.Area.rect;
        Vector2 half = award.Text.rectTransform.sizeDelta * (0.5f * scale);
        at.x = Mathf.Clamp(at.x, bounds.xMin - bounds.center.x + half.x, bounds.xMax - bounds.center.x - half.x);
        at.y = Mathf.Clamp(at.y, bounds.yMin - bounds.center.y + half.y, bounds.yMax - bounds.center.y - half.y);
        return at;
    }

    // A ring bursting out of a landing number.
    private void Ring(Vector2 at, float size)
    {
        Burst burst = null;
        foreach (var candidate in bursts)
            if (!candidate.Ring.gameObject.activeSelf) { burst = candidate; break; }
        if (burst == null)
        {
            var host = new GameObject("Ring Burst", typeof(RectTransform), typeof(CanvasRenderer), typeof(InkRing));
            var rect = (RectTransform)host.transform;
            rect.SetParent(backLayer, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = Vector2.zero;
            var ring = host.GetComponent<InkRing>();
            ring.color = Color.white;
            ring.raycastTarget = false;
            burst = new Burst { Ring = ring };
            bursts.Add(burst);
        }
        burst.Born = Time.unscaledTime;
        burst.Size = size;
        ((RectTransform)burst.Ring.transform).anchoredPosition = at;
        burst.Ring.gameObject.SetActive(true);
        Spread(burst, burst.Born);
    }

    private static void Spread(Burst burst, float now)
    {
        float t = (now - burst.Born) / BurstSeconds;
        if (t >= 1f)
        {
            burst.Ring.gameObject.SetActive(false);
            return;
        }
        float left = 1f - t;
        burst.Ring.Set(burst.Size * Mathf.Lerp(BurstFrom, BurstTo, EaseOut(t)), burst.Size * BurstWidth * left, BurstInk * left);
    }

    // Along its arc, turning and burning down, kept whole inside the safe area.
    private void Fly(Spark spark, float age)
    {
        Vector2 at = spark.Start + SparkVelocity * age + 0.5f * SparkGravity * age * age * Vector2.down;
        Rect bounds = area.rect;
        Vector2 half = spark.Text.rectTransform.sizeDelta * 0.5f;
        at.x = Mathf.Clamp(at.x, bounds.xMin - bounds.center.x + half.x, bounds.xMax - bounds.center.x - half.x);
        at.y = Mathf.Clamp(at.y, bounds.yMin - bounds.center.y + half.y, bounds.yMax - bounds.center.y - half.y);
        spark.Motion.RestPosition = at;
        spark.Motion.Tilt = SparkTilt + SparkSpin * age;
        // On top of the pop LetterMotion has just applied this frame.
        float burn = Mathf.Lerp(1f, SparkEndScale, Mathf.Clamp01(age / SparkLife));
        var rect = spark.Text.rectTransform;
        rect.localScale = new Vector3(rect.localScale.x * burn, rect.localScale.y * burn, 1f);
    }

    // A finished award of the kind from the pool, or a new one. Kills go on the camera-drawn canvas when it and its
    // materials are there, and on the HUD otherwise.
    private Award Take(bool kill, float size)
    {
        Award award = null;
        foreach (var candidate in awards)
            if (candidate.Done && candidate.Kill == kill) { award = candidate; break; }
        if (award == null)
        {
            if (kill && behindEnemies == null)
            {
                behindEnemies = Lettering.CreateViewMaterial(true);
                overAll = Lettering.CreateViewMaterial(false);
            }
            bool inView = kill && viewArea != null && behindEnemies != null && overAll != null;
            var parent = inView ? viewArea : (RectTransform)transform;
            var text = Lettering.CreateText(parent, kill ? "Kill Number" : "Close Number", Lettering.Voice.Scream, size);
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            text.alignment = TextAlignmentOptions.Center;
            award = new Award
            {
                Text = text,
                Motion = text.gameObject.AddComponent<LetterMotion>(),
                Kill = kill,
                Area = inView ? viewArea : area,
            };
            awards.Add(award);
        }
        if (award.Area == viewArea)
        {
            award.Text.fontSharedMaterial = behindEnemies;
            var canvas = viewArea.GetComponentInParent<Canvas>();
            award.Drawer = canvas != null ? canvas.rootCanvas.worldCamera : null;
        }
        award.Size = size;
        award.Text.fontSize = size;
        award.Text.rectTransform.sizeDelta = award.Text.GetPreferredValues("0 000");
        return award;
    }

    // A free spark from the pool, or a new one.
    private Spark TakeSpark()
    {
        foreach (var candidate in sparks)
            if (!candidate.Motion.Visible) return candidate;
        var text = Lettering.CreateText(transform, "Spark Number", Lettering.Voice.Scream, SparkSize);
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        text.alignment = TextAlignmentOptions.Center;
        text.enableVertexGradient = true;
        text.colorGradient = Hot;
        text.rectTransform.sizeDelta = text.GetPreferredValues("−0 000");
        var spark = new Spark { Text = text, Motion = text.gameObject.AddComponent<LetterMotion>() };
        sparks.Add(spark);
        return spark;
    }

    private float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

    private static float EaseOut(float t)
    {
        t = Mathf.Clamp01(t);
        return 1f - (1f - t) * (1f - t);
    }
}
