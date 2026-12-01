// 현재 로컬 Player actor의 XY 위치를 부드럽게 추적합니다.
// 임시 시점 선택/블렌딩은 CameraManager에 양보하고 기존 Bind/Snap 호출을 유지합니다.

using UnityEngine;

namespace TeamHJD.Game.Presentation.Scene
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class MatchCameraFollow : MonoBehaviour
    {
        [SerializeField, Min(0.01f)] private float smoothTime = 0.15f;

        private Transform _target;
        private Vector3 _velocity;
        private CameraManager _manager;
        private Rect? _worldBounds;
        public Transform Target => _target;
        public CameraManager Manager => _manager;

        private void Awake()
        {
            _manager = GetComponent<CameraManager>() ?? gameObject.AddComponent<CameraManager>();
            _manager.Attach(this);
        }

        public void Bind(Transform target)
        {
            _target = target;
            _velocity = Vector3.zero;
            _manager.RebindPlayer();
            SnapToTarget();
        }

        /// <summary>이 카메라의 플레이어 추적 시야를 제한할 월드 XY 경계를 연결합니다.</summary>
        public void SetWorldBounds(Rect bounds)
        {
            if (!float.IsFinite(bounds.xMin) || !float.IsFinite(bounds.yMin) ||
                !float.IsFinite(bounds.xMax) || !float.IsFinite(bounds.yMax) || bounds.width <= 0 || bounds.height <= 0)
                throw new System.ArgumentOutOfRangeException(nameof(bounds), "카메라 경계는 유한하고 크기가 양수여야 합니다.");
            _worldBounds = bounds;
        }

        /// <summary>생성·포털 순간이동 직후 호출합니다. 평소 추적은 유지하고 이동 구간의 카메라 비행만 제거합니다.</summary>
        public void SnapToTarget()
        {
            if (_target == null) return;
            _velocity = Vector3.zero;
            if (_manager.ControlsTransform) { _manager.SnapToCurrentView(); return; }
            FollowTarget(snap: true);
        }

        private void LateUpdate()
        {
            if (_target == null || _manager.ControlsTransform || CameraManager.Current != _manager) return;
            FollowTarget(snap: false);
        }

        private void FollowTarget(bool snap)
        {
            Vector3 current = transform.position;
            Vector3 targetPosition = new(_target.position.x, _target.position.y, current.z);
            float size = _manager.DefaultOrthographicSize;
            Rect? limits = GetCenterLimits(transform.rotation, ref size);
            if (limits.HasValue)
            {
                _manager.OutputCamera.orthographicSize = size;
                // 추적 목표부터 제한해야 경계에 닿기 전에 감속합니다.
                targetPosition = ClampCenter(targetPosition, limits);
                Vector3 clamped = ClampCenter(current, limits);
                if (clamped.x != current.x) _velocity.x = 0f;
                if (clamped.y != current.y) _velocity.y = 0f;
                current = clamped;
            }
            transform.position = snap ? targetPosition :
                ClampCenter(Vector3.SmoothDamp(current, targetPosition, ref _velocity, smoothTime), limits);
        }

        internal Vector3 ConstrainView(Vector3 position, Quaternion rotation, ref float size)
            => ClampCenter(position, GetCenterLimits(rotation, ref size));

        private Rect? GetCenterLimits(Quaternion rotation, ref float size)
        {
            var camera = _manager.OutputCamera;
            if (!_worldBounds.HasValue || !camera.orthographic) return null;
            Rect world = _worldBounds.Value;
            Vector3 right = rotation * Vector3.right, up = rotation * Vector3.up;
            float aspect = camera.aspect;
            Vector2 halfPerSize = new(
                Mathf.Abs(right.x) * aspect + Mathf.Abs(up.x),
                Mathf.Abs(right.y) * aspect + Mathf.Abs(up.y));
            Vector2 mapHalf = world.size * .5f;
            size = Mathf.Min(size, Mathf.Min(mapHalf.x / halfPerSize.x, mapHalf.y / halfPerSize.y));
            Vector2 margin = Vector2.Min(halfPerSize * size, mapHalf);
            return new Rect(world.min + margin, world.size - margin * 2f);
        }

        private static Vector3 ClampCenter(Vector3 position, Rect? limits)
        {
            if (!limits.HasValue) return position;
            Rect area = limits.Value;
            return new Vector3(Mathf.Clamp(position.x, area.xMin, area.xMax),
                Mathf.Clamp(position.y, area.yMin, area.yMax), position.z);
        }
    }
}
