// Encounter 표시 원본이 실제 보스와 이름을 연결할 때만 표시합니다. 일반 적을 보스로 자동 추정하지 않습니다.
using TMPro;
using TeamHJD.Game.Presentation;
using UnityEngine;
using UnityEngine.UI;

public sealed class CombatBossView : MonoBehaviour
{
    public CombatHudStyle Style;
    public CanvasGroup Group;
    public Image Health;
    public TMP_Text Name;
    public EnemyHealth Source { get; private set; }
    private readonly CombatHudTransition _visible = new();
    private MissionMeter _meter;
    private Vector2 _fieldSize, _fieldName, _fieldHealth, _fieldNameSize, _fieldHealthSize;
    private bool _battle;
    private float? _replicaRatio;
    private void Awake()
    {
        if (Health == null) return;
        var panel = (RectTransform)transform;
        _fieldSize = panel.sizeDelta;
        _fieldName = Name.rectTransform.anchoredPosition;
        _fieldNameSize = Name.rectTransform.sizeDelta;
        _fieldHealth = Health.rectTransform.anchoredPosition;
        _fieldHealthSize = Health.rectTransform.sizeDelta;
        MissionUiArt.SkinEquipmentPanel(panel, "V6 Surface", "V6 Panel Edge");
        if (panel.Find("Health Track") is Transform track) track.gameObject.SetActive(false);
        Health.enabled = false;
        _meter = MissionMeter.Mount(Health.rectTransform);
    }
    public void Bind(EnemyHealth source, string displayName)
        => Bind(source, displayName, false);
    /// <summary>진행 소유자가 지정한 additive 보스룸의 실제 체력만 연결합니다.</summary>
    public void BindBattle(EnemyHealth source, string displayName)
        => Bind(source, displayName, true);
    // Guest의 EnemyHealth는 판정 원본이 아니다. 서버 수치를 표시할 때 로컬 체력을 변경하지 않는다.
    public void ShowReplicaHealth(EnemyHealth source, string displayName, int current, int maximum)
    {
        if (source == null || maximum <= 0 || current < 0 || current > maximum) return;
        if (Source != source || !_replicaRatio.HasValue) BindBattle(source, displayName);
        if (Source != null) _replicaRatio = (float)current / maximum;
    }

    private void Bind(EnemyHealth source, string displayName, bool additiveBattle)
    {
        _replicaRatio = null;
        Source = source != null && (source.gameObject.scene == gameObject.scene ||
            additiveBattle && source.gameObject.scene.isLoaded && gameObject.scene.isLoaded) && !string.IsNullOrWhiteSpace(displayName) ? source : null;
        SetLayout(Source != null && additiveBattle);
        if (Source != null && Style != null && Style.BodyFont != null)
        {
            // 연구창용 제한 atlas 대신 기존 한국어 본문 폰트와 그 재질을 함께 사용합니다.
            Name.font = Style.BodyFont; Name.fontSharedMaterial = Style.BodyFont.material;
        }
        Name.text = Source != null ? displayName : "";
    }

    private void SetLayout(bool battle)
    {
        if (_battle == battle) return;
        _battle = battle;
        var panel = (RectTransform)transform;
        panel.sizeDelta = battle ? new Vector2(624, 83) : _fieldSize;
        Name.rectTransform.anchoredPosition = battle ? new Vector2(0, 17) : _fieldName;
        Name.rectTransform.sizeDelta = battle ? new Vector2(560, 30) : _fieldNameSize;
        Health.rectTransform.anchoredPosition = battle ? new Vector2(0, -16) : _fieldHealth;
        Health.rectTransform.sizeDelta = battle ? new Vector2(570, 11) : _fieldHealthSize;
        if (!battle) panel.anchoredPosition = new Vector2(0, -109 * panel.localScale.y);
    }

    private void LateUpdate()
    {
        if (_battle)
        {
            var panel = (RectTransform)transform;
            panel.anchoredPosition = new Vector2(0, -36 * panel.localScale.y);
        }
        float ratio = _replicaRatio ?? (Source != null && Source.isActiveAndEnabled && Source.MaxHealth > 0
            ? Mathf.Clamp01((float)Source.CurrentHealth / Source.MaxHealth) : 0);
        bool available = Source != null && ratio > 0;
        _visible.Set(available ? 1 : 0, Style.SlideSeconds);
        Group.alpha = _visible.Tick(Time.unscaledDeltaTime); Group.blocksRaycasts = false;
        Health.fillAmount = available ? ratio : 0;
        if (_meter != null) _meter.Set(Health.fillAmount, MissionUiArt.Health, 12);
    }
    private void OnDisable()
    {
        Source = null;
        _replicaRatio = null;
        SetLayout(false);
        _visible.Snap(0);
        if (Group != null) Group.alpha = 0;
    }
}
