using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The run's lettering on the HUD canvas. GameSession and ScoreKeeper say what happened; this says it on screen:
// - the title at the start: "WAIT A SECOND," shouted, "please" typed under it on the right;
// - the top-left corner: points (counting up as each award flies in, with a kick), the chain multiplier "×3"
//   stamped beside them from ×2 up, and the distance under them;
// - CLOSE ONE stamped in yellow after a close dodge, in the upper band, clear of the horizon where enemies stand;
// - the death screen: TOO LATE slammed in with the red, then a typed report (points, "412 m · 7 close · 5 down",
//   the best before this run or a stamped NEW BEST), then "tap to try again";
// - the TAP hint for the counter-shot (TapHint) and the points earned, shown where they come from and flown into
//   the score (ScorePopups).
// Everything stays inside the screen's safe area and moves in real time. Sizes are CanvasScaler units
// (1920 x 1080 reference); places are shares of the screen, as in the lettering moodboard.
[DisallowMultipleComponent]
public sealed class GameHud : MonoBehaviour
{
    private static readonly Color Yellow = new Color(1f, 0.86f, 0.1f);
    // Thousands apart by a space: "12 450".
    private static readonly NumberFormatInfo Spaced = new NumberFormatInfo { NumberGroupSeparator = " ", NumberGroupSizes = new[] { 3 } };

    private const string TitleShout = "WAIT A SECOND,";
    private const string TitleWhisper = "please";
    private const string CloseWord = "CLOSE ONE";
    private const string DeathWord = "TOO LATE";
    private const string NewBestWord = "NEW BEST";
    private const string RestartWords = "tap to try again";

    private const float TitleSize = 127f;
    private const float PleaseSize = 59f;
    private const float PointsSize = 64f;
    private const float MultiplierSize = 72f;
    private const float DistanceSize = 40f;
    private const float CloseSize = 160f;
    private const float DeathSize = 183f;
    private const float ReportPointsSize = 96f;
    private const float ReportStatsSize = 44f;
    private const float ReportBestSize = 40f;
    private const float NewBestSize = 96f;
    private const float PromptSize = 48f;

    // Shares of the screen height from the top edge, portrait / landscape.
    private const float TitleTopPortrait = 0.21f;
    private const float TitleTopLandscape = 0.23f;
    private const float CloseTopPortrait = 0.19f;
    private const float CloseTopLandscape = 0.17f;
    // "please" ends this share of the screen width before the right edge, portrait / landscape.
    private const float PleaseRightPortrait = 0.06f;
    private const float PleaseRightLandscape = 0.22f;
    // The corner, from the safe area's top-left: the points line, the multiplier after it, the distance under it.
    private static readonly Vector2 CornerOffset = new Vector2(48f, -24f);
    private const float MultiplierGapEm = 0.35f;
    private const float DistanceDrop = PointsSize * 1.15f;
    private const float StampTilt = 4f;
    // The death block: TOO LATE, the report lines, the prompt.
    private const float ReportGap = 12f;
    private const float PromptGap = 16f;
    // In portrait the block takes the band the red hole leaves free, above or below it; in landscape such a band is
    // too low for the report, so the block takes the side of the screen away from the hole.
    private const float DeathUpperBand = 0.77f;
    private const float DeathLowerBand = 0.17f;
    private const float HoleLowLimit = 0.45f;
    private const float DeathSideLeft = 0.25f;
    private const float DeathSideRight = 0.75f;
    // A little below the middle, clear of the points in the top-left corner.
    private const float DeathSideHeight = 0.45f;

    private const float TitlePopDelay = 0.15f;
    private const float PleaseTypeDelay = 0.6f;
    private const float PleasePerChar = 0.07f;
    private const float TitleLeavesAt = 2.4f;
    private const float HatchSeconds = 0.3f;
    private const float CloseHold = 0.45f;
    private const float CountUpSeconds = 0.3f;
    // The points line jumps this much bigger when an award flies in, settling back.
    private const float KickScale = 0.25f;
    private const float KickSeconds = 0.2f;
    // The camera-drawn canvas stands this far in front of the eye; it draws over the street whatever the depth.
    private const float ViewPlaneDistance = 1f;
    // The report types right after TOO LATE lands and is done before "tap to try again" at the restart delay.
    private const float ReportStartsAt = 0.4f;
    private const float ReportPointsPerChar = 0.03f;
    private const float ReportLinePerChar = 0.016f;
    private const float ReportLinePause = 0.05f;
    private const float PromptPerChar = 0.028f;
    private const float CaretPeriod = 0.9f;

