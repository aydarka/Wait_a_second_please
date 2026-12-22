using UnityEngine;
using UnityEngine.InputSystem;

// Screen-relative device tilt shared by time control and dodging; sampled once per frame.
// Roll (sideways) is measured from the horizon, so holding the phone level always reads as straight, whatever its pose
// at the start. Pitch (towards or away) has no natural zero, people hold phones at very different angles, so it is
// measured from the pose at the start of the run, and that neutral slowly follows the grip while nothing threatens.
// Without a gravity sensor (a computer, the Editor without Unity Remote) UsesMouse is true. By default the keys dodge
// there (PlayerTiltDodge), the tilt stays level and so never speeds time up. With Mouse Dodge on, the captured mouse
// moves a virtual tilt like a paddle, held at the angles of the full dodge, so the angles and the rate behave like a
// sensor's; while the look is held (PlayerLook) the mouse turns the view instead and the virtual tilt stays put.
public static class TiltInput
{
    // Mouse counts in a centimetre of travel: a common 800-DPI mouse. The travels set in the inspector assume it.
    public const float MouseCountsPerCm = 800f / 2.54f;

    private const float AccelerometerSmoothing = 12f;
    private const float RateSmoothing = 20f;
    // Real-time seconds to wait after the screen turns before taking a new neutral pose.
    private const float OrientationSettleTime = 0.3f;
    // Real-time seconds over which the pitch neutral follows the grip while time runs at normal speed.
    private const float PitchNeutralFollowTime = 4f;

    private static int sampledFrame = -1;
    private static int gravitySensorTried = -1;
    private static int accelerometerTried = -1;
    private static bool hasNeutral;
    private static bool neutralFromSensor;
    private static bool hasPreviousDirection;
    private static Vector3 smoothedGravity;
    private static Vector3 previousDirection;
    private static float previousRoll;
    private static float neutralPitch;
    private static Vector2 angles;
    private static float angularSpeed;
    private static float rollSpeed;
    private static int screenShape;
    private static float settleUntil;
    private static bool usesMouse;
    private static Vector2 mouseDelta;
    private static Vector2 mouseTilt;
    private static bool mouseDodge;
    private static Vector2 mouseTiltLimit = new Vector2(25f, 20f);
    private static float mouseDegreesPerCount = 50f / (10f * MouseCountsPerCm);

    // x: roll from the horizon, positive when the right edge goes down.
    // y: pitch, positive when the top edge comes towards the player, from the pose at the start of the run (or Recalibrate).
    public static Vector2 Angles
    {
        get { Sample(); return angles; }
    }

    // How fast the device is being tilted, in degrees per real-time second.
    public static float AngularSpeed
    {
        get { Sample(); return angularSpeed; }
    }

    // Like AngularSpeed, but counts only the sideways (roll) part of the tilt.
    public static float RollSpeed
    {
        get { Sample(); return rollSpeed; }
    }

    // No tilt sensor this frame: the mouse leads the player, and the cursor is captured during play (ControlsPanel).
    public static bool UsesMouse
    {
        get { Sample(); return usesMouse; }
    }

    // Mouse counts moved this frame while the cursor is captured; zero otherwise. For the body and for PlayerLook.
    public static Vector2 MouseDelta
    {
        get { Sample(); return mouseDelta; }
    }

    // Takes the current pitch as the new neutral on the next sample, and puts the mouse back in the middle.
    // Roll needs no calibration.
    public static void Recalibrate()
    {
        hasNeutral = false;
        hasPreviousDirection = false;
        mouseTilt = Vector2.zero;
        sampledFrame = -1;
    }

