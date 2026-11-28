using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;

// Points as they are earned, shown in the world rather than flying to the score: the colour says what they are for.
// - A kill: red like blood, out of the enemy's hit point. It flies on with the spray the way the counter-shot went,
//   slows down and leaves by hatching.
// - A close dodge: yellow like the bullet and CLOSE ONE, among the rings the bullet left before the eyes. It stays
//   by them for about a second of real time (slow motion keeps the rings up much longer) and hatches away.
// - An early tap while the pistol comes up: white "−50" just above the pistol, bottom right, at the dry click.
//   Several taps stack upwards, each its own number.
// The numbers are typewriter lettering on the HUD canvas, pinned each frame to their point in the world (a 3D text
// could not use the lettering shader, which draws only on a Screen Space Overlay canvas). They stay inside the safe
// area, move in real time and come with the multiplier already in them, from ScoreKeeper.Scored.
[DisallowMultipleComponent]
public sealed class ScorePopups : MonoBehaviour
{
    private sealed class Popup
    {
        public TMP_Text Text;
        public LetterMotion Motion;
        // Pinned to a point in the world, or held at a share of the screen.
        public bool OnScreen;
        public Vector2 ScreenShare;
        public Vector3 World;
        public Vector2 Flight;
        public float Born;
        public float TravelSeconds;
        public float Travel;
    }

    private static readonly Color Blood = new Color(0.95f, 0.1f, 0.08f);
    private static readonly Color Yellow = new Color(1f, 0.86f, 0.1f);
    private static readonly NumberFormatInfo Spaced = new NumberFormatInfo { NumberGroupSeparator = " ", NumberGroupSizes = new[] { 3 } };

    private const float KillSize = 64f;
    private const float CloseSize = 56f;
    private const float LostSize = 56f;
    // A kill's number flies this many of its em along the shot on screen, easing out, then holds and hatches away.
    private const float KillTravelEm = 1.6f;
    private const float KillTravelSeconds = 0.4f;
    private const float KillHatchAt = 0.8f;
    private const float CloseHatchAt = 1f;
    private const float LostHatchAt = 0.6f;
    private const float HatchSeconds = 0.3f;
    // Where the shot comes from when the muzzle is unknown: the pistol's place, bottom right.
    private static readonly Vector2 PistolOnScreen = new Vector2(0.78f, 0.12f);
    // Lost points stand just above the raised pistol, as shares of the screen; each further tap one line higher.
    private static readonly Vector2 AbovePistol = new Vector2(0.74f, 0.27f);
    private const float LostLine = LostSize * 1.1f;

    private readonly List<Popup> popups = new List<Popup>();
    private RectTransform area;
    private Vector3 lastMuzzle;
    private bool muzzleKnown;

    // The numbers live inside the safe area.
    public static ScorePopups Create(RectTransform safeArea)
    {
        var host = new GameObject("Score Popups", typeof(RectTransform));
        var rect = (RectTransform)host.transform;
        rect.SetParent(safeArea, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var popups = host.AddComponent<ScorePopups>();
        popups.area = safeArea;
        return popups;
    }

    // Gone at once, for the death screen.
    public void CutAll()
    {
        foreach (var popup in popups) popup.Motion.Cut();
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

    private void PointsLost(int points)
    {
        var view = Camera.main;
        if (view == null) return;
        int stacked = 0;
        foreach (var other in popups)
            if (other.OnScreen && other.Motion.Visible) stacked++;
        var popup = Take(LostSize);
        popup.OnScreen = true;
        popup.ScreenShare = AbovePistol;
        popup.Born = Time.unscaledTime;
        popup.Text.color = Color.white;
        popup.Travel = stacked * LostLine;
        popup.TravelSeconds = 0.001f;
        popup.Flight = Vector2.up;
        popup.Motion.Pop("−" + points.ToString("#,0", Spaced));
        popup.Motion.HatchOut(HatchSeconds, LostHatchAt);
        Place(popup, view);
    }

    private void Fired(Vector3 muzzle)
    {
        lastMuzzle = muzzle;
        muzzleKnown = true;
    }

    private void Scored(ScoreKeeper.Kind kind, int points, Vector3 world)
    {
        var view = Camera.main;
        if (view == null) return;
        bool kill = kind == ScoreKeeper.Kind.Kill;
        var popup = Take(kill ? KillSize : CloseSize);
        popup.OnScreen = false;
        popup.World = world;
        popup.Born = Time.unscaledTime;
        popup.Text.color = kill ? Blood : Yellow;
        popup.Travel = kill ? KillTravelEm * KillSize : 0f;
        popup.TravelSeconds = KillTravelSeconds;
        popup.Flight = kill ? ShotOnScreen(view, world) : Vector2.zero;
        popup.Motion.Pop("+" + points.ToString("#,0", Spaced));
        popup.Motion.HatchOut(HatchSeconds, kill ? KillHatchAt : CloseHatchAt);
        Place(popup, view);
    }

    // The counter-shot's way across the screen, from the muzzle through the hit point.
    private Vector2 ShotOnScreen(Camera view, Vector3 hit)
    {
        Vector3 to = view.WorldToScreenPoint(hit);
        Vector3 from = muzzleKnown ? view.WorldToScreenPoint(lastMuzzle)
            : new Vector3(PistolOnScreen.x * Screen.width, PistolOnScreen.y * Screen.height, 1f);
        Vector2 way = (Vector2)(to - from);
        return from.z > 0f && way.sqrMagnitude > 1f ? way.normalized : new Vector2(-0.6f, 0.8f);
    }

    private void LateUpdate()
    {
        var view = Camera.main;
        if (view == null) return;
        foreach (var popup in popups)
            if (popup.Motion.Visible) Place(popup, view);
    }

    // Pins the number to its point in the world or on the screen, plus its flight, kept whole inside the safe area.
    private void Place(Popup popup, Camera view)
    {
        Vector3 screen = popup.OnScreen
            ? new Vector3(popup.ScreenShare.x * Screen.width, popup.ScreenShare.y * Screen.height, 1f)
            : view.WorldToScreenPoint(popup.World);
        if (screen.z <= 0f)
        {
            popup.Motion.Cut();
            return;
        }
        RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screen, null, out Vector2 local);
        float t = Mathf.Clamp01((Time.unscaledTime - popup.Born) / popup.TravelSeconds);
        local += popup.Flight * (popup.Travel * (1f - (1f - t) * (1f - t)));
        Rect bounds = area.rect;
        Vector2 half = popup.Text.rectTransform.sizeDelta * 0.5f;
        local.x = Mathf.Clamp(local.x, bounds.xMin + half.x, bounds.xMax - half.x);
        local.y = Mathf.Clamp(local.y, bounds.yMin + half.y, bounds.yMax - half.y);
        popup.Motion.RestPosition = local - bounds.center;
    }

    // A free number from the pool, or a new one.
    private Popup Take(float size)
    {
        Popup popup = null;
        foreach (var candidate in popups)
            if (!candidate.Motion.Visible) { popup = candidate; break; }
        if (popup == null)
        {
            var text = Lettering.CreateText(transform, "Score Popup", Lettering.Voice.Protocol, size);
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            text.alignment = TextAlignmentOptions.Center;
            popup = new Popup { Text = text, Motion = text.gameObject.AddComponent<LetterMotion>() };
            popups.Add(popup);
        }
        popup.Text.fontSize = size;
        popup.Text.rectTransform.sizeDelta = popup.Text.GetPreferredValues("+0 000");
        return popup;
    }
}