    private RectTransform area;
    private SafeAreaFrame frame;
    private TMP_Text points;
    private TMP_Text distance;
    private LetterMotion multiplier;
    private LetterMotion title;
    private LetterMotion please;
    private LetterMotion close;
    private LetterMotion death;
    private LetterMotion reportPoints;
    private LetterMotion reportStats;
    private LetterMotion reportBest;
    private LetterMotion newBest;
    private LetterMotion prompt;
    private TapHint tapHint;
    private ScorePopups popups;
    private Canvas viewCanvas;
    private int layoutVersion = -1;
    private Vector2 layoutSize;
    private float layoutScale;
    private Vector2 holeCentre = new Vector2(0.5f, 0.5f);
    private int shownMetres = -1;
    private int shownPoints = -1;
    private int countFrom;
    private int countTo;
    private float countStart = float.NegativeInfinity;
    private float kickAt = float.NegativeInfinity;

    public static GameHud Create(Transform canvas)
    {
        var host = new GameObject("Lettering", typeof(RectTransform), typeof(SafeAreaFrame));
        host.transform.SetParent(canvas, false);
        var hud = host.AddComponent<GameHud>();
        hud.Build();
        return hud;
    }

    public void SetScore(float metres)
    {
        int shown = Mathf.RoundToInt(metres);
        if (shown == shownMetres) return;
        shownMetres = shown;
        distance.text = shown + " m";
    }

    public void CloseOne()
    {
        // A title still on screen gives way, or CLOSE ONE would land on it.
        title.HatchOut(HatchSeconds);
        please.HatchOut(HatchSeconds);
        close.Stamp(CloseWord);
        close.HatchOut(HatchSeconds, CloseHold + 0.08f);
    }

    // The run is over and the score final; the hole closes around this viewport point.
    public void Death(Vector2 hole)
    {
        title.Cut();
        please.Cut();
        close.Cut();
        tapHint.Hide();
        popups.CutAll();
        holeCentre = hole;

        string pointsLine = Points(ScoreKeeper.Score);
        string stats = Mathf.Max(0, shownMetres) + " m · " + ScoreKeeper.Closes + " close · " + ScoreKeeper.Kills + " down";
        string best = "best " + Points(ScoreKeeper.BestBefore);
        Fit(reportStats, stats + "_");
        Fit(reportBest, best + "_");
        Layout();

        death.Slam(DeathWord);
        float at = ReportStartsAt;
        reportPoints.Type(pointsLine, at, ReportPointsPerChar, CaretPeriod, false);
        at += pointsLine.Length * ReportPointsPerChar + ReportLinePause;
        reportStats.Type(stats, at, ReportLinePerChar, CaretPeriod, false);
        at += stats.Length * ReportLinePerChar + ReportLinePause;
        if (ScoreKeeper.IsNewBest) newBest.Stamp(NewBestWord, at);
        else reportBest.Type(best, at, ReportLinePerChar, CaretPeriod, false);
    }

    public void ShowRestartPrompt() => prompt.Type(RestartWords, 0f, PromptPerChar, CaretPeriod);

    // The red leaves after the restart tap; the lettering goes with it, typed to the end or not.
    public void Leave(float seconds)
    {
        death.HatchOut(seconds);
        reportPoints.HatchOut(seconds);
        reportStats.HatchOut(seconds);
        reportBest.HatchOut(seconds);
        newBest.HatchOut(seconds);
        prompt.HatchOut(seconds);
    }

    private void OnEnable() => ScoreKeeper.MultiplierChanged += MultiplierChanged;
    private void OnDisable() => ScoreKeeper.MultiplierChanged -= MultiplierChanged;