    // From PlayerTiltDodge: whether the mouse dodges at all, the angles of the full dodge, where the mouse stops,
    // and the mouse travel that covers it.
    public static void ConfigureMouse(bool dodge, float fullRoll, float fullPitch, float degreesPerCount)
    {
        mouseDodge = dodge;
        mouseTiltLimit = new Vector2(Mathf.Max(0.01f, fullRoll), Mathf.Max(0.01f, fullPitch));
        mouseDegreesPerCount = Mathf.Max(0f, degreesPerCount);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        gravitySensorTried = -1;
        accelerometerTried = -1;
        smoothedGravity = Vector3.zero;
        angularSpeed = 0f;
        rollSpeed = 0f;
        angles = Vector2.zero;
        screenShape = 0;
        settleUntil = 0f;
        usesMouse = false;
        mouseDelta = Vector2.zero;
        Recalibrate();
    }

    private static void Sample()
    {
        if (sampledFrame == Time.frameCount) return;
        sampledFrame = Time.frameCount;
        float deltaTime = Time.unscaledDeltaTime;
        float rateBlend = 1f - Mathf.Exp(-RateSmoothing * deltaTime);

        // The sensor axes follow the screen, so after a turn between portrait and landscape the old neutral is meaningless.
        int shape = Screen.height > Screen.width ? 2 : 1;
        if (shape != screenShape)
        {
            if (screenShape != 0) settleUntil = Time.unscaledTime + OrientationSettleTime;
            screenShape = shape;
            hasNeutral = false;
            hasPreviousDirection = false;
        }

        // The sensor keeps being read while the screen settles, so its smoothing has caught up by the time a neutral is taken.
        bool fromSensor = TryReadGravity(deltaTime, out var gravity);
        usesMouse = !fromSensor && Mouse.current != null;
        mouseDelta = usesMouse && Application.isFocused && Cursor.lockState == CursorLockMode.Locked
            ? Mouse.current.delta.ReadValue()
            : Vector2.zero;
        Vector3 direction = fromSensor ? gravity.normalized : MouseDirection();
        bool hasInput = Time.unscaledTime >= settleUntil && (fromSensor || usesMouse);
        if (!hasInput)
        {
            // No usable input: hold the current pose, which reads as standing still.
            angularSpeed = Mathf.Lerp(angularSpeed, 0f, rateBlend);
            rollSpeed = Mathf.Lerp(rollSpeed, 0f, rateBlend);
            return;
        }

        // Switching between the mouse and the phone (Unity Remote connecting after Play starts) needs a fresh neutral.
        if (hasNeutral && neutralFromSensor != fromSensor)
        {
            hasNeutral = false;
            hasPreviousDirection = false;
        }

        Vector2 currentAngles = ToAngles(direction);
        if (!hasNeutral)
        {
            // The cursor already has an absolute neutral (the screen centre); a held device starts from its pose.
            neutralPitch = fromSensor ? currentAngles.y : 0f;
            neutralFromSensor = fromSensor;
            hasNeutral = true;
        }
        else if (fromSensor && !TimeScaleController.InSlowMotion)
        {
            // While nothing threatens, the neutral slowly follows how the phone is held; during a dodge it stays put.
            neutralPitch = Mathf.LerpAngle(neutralPitch, currentAngles.y, 1f - Mathf.Exp(-deltaTime / PitchNeutralFollowTime));
        }
        angles = new Vector2(currentAngles.x, Mathf.DeltaAngle(neutralPitch, currentAngles.y));

        bool hasRate = hasPreviousDirection && deltaTime > 0f;
        float rate = hasRate ? Vector3.Angle(previousDirection, direction) / deltaTime : 0f;
        float rollRate = hasRate ? Mathf.Abs(currentAngles.x - previousRoll) / deltaTime : 0f;
        angularSpeed = Mathf.Lerp(angularSpeed, rate, rateBlend);
        rollSpeed = Mathf.Lerp(rollSpeed, rollRate, rateBlend);
        previousDirection = direction;
        previousRoll = currentAngles.x;
        hasPreviousDirection = true;
    }

