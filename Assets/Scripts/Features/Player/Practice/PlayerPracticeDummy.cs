using TeamHJD.Game.Enemy.Contracts;
using TMPro;
using UnityEngine;

/// <summary>연습용 허수아비가 받은 피해를 누적하고, 실제 적 피격 판정을 반복해서 사용할 수 있게 합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(EnemyHealth), typeof(SpriteRenderer))]
public sealed class PlayerPracticeDummy : MonoBehaviour
{
    private EnemyHealth _health;
    private SpriteRenderer _sprite;
    private TextMeshPro _label;
    private Color _baseColor;
    private float _flashUntil;
    public long TotalDamage { get; private set; }

    private void Awake()
    {
        _health = GetComponent<EnemyHealth>();
        _sprite = GetComponent<SpriteRenderer>();
        _baseColor = _sprite.color;
        _health.Initialize();
    }

    private void OnEnable()
    {
        _health.DamageApplied += RegisterDamage;
        _health.Died += RecoverFromLethalHit;
    }

    private void OnDisable()
    {
        _health.DamageApplied -= RegisterDamage;
        _health.Died -= RecoverFromLethalHit;
        _sprite.color = _baseColor;
        _flashUntil = 0;
    }

    internal void BindLabel(TMP_FontAsset font)
    {
        _label = new GameObject("Practice Damage Total", typeof(RectTransform)).AddComponent<TextMeshPro>();
        Bounds spriteBounds = _sprite.bounds;
        _label.transform.position = new Vector3(spriteBounds.max.x + .4f, spriteBounds.center.y, transform.position.z);
        _label.transform.SetParent(transform, true);
        _label.rectTransform.pivot = new Vector2(0, .5f);
        _label.rectTransform.sizeDelta = new Vector2(12f, 2f);
        _label.font = font;
        _label.fontSize = 8f;
        _label.alignment = TextAlignmentOptions.MidlineLeft;
        _label.sortingLayerID = SortingLayer.NameToID("Entities");
        _label.sortingOrder = 5;
        _label.color = new Color(1f, .88f, .55f);
        RefreshLabel();
    }

    private void RegisterDamage(EnemyHealth target, int damage, AttackSourceType source)
    {
        TotalDamage += damage;
        if (!target.IsDead) target.Heal(damage);
        _sprite.color = new Color(1f, .58f, .44f, _baseColor.a);
        _flashUntil = Time.time + .12f;
        RefreshLabel();
    }

    // 체력을 넘는 한 방도 누적 피해에 기록한 뒤 즉시 다음 피격을 받을 수 있게 합니다.
    private static void RecoverFromLethalHit(EnemyHealth target) => target.Initialize();

    internal void ResetTotal()
    {
        TotalDamage = 0;
        RefreshLabel();
    }

    private void RefreshLabel()
    {
        if (_label != null) _label.text = $"누적 피해  {TotalDamage:N0}";
    }

    private void LateUpdate()
    {
        if (_flashUntil <= 0f || Time.time < _flashUntil) return;
        _sprite.color = _baseColor;
        _flashUntil = 0f;
    }
}