    // The chain shows from ×2: stamped when it grows, hatched away when a missed window drops it to ×1.
    private void MultiplierChanged(int value)
    {
        if (value >= 2)
        {
            multiplier.Stamp("×" + value);
            PlaceMultiplier();
        }
        else multiplier.HatchOut(HatchSeconds);
    }

    private void Build()
    {
        area = (RectTransform)transform;
        frame = GetComponent<SafeAreaFrame>();

        points = CornerText("Points", PointsSize, CornerOffset);
        distance = CornerText("Distance", DistanceSize, CornerOffset + new Vector2(0f, -DistanceDrop));
        multiplier = Caption("Multiplier", Lettering.Voice.Scream, MultiplierSize, "×5", new Vector2(0.5f, 0.5f), TextAlignmentOptions.Center);
        var multiplierRect = (RectTransform)multiplier.transform;
        multiplierRect.anchorMin = multiplierRect.anchorMax = new Vector2(0f, 1f);
        multiplier.Tilt = StampTilt;
        points.text = Points(0);
        shownPoints = 0;

        title = Caption("Title", Lettering.Voice.Scream, TitleSize, TitleShout, new Vector2(0.5f, 1f), TextAlignmentOptions.Top);
        please = Caption("Please", Lettering.Voice.Protocol, PleaseSize, TitleWhisper + "_", new Vector2(1f, 1f), TextAlignmentOptions.TopRight);
        close = Caption("Close One", Lettering.Voice.Scream, CloseSize, CloseWord, new Vector2(0.5f, 0.5f), TextAlignmentOptions.Center);
        close.GetComponent<TMP_Text>().color = Yellow;
        close.Tilt = StampTilt;

        var centre = new Vector2(0.5f, 0.5f);
        death = Caption("Too Late", Lettering.Voice.ScreamHeavy, DeathSize, DeathWord, centre, TextAlignmentOptions.Center);
        reportPoints = Caption("Report Points", Lettering.Voice.Protocol, ReportPointsSize, "000 000_", centre, TextAlignmentOptions.Center);
        reportStats = Caption("Report Stats", Lettering.Voice.Protocol, ReportStatsSize, "0 m · 0 close · 0 down_", centre, TextAlignmentOptions.Center);
        reportBest = Caption("Report Best", Lettering.Voice.Protocol, ReportBestSize, "best 0_", centre, TextAlignmentOptions.Center);
        newBest = Caption("New Best", Lettering.Voice.ScreamHeavy, NewBestSize, NewBestWord, centre, TextAlignmentOptions.Center);
        newBest.Tilt = StampTilt;
        prompt = Caption("Restart Prompt", Lettering.Voice.Protocol, PromptSize, RestartWords + "_", centre, TextAlignmentOptions.Center);
        popups = ScorePopups.Create(area, BuildViewArea(), PointsLanding);
        tapHint = TapHint.Create(area);

        Layout();
        title.Pop(TitleShout, TitlePopDelay);
        please.Type(TitleWhisper, PleaseTypeDelay, PleasePerChar, CaretPeriod);
        title.HatchOut(HatchSeconds, TitleLeavesAt);
        please.HatchOut(HatchSeconds, TitleLeavesAt);
    }

    // A line of the corner, hanging from the safe area's top-left.
    private TMP_Text CornerText(string objectName, float size, Vector2 position)
    {
        var text = Lettering.CreateText(area, objectName, Lettering.Voice.Protocol, size);
        var rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(1000f, size * 1.3f);
        text.alignment = TextAlignmentOptions.TopLeft;
        return text;
    }

    // A hidden caption sized to the given line, anchored at the frame's centre.
    private LetterMotion Caption(string objectName, Lettering.Voice voice, float size, string line, Vector2 pivot,
        TextAlignmentOptions alignment)
    {
        var text = Lettering.CreateText(area, objectName, voice, size);
        var rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = pivot;
        rect.sizeDelta = text.GetPreferredValues(line);
        text.alignment = alignment;
        return text.gameObject.AddComponent<LetterMotion>();
    }

