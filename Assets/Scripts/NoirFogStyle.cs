using UnityEngine;

// How the whole street fades into the black fog, to compare looks (experiment, 2026-11-18).
// The street shaders read one global value, so switching it here changes every building, kerb and light pool at once.
[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class NoirFogStyle : MonoBehaviour
{
    public enum Style
    {
        // Paper thins into diagonal screen lines: two tones only.
        Hatching = 0,
        // Paper greys out like ordinary fog.
        SmoothGrey = 1,
        // Each building is one flat tone: white, light grey, dark grey or black.
        GreyStepsPerObject = 2,
        // The same tones per pixel, so a long facade steps through them along its length.
        GreyStepsPerPixel = 3,
        // Paper breaks into a rotated dot screen, like old comic print.
        HalftoneDots = 4
    }

    private static readonly int StyleId = Shader.PropertyToID("_NoirFogStyle");

    [SerializeField, Tooltip("How paper fades into the black fog. Hatching keeps the picture two-tone.")]
    private Style style = Style.Hatching;

    // The style the street shaders use now.
    public static Style Current { get; private set; }

    public static void Apply(Style value)
    {
        Current = value;
        Shader.SetGlobalFloat(StyleId, (float)value);
    }

    private void OnEnable() => Apply(style);

    private void OnValidate() => Apply(style);

    private void OnDisable() => Apply(Style.Hatching);
}
