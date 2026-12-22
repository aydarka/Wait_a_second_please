using System;
using System.Collections.Generic;
using UnityEngine;

// The player's own look on a computer (Docs/pc-steam.md): the mouse turns the view like in a shooter, in real time.
// With the keys dodging (the default) the look is free the whole run and the view stays where the player looks; the
// counter-shot still holds and releases it, and Look Returns After Shot can ease the view back on the release.
// With Mouse Dodge (PlayerTiltDodge) the view turns only while the counter-shot holds the look; the body stands then,
// and on release the view eases back and the mouse leads the body again from where it was.
// With a tilt sensor (a phone) there is no look: Active stays false.
public static class PlayerLook
{
    private static readonly HashSet<object> holders = new HashSet<object>();
    private static readonly Predicate<object> IsDestroyed = holder => holder is UnityEngine.Object unityObject && unityObject == null;

    private static Vector2 angles;
    private static Vector2 returnFrom;
    private static float returnTime = float.MaxValue;
    private static bool wasHeld;
    private static bool wasLooking;
    private static bool hasRunRotation;
    private static Quaternion runRotation = Quaternion.identity;

    // Whether anyone holds the look, phone or not. TiltInput reads this so the mouse stops moving the body.
    public static bool IsHeld
    {
        get
        {
            if (holders.Count > 0) holders.RemoveWhere(IsDestroyed);
            return holders.Count > 0;
        }
    }

    // Whether the mouse turns the view without a hold: set by PlayerTiltDodge while the keys dodge and the run goes on,
    // cleared on the death screen.
    public static bool FreeLook { get; set; }

    // The player turns the view now: held or free, and played with a mouse. Always false on a phone, where the tap stays.
    public static bool Active => (FreeLook || IsHeld) && TiltInput.UsesMouse;

    // The look on top of the run view, degrees: x turns right, y turns up. Zero when the look is not held and back home.
    public static Vector2 Angles => angles;

    // The camera's rotation without the look: the run view, with the dodge lean, steps and jolts.
    // For judging shots by the run view whatever way the player looks.
    public static Quaternion RunRotation
    {
        get
        {
            if (hasRunRotation) return runRotation;
            Camera view = Camera.main;
            return view != null ? view.transform.rotation : Quaternion.identity;
        }
    }

    // Hands the mouse to the look until the same holder releases it. Holding twice is harmless; a destroyed Unity
    // object releases itself; a new run clears every hold.
    public static void Hold(object holder)
    {
        if (holder != null) holders.Add(holder);
    }

    // Lets the look go once no one else holds it: with Mouse Dodge the view eases back and the mouse leads the body again.
    // Safe without a hold.
    public static void Release(object holder)
    {
        if (holder != null) holders.Remove(holder);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        FreeLook = false;
        StartRun();
    }

    // A new run starts looking straight ahead, with no holds left over from the previous scene.
    internal static void StartRun()
    {
        holders.Clear();
        angles = Vector2.zero;
        returnTime = float.MaxValue;
        wasHeld = false;
        wasLooking = false;
        hasRunRotation = false;
    }

    internal static void SetRunRotation(Quaternion rotation)
    {
        runRotation = rotation;
        hasRunRotation = true;
    }

    // Once a frame, from PlayerTiltDodge. While the look is active the mouse counts turn the view. The view eases back
    // to the run view over returnSeconds of real time, smooth at both ends and without overshoot, when a held look is
    // released (always with Mouse Dodge, with the free look only if returnAfterHold) or when the look stops altogether.
    // While it eases back the mouse waits; a new hold stops the return where it is.
    internal static Vector2 Advance(float degreesPerCount, float sideLimit, float upLimit, float downLimit,
        float returnSeconds, bool returnAfterHold)
    {
        bool held = IsHeld;
        bool looking = Active;
        if (held && !wasHeld) returnTime = float.MaxValue;
        bool released = wasHeld && !held && (!FreeLook || returnAfterHold);
        if ((released || (wasLooking && !looking)) && angles != Vector2.zero)
        {
            returnFrom = angles;
            returnTime = 0f;
        }

        if (returnTime < float.MaxValue)
        {
            returnTime += Time.unscaledDeltaTime;
            float t = returnSeconds > 0f ? Mathf.Clamp01(returnTime / returnSeconds) : 1f;
            angles = returnFrom * (1f - t * t * (3f - 2f * t));
            if (t >= 1f) returnTime = float.MaxValue;
        }
        else if (looking)
        {
            angles += TiltInput.MouseDelta * degreesPerCount;
            angles.x = Mathf.Clamp(angles.x, -sideLimit, sideLimit);
            angles.y = Mathf.Clamp(angles.y, -downLimit, upLimit);
        }
        wasHeld = held;
        wasLooking = looking;
        return angles;
    }
}
