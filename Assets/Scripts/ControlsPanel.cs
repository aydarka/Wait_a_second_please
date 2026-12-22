using UnityEngine;
using UnityEngine.InputSystem;

// Small in-game menu in the top-right corner that switches ControlOptions, plus the camera fit for portrait screens and,
// on a computer, the captured cursor. Creates itself on launch; nothing needs adding to a scene. The scene's
// TimeScaleController can hide the button.
[DisallowMultipleComponent]
public sealed class ControlsPanel : MonoBehaviour
{
    // Sizes are in points of a 540-pixel short screen side and scale with the screen.
    private const float ReferenceShortSide = 540f;
    private const float Margin = 12f;
    private const float ButtonWidth = 200f;
    private const float ButtonHeight = 38f;
    private const float Gap = 6f;
    private const float Outline = 1.5f;
    // Courier Prime, the lettering's typewriter voice, is wider than the default font; 16.5 still fits.
    private const float FontSize = 16.5f;

    private static ControlsPanel instance;

    private bool open;
    private bool cursorEverCaptured;
    private Rect menuRect;
    private Rect timeRect;
    private Rect verticalRect;
    private Rect orientationRect;
    private GUIStyle style;
    private Texture2D black;
    private Camera fittedCamera;
    private float baseFieldOfView;

    // Whether the CONTROLS button is on screen (set by TimeScaleController from the scene). Off: no button and no menu,
    // the corner takes presses like the rest of the screen; the saved choices and the portrait camera fit still apply.
    public static bool ButtonShown { get; set; } = true;

