using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Points as they are earned, each on the screen where it comes from, then into the score. Numbers placed in the
// street itself read badly (far away, on walls seen at a slant, behind the body), so they live on the HUD again,
// with motion that ties them to their source (the user's choice, 2026-11-28):
// - a kill: red, born small in the wound at the counter-shot's hit and bursting out along the shot with a spurt of
//   red drops, growing to full size as it goes; it slows, hangs a moment and flies into the score;
// - a close dodge: white like the rings, stamped where the bullet's trail passed; it hangs a moment and flies into
//   the score;
// - an early tap: the dry fire's biggest spark, hot yellow, flung up out of the spark on the slide, falling and
//   burning out; the loss leaves the score at once.
// While a number hangs it stays pinned to its point in the world as the camera runs on. The score counts points
// only as they arrive (PointsInFlight), and GameHud kicks it then. Awards carry no plus sign, the multiplier is
// already in them (ScoreKeeper.Scored, ScoreKeeper.PointsLost). Everything in real time, inside the safe area.
[DisallowMultipleComponent]
public sealed class ScorePopups : MonoBehaviour
{
    private sealed class Award
    {
        public TMP_Text Text;
        public LetterMotion Motion;
        public bool Kill;
        public int Points;
        public float Size;
        public Vector3 World;
        public Vector2 Flight;
        public float Born;
        public Vector2 Pinned;
        public bool Flying;
        public Vector2 FlyFrom;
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

    private const float KillSize = 64f;
    private const float CloseSize = 56f;
    private const float KillTilt = -4f;
    private const float CloseTilt = 4f;
    // A kill bursts out of the wound: from this share of its size past full size, then settles.
    private const float KillBirthScale = 0.2f;
    private const float KillBurstScale = 1.15f;
    private const float KillBurstSeconds = 0.16f;
    private const float KillSettleSeconds = 0.1f;
    // It travels this many of its em along the shot on screen, slowing all the way.
    private const float KillTravelEm = 2.2f;
    private const float KillGlideSeconds = 0.6f;
    // How long a number hangs before it flies into the score, and the flight, speeding up; it arrives the size of
    // the score's digits.
    private const float KillFliesAt = 0.75f;
    private const float CloseFliesAt = 0.6f;
    private const float FlySeconds = 0.32f;
    private const float ScoreSize = 64f;
    // Where the shot comes from when the muzzle is unknown: the pistol's place, bottom right.
    private static readonly Vector2 PistolOnScreen = new Vector2(0.78f, 0.12f);

    // The spurt of blood with a kill: drops thrown along the shot, falling and shrinking away. Canvas units.
    private const int DropCount = 8;
    private const float DropSpread = 22f;
    private static readonly Vector2 DropSpeed = new Vector2(700f, 1500f);
    private const float DropGravity = 2200f;
    private static readonly Vector2 DropLife = new Vector2(0.3f, 0.55f);
    private static readonly Vector2 DropWidth = new Vector2(7f, 13f);
    // A drop is drawn longer the faster it flies.
    private const float DropStretch = 0.03f;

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

    private readonly List<Award> awards = new List<Award>();
    private readonly List<Drop> drops = new List<Drop>();
    private readonly List<Spark> sparks = new List<Spark>();
    private RectTransform area;
    private RectTransform dropLayer;
    private Func<Vector2> scoreAt;
    private Vector3 lastMuzzle;
    private bool muzzleKnown;
    private readonly System.Random random = new System.Random();

    // Points shown on the way but not yet arrived; the score shows ScoreKeeper.Score less these.
    public int PointsInFlight { get; private set; }

