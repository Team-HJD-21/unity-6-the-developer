using System;
using System.Collections.Generic;
using System.Globalization;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.U2D;

/// <summary>피격 위치에 떠오르는 로컬 피해 숫자를 씬별 Canvas에서 재사용한다.</summary>
[RequireComponent(typeof(Canvas)), DefaultExecutionOrder(1100)]
public sealed class EnemyDamageNumbers : MonoBehaviour
{
    private const string PrefabPath = "EnemyDamageNumbers";
    private const float Lifetime = 0.4f;
    private const int Capacity = 64;
    private const int WarmCount = 16;
    private static readonly Vector2[] Offsets =
    {
        new(0f, 0f), new(-54f, 14f), new(54f, 14f), new(0f, 42f)
    };
    private static readonly Dictionary<int, EnemyDamageNumbers> Canvases = new();
    private static EnemyDamageNumbers _prefab;

    [SerializeField] private TextMeshProUGUI labelTemplate;

    private struct Popup
    {
        public TextMeshProUGUI Label;
        public ulong EnemyId;
        public Vector3 Origin;
        public double StartedAt;
        public long Order;
        public int Lane;
    }

    private readonly Popup[] _popups = new Popup[Capacity];
    private readonly char[] _digits = new char[10];
    private Canvas _canvas;
    private RectTransform _rect;
    private long _order;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Canvases.Clear();
        _prefab = null;
    }

    internal static void Show(Component enemy, ulong enemyId, int damage)
    {
        Scene scene = enemy.gameObject.scene;
        if (damage <= 0 || !scene.isLoaded || HudPresentationVisibility.IsWorldFeedbackSuppressed)
            return;

        Camera camera = GetOutputCamera();
        if (camera == null)
            return;

        Vector3 origin = GetOrigin(enemy);
        if (!TryProject(camera, origin, out _))
            return;

        if (!Canvases.TryGetValue(scene.handle, out var view) || view == null)
        {
            if (_prefab == null)
                _prefab = Resources.Load<EnemyDamageNumbers>(PrefabPath);
            if (_prefab == null)
                return;

            view = Instantiate(_prefab);
            SceneManager.MoveGameObjectToScene(view.gameObject, scene);
            Canvases[scene.handle] = view;
        }

        view.Add(enemyId, origin, damage);
    }

    private void Awake()
    {
        _canvas = GetComponent<Canvas>();
        _rect = (RectTransform)transform;
        for (int i = 0; i < WarmCount; i++)
            _popups[i].Label = Instantiate(labelTemplate, _rect);
    }

    private void OnDestroy()
    {
        int handle = gameObject.scene.handle;
        if (Canvases.TryGetValue(handle, out var view) && view == this)
            Canvases.Remove(handle);
    }

    private void Add(ulong enemyId, Vector3 origin, int damage)
    {
        double now = Time.unscaledTimeAsDouble;
        int free = -1, oldest = -1, oldestForEnemy = -1, usedLanes = 0;
        for (int i = 0; i < _popups.Length; i++)
        {
            ref Popup popup = ref _popups[i];
            if (popup.Order == 0 || now - popup.StartedAt >= Lifetime)
            {
                if (free < 0)
                    free = i;
                continue;
            }

            if (oldest < 0 || popup.Order < _popups[oldest].Order)
                oldest = i;
            if (popup.EnemyId != enemyId)
                continue;

            usedLanes |= 1 << popup.Lane;
            if (oldestForEnemy < 0 || popup.Order < _popups[oldestForEnemy].Order)
                oldestForEnemy = i;
        }

        int lane = 0;
        while (lane < Offsets.Length && (usedLanes & (1 << lane)) != 0)
            lane++;

        int index = free >= 0 ? free : oldest;
        if (lane == Offsets.Length)
        {
            index = oldestForEnemy;
            lane = _popups[index].Lane;
        }

        ref Popup chosen = ref _popups[index];
        if (chosen.Label == null)
            chosen.Label = Instantiate(labelTemplate, _rect);
        chosen.EnemyId = enemyId;
        chosen.Origin = origin;
        chosen.StartedAt = now;
        chosen.Order = ++_order;
        chosen.Lane = lane;
        damage.TryFormat(_digits.AsSpan(), out int length, provider: CultureInfo.InvariantCulture);
        chosen.Label.SetCharArray(_digits, 0, length);
        chosen.Label.color = damage switch
        {
            <= 10 => new Color32(242, 245, 250, 255),
            <= 30 => new Color32(255, 229, 143, 255),
            _ => new Color32(255, 151, 130, 255)
        };
        chosen.Label.rectTransform.SetAsLastSibling();
        enabled = true;
    }

    private void LateUpdate()
    {
        Camera camera = GetOutputCamera();
        bool show = camera != null && !HudPresentationVisibility.IsWorldFeedbackSuppressed;
        _canvas.enabled = show;
        if (show)
            _canvas.targetDisplay = camera.targetDisplay;

        bool hasPopups = false;
        double now = Time.unscaledTimeAsDouble;
        foreach (ref Popup popup in _popups.AsSpan())
        {
            if (popup.Order == 0)
                continue;

            float progress = (float)((now - popup.StartedAt) / Lifetime);
            if (progress >= 1f)
            {
                popup.Label.gameObject.SetActive(false);
                popup.Order = 0;
                continue;
            }

            hasPopups = true;
            if (!show || !TryProject(camera, popup.Origin, out var pixel))
            {
                popup.Label.gameObject.SetActive(false);
                continue;
            }

            RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, pixel, null, out var point);
            float rise = 1f - (1f - progress) * (1f - progress);
            RectTransform label = popup.Label.rectTransform;
            label.anchoredPosition = point + Offsets[popup.Lane] + Vector2.up * (12f + 36f * rise);
            label.localScale = Vector3.one * Mathf.Lerp(1.28f, 1f, Mathf.SmoothStep(0f, 1f, progress / 0.25f));
            popup.Label.alpha = 1f - Mathf.SmoothStep(0f, 1f, (progress - 0.4f) / 0.6f);
            popup.Label.gameObject.SetActive(true);
        }

        enabled = hasPopups;
    }

    private static Camera GetOutputCamera() => CameraManager.Current != null
        ? CameraManager.Current.OutputCamera
        : Camera.main;

    private static Vector3 GetOrigin(Component enemy)
    {
        if (!enemy.TryGetComponent(out SpriteRenderer body) || body.sprite == null)
            return enemy.transform.position;

        // Use the mesh silhouette because many enemy frames have large transparent margins.
        var vertices = body.sprite.GetVertexAttribute<Vector3>(VertexAttribute.Position);
        if (vertices.Length == 0)
            return body.bounds.center;

        float top = float.NegativeInfinity;
        float left = float.PositiveInfinity;
        float right = float.NegativeInfinity;
        foreach (Vector3 vertex in vertices)
        {
            top = Mathf.Max(top, body.flipY ? -vertex.y : vertex.y);
            left = Mathf.Min(left, vertex.x);
            right = Mathf.Max(right, vertex.x);
        }

        float center = (left + right) * 0.5f;
        return body.transform.TransformPoint(body.flipX ? -center : center, top, 0f);
    }

    private static bool TryProject(Camera camera, Vector3 origin, out Vector2 pixel)
    {
        Vector3 point = camera.WorldToScreenPoint(origin);
        pixel = point;
        return point.z > 0f && camera.pixelRect.Contains(pixel);
    }
}