    private static void Fit(LetterMotion caption, string line)
    {
        var text = caption.GetComponent<TMP_Text>();
        text.rectTransform.sizeDelta = text.GetPreferredValues(line);
    }

    private static string Points(int value) => value.ToString("#,0", Spaced);

    private void LateUpdate()
    {
        // The canvas scaler settles after the first frame, and the frame refits on rotation.
        if (frame.Version != layoutVersion || area.rect.size != layoutSize || area.lossyScale.x != layoutScale) Layout();
        if (viewCanvas != null && viewCanvas.worldCamera == null) viewCanvas.worldCamera = Camera.main;
        CountUp();
        GiveWayToRing();
    }

    // Points count only once their number has flown in (ScorePopups), and are counted up to in a moment rather
    // than jumping, easing out; arriving points kick the line.
    private void CountUp()
    {
        int target = ScoreKeeper.Score - popups.PointsInFlight;
        float now = Time.unscaledTime;
        if (target != countTo)
        {
            if (target > countTo) kickAt = now;
            countFrom = shownPoints;
            countTo = target;
            countStart = now;
        }
        float kick = Mathf.Clamp01((now - kickAt) / KickSeconds);
        float size = 1f + KickScale * (1f - kick) * (1f - kick);
        if (points.rectTransform.localScale.x != size) points.rectTransform.localScale = new Vector3(size, size, 1f);
        float t = Mathf.Clamp01((now - countStart) / CountUpSeconds);
        int value = Mathf.RoundToInt(Mathf.Lerp(countFrom, countTo, 1f - (1f - t) * (1f - t)));
        if (value == shownPoints) return;
        shownPoints = value;
        points.text = Points(value);
        PlaceMultiplier();
    }

    // Where a flying award lands: the middle of the points line, in screen pixels.
    private Vector2 PointsLanding()
    {
        Vector3 middle = points.rectTransform.TransformPoint(
            new Vector3(points.GetPreferredValues(points.text).x * 0.5f, -PointsSize * 0.55f, 0f));
        return RectTransformUtility.WorldToScreenPoint(null, middle);
    }

    // A second canvas, drawn by the camera into the street's picture under the HUD, for lettering that enemies in
    // front may hide (a kill's number). Scaled like the HUD, with its own safe area.
    private RectTransform BuildViewArea()
    {
        var hud = GetComponentInParent<Canvas>().rootCanvas;
        var host = new GameObject("Lettering In View", typeof(Canvas), typeof(CanvasScaler));
        host.transform.SetParent(hud.transform.parent, false);
        var canvas = host.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = Camera.main;
        canvas.planeDistance = ViewPlaneDistance;
        var scaler = host.GetComponent<CanvasScaler>();
        var hudScaler = hud.GetComponent<CanvasScaler>();
        if (hudScaler != null)
        {
            scaler.uiScaleMode = hudScaler.uiScaleMode;
            scaler.referenceResolution = hudScaler.referenceResolution;
            scaler.matchWidthOrHeight = hudScaler.matchWidthOrHeight;
        }
        viewCanvas = canvas;
        var frame = new GameObject("Safe Area", typeof(RectTransform), typeof(SafeAreaFrame));
        frame.transform.SetParent(host.transform, false);
        return (RectTransform)frame.transform;
    }

    // The multiplier follows the end of the points line, which grows by a digit now and then.
    private void PlaceMultiplier()
    {
        var rect = (RectTransform)multiplier.transform;
        float x = CornerOffset.x + points.GetPreferredValues(points.text).x + MultiplierGapEm * PointsSize + rect.sizeDelta.x * 0.5f;
        multiplier.RestPosition = new Vector2(x, CornerOffset.y - PointsSize * 0.55f);
    }