    // The numbers live inside the safe area; scoreAt gives where they land, from the safe area's centre.
    public static ScorePopups Create(RectTransform safeArea, Func<Vector2> scoreAt)
    {
        var host = new GameObject("Score Popups", typeof(RectTransform));
        var rect = (RectTransform)host.transform;
        rect.SetParent(safeArea, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var popups = host.AddComponent<ScorePopups>();
        popups.area = safeArea;
        popups.scoreAt = scoreAt;
        // First child, so the blood stays behind the numbers.
        popups.dropLayer = (RectTransform)new GameObject("Drops", typeof(RectTransform)).transform;
        popups.dropLayer.SetParent(rect, false);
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

    private void Fired(Vector3 muzzle)
    {
        lastMuzzle = muzzle;
        muzzleKnown = true;
    }

    private void Scored(ScoreKeeper.Kind kind, int points, Vector3 world)
    {
        var view = Camera.main;
        bool kill = kind == ScoreKeeper.Kind.Kill;
        var award = Take(kill ? KillSize : CloseSize);
        award.Kill = kill;
        award.Points = points;
        award.World = world;
        award.Born = Time.unscaledTime;
        award.Flying = false;
        award.Done = false;
        award.Flight = kill && view != null ? ShotOnScreen(view, world) : Vector2.zero;
        award.Pinned = Vector2.zero;
        if (view != null) Pin(award, view);
        PointsInFlight += points;

        string number = points.ToString("#,0", Spaced);
        award.Text.color = kill ? Blood : Color.white;
        award.Motion.Tilt = kill ? KillTilt : CloseTilt;
        if (kill)
        {
            award.Motion.Show(number);
            Spurt(award.Pinned, award.Flight);
        }
        else
        {
            award.Motion.Stamp(number);
        }
        Move(award, Time.unscaledTime);
    }

    // The counter-shot's way across the screen, from the muzzle through the hit point.
    private Vector2 ShotOnScreen(Camera view, Vector3 hit)
    {
        Vector3 to = view.WorldToScreenPoint(hit);
        Vector3 from = muzzleKnown ? view.WorldToScreenPoint(lastMuzzle)
            : new Vector3(PistolOnScreen.x * Screen.width, PistolOnScreen.y * Screen.height, 1f);
        Vector2 way = (Vector2)(to - from);
        return from.z > 0f && to.z > 0f && way.sqrMagnitude > 1f ? way.normalized : new Vector2(-0.6f, 0.8f);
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
        {
            if (award.Done) continue;
            if (!award.Flying && view != null) Pin(award, view);
            Move(award, now);
        }
        foreach (var drop in drops)
            if (drop.Rect.gameObject.activeSelf) Fall(drop, now);
        foreach (var spark in sparks)
            if (spark.Motion.Visible) Fly(spark, now - spark.Born);
    }

    // Where the award's point in the world is on screen now; behind the camera it keeps its last place.
    private void Pin(Award award, Camera view)
    {
        Vector3 screen = view.WorldToScreenPoint(award.World);
        if (screen.z <= 0f) return;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screen, null, out Vector2 local);
        award.Pinned = local - area.rect.center;
    }

    // Burst, hang and the flight into the score.
    private void Move(Award award, float now)
    {
        float age = now - award.Born;
        var rect = award.Text.rectTransform;
        // On top of the entrance LetterMotion has applied this frame (a stamp for a close dodge).
        float entrance = rect.localScale.x;
        if (!award.Flying)
        {
            float scale = 1f;
            Vector2 at = award.Pinned;
            if (award.Kill)
            {
                scale = age < KillBurstSeconds
                    ? Mathf.Lerp(KillBirthScale, KillBurstScale, EaseOut(age / KillBurstSeconds))
                    : Mathf.Lerp(KillBurstScale, 1f, (age - KillBurstSeconds) / KillSettleSeconds);
                float glide = Mathf.Clamp01(age / KillGlideSeconds);
                at += award.Flight * (KillTravelEm * award.Size * (1f - (1f - glide) * (1f - glide) * (1f - glide)));
            }
            at = Inside(award, at, scale);
            award.Motion.RestPosition = at;
            rect.localScale = new Vector3(entrance * scale, entrance * scale, 1f);
            if (age >= (award.Kill ? KillFliesAt : CloseFliesAt))
            {
                award.Flying = true;
                award.FlyFrom = at;
                award.FlyStart = now;
            }
            return;
        }

        float t = Mathf.Clamp01((now - award.FlyStart) / FlySeconds);
        Vector2 to = scoreAt != null ? scoreAt() : award.FlyFrom;
        award.Motion.RestPosition = Vector2.Lerp(award.FlyFrom, to, t * t);
        float shrink = Mathf.Lerp(1f, ScoreSize / award.Size * 0.8f, t);
        rect.localScale = new Vector3(entrance * shrink, entrance * shrink, 1f);
        if (t >= 1f)
        {
            award.Motion.Cut();
            award.Done = true;
            PointsInFlight = Mathf.Max(0, PointsInFlight - award.Points);
        }
    }

    // Kept whole inside the safe area at this scale.
    private Vector2 Inside(Award award, Vector2 at, float scale)
    {
        Rect bounds = area.rect;
        Vector2 half = award.Text.rectTransform.sizeDelta * (0.5f * scale);
        at.x = Mathf.Clamp(at.x, bounds.xMin - bounds.center.x + half.x, bounds.xMax - bounds.center.x - half.x);
        at.y = Mathf.Clamp(at.y, bounds.yMin - bounds.center.y + half.y, bounds.yMax - bounds.center.y - half.y);
        return at;
    }

    // Red drops thrown out of the wound along the shot.
    private void Spurt(Vector2 wound, Vector2 way)
    {
        if (way.sqrMagnitude < 1e-4f) way = Vector2.up;
        float now = Time.unscaledTime;
        for (int i = 0; i < DropCount; i++)
        {
            var drop = TakeDrop();
            float turn = Range(-DropSpread, DropSpread) * Mathf.Deg2Rad;
            Vector2 heading = new Vector2(way.x * Mathf.Cos(turn) - way.y * Mathf.Sin(turn), way.x * Mathf.Sin(turn) + way.y * Mathf.Cos(turn));
            drop.Position = wound;
            drop.Velocity = heading * Range(DropSpeed.x, DropSpeed.y);
            drop.Born = now;
            drop.Life = Range(DropLife.x, DropLife.y);
            drop.Width = Range(DropWidth.x, DropWidth.y);
            drop.Rect.gameObject.SetActive(true);
            Fall(drop, now);
        }
    }

    private void Fall(Drop drop, float now)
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

    // A finished award from the pool, or a new one.
    private Award Take(float size)
    {
        Award award = null;
        foreach (var candidate in awards)
            if (candidate.Done) { award = candidate; break; }
        if (award == null)
        {
            var text = Lettering.CreateText(transform, "Award Number", Lettering.Voice.Scream, size);
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            text.alignment = TextAlignmentOptions.Center;
            award = new Award { Text = text, Motion = text.gameObject.AddComponent<LetterMotion>() };
            awards.Add(award);
        }
        award.Size = size;
        award.Text.fontSize = size;
        award.Text.rectTransform.sizeDelta = award.Text.GetPreferredValues("0 000");
        return award;
    }

    private Drop TakeDrop()
    {
        foreach (var candidate in drops)
            if (!candidate.Rect.gameObject.activeSelf) return candidate;
        var host = new GameObject("Blood Drop", typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)host.transform;
        rect.SetParent(dropLayer, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        var image = host.GetComponent<Image>();
        image.color = Blood;
        image.raycastTarget = false;
        var drop = new Drop { Rect = rect };
        host.SetActive(false);
        drops.Add(drop);
        return drop;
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