    private static bool TryReadGravity(float deltaTime, out Vector3 gravity)
    {
        EnableSensorsAsTheyAppear();

        if (GravitySensor.current != null && GravitySensor.current.enabled)
        {
            gravity = CompensateEditorOrientation(GravitySensor.current.gravity.ReadValue());
            if (gravity.sqrMagnitude > 0.01f) return true;
        }
        if (Accelerometer.current != null && Accelerometer.current.enabled)
        {
            // Raw acceleration includes hand shake; a low-pass filter leaves mostly gravity.
            Vector3 acceleration = CompensateEditorOrientation(Accelerometer.current.acceleration.ReadValue());
            smoothedGravity = smoothedGravity.sqrMagnitude > 0f
                ? Vector3.Lerp(smoothedGravity, acceleration, 1f - Mathf.Exp(-AccelerometerSmoothing * deltaTime))
                : acceleration;
            gravity = smoothedGravity;
            if (gravity.sqrMagnitude > 0.01f) return true;
        }
        gravity = Vector3.zero;
        return false;
    }

    // Sensors start disabled, and Unity Remote adds them only after it connects (the gravity sensor even later, and
    // disabled), so each one is asked to turn on once when it shows up. The accelerometer is only the fallback.
    private static void EnableSensorsAsTheyAppear()
    {
        var gravitySensor = GravitySensor.current;
        if (gravitySensor != null && !gravitySensor.enabled && gravitySensor.deviceId != gravitySensorTried)
        {
            gravitySensorTried = gravitySensor.deviceId;
            InputSystem.EnableDevice(gravitySensor);
        }
        bool hasGravity = gravitySensor != null && gravitySensor.enabled;
        var accelerometer = Accelerometer.current;
        if (!hasGravity && accelerometer != null && !accelerometer.enabled && accelerometer.deviceId != accelerometerTried)
        {
            accelerometerTried = accelerometer.deviceId;
            InputSystem.EnableDevice(accelerometer);
        }
    }

    // In the Editor (Unity Remote) the Input System turns sensor axes by the Editor's screen orientation, which stays
    // portrait however the phone is held. With a landscape Game View, turn them as a landscape-left device build would.
    private static Vector3 CompensateEditorOrientation(Vector3 value)
    {
#if UNITY_EDITOR
        if (InputSystem.settings.compensateForScreenOrientation
            && Screen.orientation == ScreenOrientation.Portrait && Screen.width > Screen.height)
            return Quaternion.Euler(0f, 0f, 90f) * value;
#endif
        return value;
    }

    // With Mouse Dodge the mouse moves a virtual tilt like a paddle: right tilts right, forward raises (with DUCK / RISE on).
    // It stops at the full dodge, so turning back always moves the body at once. It turns into a virtual gravity vector,
    // so both the angles and the rate behave like a sensor's. While the look is held the mouse turns the view and the
    // tilt waits. Without Mouse Dodge the tilt stays level: the keys dodge, and the mouse only turns the view.
    private static Vector3 MouseDirection()
    {
        if (!mouseDodge)
        {
            mouseTilt = Vector2.zero;
        }
        else if (!PlayerLook.IsHeld)
        {
            mouseTilt += mouseDelta * mouseDegreesPerCount;
            mouseTilt.x = Mathf.Clamp(mouseTilt.x, -mouseTiltLimit.x, mouseTiltLimit.x);
            mouseTilt.y = ControlOptions.VerticalDodge ? Mathf.Clamp(mouseTilt.y, -mouseTiltLimit.y, mouseTiltLimit.y) : 0f;
        }
        return Quaternion.Euler(mouseTilt.y, 0f, mouseTilt.x) * Vector3.down;
    }

    private static Vector2 ToAngles(Vector3 direction)
    {
        // Roll stays stable at any pitch because it only measures how far the screen's X axis leaves the horizon.
        float roll = Mathf.Asin(Mathf.Clamp(direction.x, -1f, 1f)) * Mathf.Rad2Deg;
        float pitch = Mathf.Atan2(-direction.z, -direction.y) * Mathf.Rad2Deg;
        return new Vector2(roll, pitch);
    }
}
