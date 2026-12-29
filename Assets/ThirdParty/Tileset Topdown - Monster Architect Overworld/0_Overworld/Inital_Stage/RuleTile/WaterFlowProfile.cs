using UnityEngine;

[CreateAssetMenu(menuName = "The Developer/Water Flow Profile")]
public sealed class WaterFlowProfile : ScriptableObject
{
    public enum WaterMode { AutomaticCoastAndPonds, Lake, River }

    [SerializeField] private WaterMode mode;
    [SerializeField, Min(0f)] private float speed = 1.5f;
    [SerializeField] private Vector2 riverDirection = Vector2.down;
    [SerializeField, Range(0f, 3f)] private float shoreWaveStrength = 1f;
    [SerializeField, Min(.25f)] private float shoreWaveSpacing = 5.8f;
    [SerializeField, Range(0f, 3f)] private float lakeRippleStrength = 1f;
    [SerializeField, Range(0f, 3f)] private float riverRippleStrength = 1f;
    [SerializeField] private bool riverBankWaves;
    [SerializeField, Range(0f, 3f)] private float riverBankWaveStrength = 1f;
    [SerializeField, Min(.5f), Tooltip("River bank wave range in tile cells.")]
    private float riverBankWaveRange = 4f;
    [SerializeField, Range(0f, 3f)] private float foamStrength = 1f;
    [SerializeField, Range(0f, 2f)] private float depthStrength = 1f;
    [SerializeField, Min(.25f)] private float depthDistance = 36f;
    [SerializeField] private Color waveTint = Color.white;
    [SerializeField] private Color depthTint = Color.white;

    [Header("Pond Fish")]
    [SerializeField, Tooltip("Show fish shadows in ponds, lakes and still areas of rivers.")]
    private bool pondFish;
    [SerializeField, Tooltip("Minimum and maximum size multipliers. Each fish picks a size for its entire pass.")]
    private Vector2 pondFishSizeRange = new(.7f, 1.35f);
    [SerializeField, Range(0f, 1f), Tooltip("Chance that a fish appears on each pass.")]
    private float pondFishFrequency = 1f;
    [SerializeField, Range(.1f, 3f)] private float pondFishSpeed = 1f;
    [SerializeField, Range(0f, .75f)] private float pondFishShadowStrength = .38f;

    internal WaterMode Mode => mode;
    internal static event System.Action<WaterFlowProfile> Changed;

    private void OnValidate() => Changed?.Invoke(this);

    internal void Apply(Material material)
    {
        Vector2 direction = riverDirection.sqrMagnitude > .0001f ? riverDirection.normalized : Vector2.down;
        material.SetFloat("_ProfileEnabled", 1f);
        material.SetFloat("_Speed", Mathf.Max(0f, speed));
        material.SetFloat("_River", mode == WaterMode.River ? 1f : 0f);
        material.SetVector("_RiverDirection", new Vector4(direction.x, direction.y));
        material.SetFloat("_ShoreStrength", shoreWaveStrength);
        material.SetFloat("_ShoreSpacing", Mathf.Max(.25f, shoreWaveSpacing));
        material.SetFloat("_LakeStrength", lakeRippleStrength);
        material.SetFloat("_RiverStrength", riverRippleStrength);
        material.SetFloat("_RiverBankWaveStrength", riverBankWaves ? riverBankWaveStrength : 0f);
        material.SetFloat("_RiverBankWaveRange", Mathf.Max(.5f, riverBankWaveRange));
        material.SetFloat("_FoamStrength", foamStrength);
        material.SetFloat("_DepthStrength", depthStrength);
        material.SetFloat("_DepthDistance", Mathf.Max(.25f, depthDistance));
        material.SetColor("_WaveTint", waveTint);
        material.SetColor("_DepthTint", depthTint);
        float fishMin = Mathf.Clamp(Mathf.Min(pondFishSizeRange.x, pondFishSizeRange.y), .35f, 1.5f);
        float fishMax = Mathf.Clamp(Mathf.Max(pondFishSizeRange.x, pondFishSizeRange.y), fishMin, 1.5f);
        material.SetFloat("_PondFish", pondFish ? 1f : 0f);
        material.SetVector("_PondFishSizeRange", new Vector4(fishMin, fishMax));
        material.SetFloat("_PondFishFrequency", Mathf.Clamp01(pondFishFrequency));
        material.SetFloat("_PondFishSpeed", Mathf.Clamp(pondFishSpeed, .1f, 3f));
        material.SetFloat("_PondFishShadowStrength", Mathf.Clamp(pondFishShadowStrength, 0f, .75f));
    }
}
