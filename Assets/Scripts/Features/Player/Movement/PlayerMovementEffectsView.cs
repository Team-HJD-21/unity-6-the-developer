using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>감속은 발밑의 보라색 링, 속박은 발을 조이는 금색 고정구로 표시합니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerMovementEffectsView : MonoBehaviour
{
    [SerializeField] private SpriteRenderer _slowRingPrefab;

    private PlayerSlowEffects _effects;
    private PlayerDirectionalColliders _feet;
    private SpriteRenderer _body;
    private Animator _slowAnimator;
    private SpriteRenderer _slowRenderer;
    private Transform _rootBrackets;
    private LineRenderer _leftBracket, _rightBracket;
    private float _rootElapsed;

    internal void DisplayPartner(PlayerMovementEffectsView source, bool slowed, bool rooted)
    {
        if (source == null || source._slowRingPrefab == null) return;
        _slowRingPrefab = source._slowRingPrefab;
        UpdateSlowRing(slowed, transform.position);
        UpdateRootBrackets(rooted, transform.position);
    }

    private void Start()
    {
        _effects = GetComponent<PlayerSlowEffects>();
        _feet = GetComponent<PlayerDirectionalColliders>();
        _body = GetComponent<SpriteRenderer>();
    }

    private void LateUpdate()
    {
        if (_effects == null || _slowRingPrefab == null) return;
        bool inField = _effects.IsInField();
        Vector2 feet = _feet != null ? _feet.GroundPosition : (Vector2)transform.position;
        Vector3 anchor = new(feet.x, feet.y, transform.position.z);
        UpdateSlowRing(inField && _effects.SpeedMultiplier < 1f, anchor);
        UpdateRootBrackets(inField && _effects.IsRooted, anchor);
    }

    private void UpdateSlowRing(bool visible, Vector3 anchor)
    {
        if (!visible)
        {
            if (_slowRenderer != null && _slowRenderer.gameObject.activeSelf) _slowRenderer.gameObject.SetActive(false);
            return;
        }

        if (_slowRenderer == null)
        {
            _slowRenderer = Instantiate(_slowRingPrefab, transform);
            _slowRenderer.name = "Player Slow Ring";
            _slowRenderer.gameObject.layer = gameObject.layer;
            _slowRenderer.transform.localScale = Vector3.one * .9f;
            _slowAnimator = _slowRenderer.GetComponent<Animator>();
            _slowRenderer.color = new Color(.94f, .86f, 1f, .87f);
        }

        _slowRenderer.transform.position = anchor + Vector3.up * .04f;
        _slowRenderer.sortingLayerID = _body != null ? _body.sortingLayerID : 0;
        _slowRenderer.sortingOrder = _body != null ? _body.sortingOrder - 1 : 0;
        if (!_slowRenderer.gameObject.activeSelf) _slowRenderer.gameObject.SetActive(true);
        if (_slowAnimator != null) _slowAnimator.speed = FieldSimulationTime.CanAdvance(this) ? 1f : 0f;
    }

    private void UpdateRootBrackets(bool visible, Vector3 anchor)
    {
        if (!visible)
        {
            if (_rootBrackets != null && _rootBrackets.gameObject.activeSelf)
                _rootBrackets.gameObject.SetActive(false);
            _rootElapsed = 0;
            return;
        }

        if (_rootBrackets == null)
        {
            _rootBrackets = new GameObject("Player Root Brackets").transform;
            _rootBrackets.SetParent(transform, false);
            var material = _slowRingPrefab.sharedMaterial;
            _leftBracket = CreateBracket("Left", -1, material);
            _rightBracket = CreateBracket("Right", 1, material);
        }

        if (!_rootBrackets.gameObject.activeSelf) _rootBrackets.gameObject.SetActive(true);
        _rootBrackets.position = anchor + Vector3.up * .15f;
        _rootElapsed += FieldSimulationTime.DeltaTime(this);
        _rootBrackets.localScale = new Vector3(Mathf.Lerp(1.45f, 1f, Mathf.Clamp01(_rootElapsed / .12f)), 1f, 1f);
        _leftBracket.sortingLayerID = _rightBracket.sortingLayerID = _body != null ? _body.sortingLayerID : 0;
        _leftBracket.sortingOrder = _rightBracket.sortingOrder = _body != null ? _body.sortingOrder + 1 : 1;
    }

    private LineRenderer CreateBracket(string side, int direction, Material material)
    {
        var line = new GameObject(side).AddComponent<LineRenderer>();
        line.gameObject.layer = gameObject.layer;
        line.transform.SetParent(_rootBrackets, false);
        line.useWorldSpace = false;
        line.sharedMaterial = material;
        line.widthMultiplier = .11f;
        line.startColor = line.endColor = new Color(1f, .72f, .19f, 1f);
        line.positionCount = 4;
        line.SetPosition(0, new Vector3(direction * .52f, .38f));
        line.SetPosition(1, new Vector3(direction * .80f, .14f));
        line.SetPosition(2, new Vector3(direction * .80f, -.19f));
        line.SetPosition(3, new Vector3(direction * .33f, -.19f));
        return line;
    }

    private void OnDisable()
    {
        if (_slowRenderer != null) _slowRenderer.gameObject.SetActive(false);
        if (_rootBrackets != null) _rootBrackets.gameObject.SetActive(false);
        _rootElapsed = 0;
    }
}
