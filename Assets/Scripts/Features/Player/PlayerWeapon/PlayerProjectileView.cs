using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>비행 애니메이션과 강화탄의 금빛 잔광, 명중 효과를 표시합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer), typeof(Animator))]
public sealed class PlayerProjectileView : MonoBehaviour
{
    [SerializeField] private PlayerSpriteEffect _impactPrefab;
    private SpriteRenderer _renderer;
    private Color _tint;
    private TrailRenderer _tracer;

    public void Configure(bool cryogenic, Color tint, bool sniper = false)
    {
        _renderer = GetComponent<SpriteRenderer>();
        _tint = tint;
        // 저격탄은 발사 당시의 총신 색을 유지하고 다른 탄은 비행 프레임의 색을 사용합니다.
        _renderer.color = sniper ? tint : Color.white;
        if (sniper && transform.Find("Tracer Glow") is Transform glow && glow.TryGetComponent<SpriteRenderer>(out var trace))
            trace.color = new Color(tint.r, tint.g, tint.b, .55f);
        if (_tracer != null) SetEnhanced(false);
        GetComponent<Animator>().Play(cryogenic ? "Base Layer.Cryo" : "Base Layer.Warm", 0, 0f);
    }

    // 총알의 물리 크기는 유지하고 강화탄에만 짧은 금빛 꼬리를 붙입니다.
    internal void SetEnhanced(bool enhanced)
    {
        if (enhanced && _tracer == null)
        {
            _tracer = new GameObject("Enhanced tracer").AddComponent<TrailRenderer>();
            _tracer.transform.SetParent(transform, false);
            _tracer.sharedMaterial = _renderer.sharedMaterial;
            _tracer.sortingLayerID = _renderer.sortingLayerID;
            _tracer.sortingOrder = _renderer.sortingOrder;
            _tracer.time = .075f;
            _tracer.minVertexDistance = .08f;
            _tracer.startWidth = .32f;
            _tracer.endWidth = .035f;
            _tracer.startColor = new Color32(255, 241, 138, 255);
            _tracer.endColor = new Color32(255, 145, 21, 0);
        }
        if (_tracer == null) return;
        _tracer.Clear();
        _tracer.emitting = enhanced;
    }

    public void ShowImpact(Vector2? position = null, bool explosive = false)
    {
        if (_impactPrefab == null) return;
        var point = position.HasValue ? new Vector3(position.Value.x, position.Value.y, transform.position.z) : transform.position;
        var effect = Instantiate(_impactPrefab, point, Quaternion.identity);
        if (explosive) effect.transform.localScale *= 2f;
        else if (_tracer != null && _tracer.emitting) effect.transform.localScale *= 1.45f;
        SceneManager.MoveGameObjectToScene(effect.gameObject, gameObject.scene);
        // 명중 효과는 프리팹에 지정된 정렬 순서를 유지합니다.
        effect.SetTint(_tint, null);
    }
}