    // Whether a pointer at this screen position (Input System coordinates) is on the menu,
    // so the press is not a tap on the game (restart, counter-shot). A captured cursor sits in the middle, off the menu.
    public static bool Covers(Vector2 pointerPosition)
    {
        if (instance == null || !instance.isActiveAndEnabled || !ButtonShown) return false;
        return instance.HitTest(pointerPosition) != Hit.None;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance != null) return;
        var host = new GameObject("Controls Panel");
        DontDestroyOnLoad(host);
        instance = host.AddComponent<ControlsPanel>();
    }

    private enum Hit { None, Menu, TimeControl, VerticalDodge, Orientation }

    private void Update()
    {
        var pointer = Pointer.current;
        bool pressed = Application.isFocused && pointer != null && pointer.press.wasPressedThisFrame;
        Hit hit = pressed && ButtonShown ? HitTest(pointer.position.ReadValue()) : Hit.None;
        if (!ButtonShown) open = false;
        switch (hit)
        {
            case Hit.Menu: open = !open; break;
            case Hit.TimeControl:
                ControlOptions.TimeControl = ControlOptions.TimeControl == ControlOptions.TimeControlMode.Tilt
                    ? ControlOptions.TimeControlMode.Danger
                    : ControlOptions.TimeControlMode.Tilt;
                break;
            case Hit.VerticalDodge: ControlOptions.VerticalDodge = !ControlOptions.VerticalDodge; break;
            // The phone choice; a computer stays landscape (ControlOptions.Portrait).
            case Hit.Orientation: ControlOptions.Portrait = !ControlOptions.PortraitChoice; break;
        }
        UpdateCursor(pressed && hit == Hit.None);
    }

    // On a computer the mouse turns the view (or moves the player, with Mouse Dodge), so during play the cursor is hidden and held in the window. Esc or the
    // open menu lets it go; a click on the game (not on the menu) closes the menu and takes it back. The click still
    // counts as a tap, so it restarts from the death screen. With a tilt sensor the cursor is left alone.
    private void UpdateCursor(bool clickedGame)
    {
        bool captured = Cursor.lockState == CursorLockMode.Locked;
        if (!TiltInput.UsesMouse)
        {
            if (captured) SetCursorCaptured(false);
            return;
        }
        if (clickedGame) open = false;
        var keyboard = Keyboard.current;
        if (open || (keyboard != null && keyboard.escapeKey.wasPressedThisFrame))
        {
            if (captured) SetCursorCaptured(false);
        }
        else if (!captured && Application.isFocused && (clickedGame || !cursorEverCaptured))
        {
            SetCursorCaptured(true);
            cursorEverCaptured = true;
        }
    }

    private static void SetCursorCaptured(bool capture)
    {
        Cursor.lockState = capture ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !capture;
    }

    private void LateUpdate()
    {
        // Cameras keep their vertical field of view, so a portrait screen would show only a narrow slice of the street.
        Camera view = Camera.main;
        if (view == null) return;
        if (view != fittedCamera)
        {
            fittedCamera = view;
            baseFieldOfView = view.fieldOfView;
        }
        float fieldOfView = baseFieldOfView;
        if (view.aspect < 1f)
            fieldOfView = Mathf.Max(fieldOfView,
                Camera.HorizontalToVerticalFieldOfView(ControlOptions.PortraitHorizontalFieldOfView, view.aspect));
        if (!Mathf.Approximately(view.fieldOfView, fieldOfView)) view.fieldOfView = fieldOfView;
    }

    private void OnGUI()
    {
        if (!ButtonShown || Event.current.type != EventType.Repaint) return;
        Layout();
        DrawButton(menuRect, "CONTROLS");
        if (!open) return;
        DrawButton(timeRect, "TIME: " + (ControlOptions.TimeControl == ControlOptions.TimeControlMode.Tilt ? "TILT" : "DANGER"));
        DrawButton(verticalRect, "DUCK / RISE: " + (ControlOptions.VerticalDodge ? "ON" : "OFF"));
        DrawButton(orientationRect, "SCREEN: " + (ControlOptions.Portrait ? "PORTRAIT" : "LANDSCAPE"));
    }

    private void OnDestroy()
    {
        if (black != null) Destroy(black);
    }

    private Hit HitTest(Vector2 pointerPosition)
    {
        Layout();
        // Input System positions start at the bottom-left corner, IMGUI rects at the top-left.
        var point = new Vector2(pointerPosition.x, Screen.height - pointerPosition.y);
        if (menuRect.Contains(point)) return Hit.Menu;
        if (!open) return Hit.None;
        if (timeRect.Contains(point)) return Hit.TimeControl;
        if (verticalRect.Contains(point)) return Hit.VerticalDodge;
        if (orientationRect.Contains(point)) return Hit.Orientation;
        return Hit.None;
    }

    private void Layout()
    {
        float scale = Mathf.Min(Screen.width, Screen.height) / ReferenceShortSide;
        Rect safe = Screen.safeArea;
        float right = safe.xMax - Margin * scale;
        float top = Screen.height - safe.yMax + Margin * scale;
        float width = ButtonWidth * scale;
        float height = ButtonHeight * scale;
        float step = height + Gap * scale;
        menuRect = new Rect(right - width, top, width, height);
        timeRect = new Rect(right - width, top + step, width, height);
        verticalRect = new Rect(right - width, top + step * 2f, width, height);
        orientationRect = new Rect(right - width, top + step * 3f, width, height);
    }

    private void DrawButton(Rect rect, string label)
    {
        float scale = Mathf.Min(Screen.width, Screen.height) / ReferenceShortSide;
        if (style == null)
        {
            black = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            black.SetPixel(0, 0, Color.black);
            black.Apply();
            // The menu font is already bold; asking for bold again would thicken it artificially.
            Font menuFont = Lettering.MenuFont;
            style = new GUIStyle
            {
                font = menuFont,
                alignment = TextAnchor.MiddleCenter,
                fontStyle = menuFont != null ? FontStyle.Normal : FontStyle.Bold,
                normal = { textColor = Color.white },
            };
        }
        style.fontSize = Mathf.RoundToInt(FontSize * scale);

        float outline = Mathf.Max(1f, Outline * scale);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(rect.x + outline, rect.y + outline, rect.width - outline * 2f, rect.height - outline * 2f), black);
        GUI.Label(rect, label, style);
    }
}