    private void Layout()
    {
        layoutVersion = frame.Version;
        layoutSize = area.rect.size;
        layoutScale = area.lossyScale.x;
        bool portrait = Screen.height >= Screen.width;

        float titleTop = AreaY(1f - (portrait ? TitleTopPortrait : TitleTopLandscape));
        title.RestPosition = new Vector2(0f, titleTop);
        float pleaseTop = titleTop - TitleSize * 0.95f - PleaseSize * 0.25f;
        please.RestPosition = new Vector2(AreaX(1f - (portrait ? PleaseRightPortrait : PleaseRightLandscape)), pleaseTop);

        float closeTop = AreaY(1f - (portrait ? CloseTopPortrait : CloseTopLandscape));
        close.RestPosition = new Vector2(0f, closeTop - Height(close) * 0.5f);

        LayoutDeath(portrait);
    }

    // TOO LATE, the report and the prompt as one block on the free side of the hole, kept inside the frame.
    private void LayoutDeath(bool portrait)
    {
        float bestHeight = Mathf.Max(Height(reportBest), Height(newBest));
        float block = Height(death) + ReportGap + Height(reportPoints) + ReportGap + Height(reportStats) + ReportGap
            + bestHeight + PromptGap + Height(prompt);
        float x = 0f;
        float y;
        if (portrait)
        {
            y = AreaY(holeCentre.y < HoleLowLimit ? DeathUpperBand : DeathLowerBand);
        }
        else
        {
            x = AreaX(holeCentre.x < 0.5f ? DeathSideRight : DeathSideLeft);
            y = AreaY(DeathSideHeight);
        }
        float halfHeight = area.rect.height * 0.5f;
        y = Mathf.Clamp(y, -halfHeight + block * 0.5f, halfHeight - block * 0.5f);

        // A typed line keeps a hidden caret slot at its end; the report's lines drop the caret once typed, so they
        // move half a character right to look centred.
        float top = y + block * 0.5f;
        top = Stack(death, x, top, ReportGap);
        top = Stack(reportPoints, x + CaretSlotHalf(ReportPointsSize), top, ReportGap);
        top = Stack(reportStats, x + CaretSlotHalf(ReportStatsSize), top, ReportGap);
        reportBest.RestPosition = new Vector2(x + CaretSlotHalf(ReportBestSize), top - bestHeight * 0.5f);
        newBest.RestPosition = new Vector2(x, top - bestHeight * 0.5f);
        Stack(prompt, x, top - bestHeight - PromptGap, 0f);
    }

    // Courier Prime is monospaced at 0.6 em a character.
    private static float CaretSlotHalf(float size) => 0.3f * size;

    // Places a centre-pivoted caption under the given top edge; returns the top edge for the next one.
    private static float Stack(LetterMotion caption, float x, float top, float gap)
    {
        float height = Height(caption);
        caption.RestPosition = new Vector2(x, top - height * 0.5f);
        return top - height - gap;
    }

    // CLOSE ONE never covers the counter-shot ring: if the ring comes up under it, it leaves at once.
    private void GiveWayToRing()
    {
        if (!close.Visible || close.Leaving) return;
        if (!CounterShot.TryGetTapRing(out Vector2 centre, out float radius)) return;
        var corners = new Vector3[4];
        ((RectTransform)close.transform).GetWorldCorners(corners);
        Vector2 min = Vector2.Min(Vector2.Min(corners[0], corners[1]), Vector2.Min(corners[2], corners[3]));
        Vector2 max = Vector2.Max(Vector2.Max(corners[0], corners[1]), Vector2.Max(corners[2], corners[3]));
        Vector2 nearest = Vector2.Max(min, Vector2.Min(max, centre));
        if ((nearest - centre).sqrMagnitude <= radius * radius) close.HatchOut(HatchSeconds);
    }

    private static float Height(LetterMotion caption) => ((RectTransform)caption.transform).sizeDelta.y;

    // A share of the screen width or height as a position relative to the frame's centre.
    private float AreaX(float share) => ScreenToArea(new Vector2(share * Screen.width, 0f)).x;
    private float AreaY(float share) => ScreenToArea(new Vector2(0f, share * Screen.height)).y;

    private Vector2 ScreenToArea(Vector2 screenPoint)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screenPoint, null, out Vector2 local);
        return local - area.rect.center;
    }
}
