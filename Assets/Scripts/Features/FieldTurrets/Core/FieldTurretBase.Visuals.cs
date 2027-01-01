using UnityEngine;

namespace TeamHJD.Game.FieldTurrets
{
    public abstract partial class FieldTurretBase
    {
        public static event System.Action<FieldTurretBase, GameObject> ProjectileSpawned;
        public virtual GameObject PresentationProjectile => null;
        public virtual SpriteRenderer PresentationBeam => null;
        public float VisualHeat => _gunHeatStrength;
        public float GunAngle => turretRotationPoint != null ? turretRotationPoint.eulerAngles.z : 0f;
        public Color GunTint => gunRenderer != null ? gunRenderer.color : Color.white;
        public bool Shooting => animator != null && animator.isActiveAndEnabled && animator.isInitialized &&
                                animator.GetBool("isShoot");

        private bool _remote, _remoteOn, _remoteLocked, _remoteDestroyed, _remoteCooling;
        private int _remoteHealth;
        private bool Remote => _remote && !HasStateAuthority;
        internal bool VisualActive => Remote ? _remoteOn : IsActivated;
        internal bool VisualLocked => Remote ? _remoteLocked : IsLocked;
        internal bool VisualDestroyed => Remote ? _remoteDestroyed : IsDestroyed;
        private bool VisualCooling => Remote ? _remoteCooling : IsCoolingDown;

        public void ApplyRemoteVisual(bool active, bool locked, int health, bool cooling,
            float angle, float heat, Color tint, bool shooting)
        {
            if (HasStateAuthority) return; // 수신한 값은 표시 전용이며 전력과 피해 판정에 사용하지 않는다.
            _remote = true;
            _remoteOn = active;
            _remoteLocked = locked;
            _remoteDestroyed = health <= 0;
            _remoteHealth = health;
            _remoteCooling = cooling;
            _gunHeatStrength = Mathf.Clamp01(heat);
            if (turretRotationPoint != null) turretRotationPoint.rotation = Quaternion.Euler(0, 0, angle);
            if (gunRenderer != null) gunRenderer.color = tint;
            if (animator == null) return;
            if (shooting) animator.enabled = true;
            if (!animator.isInitialized) return;
            animator.SetBool("isShoot", shooting);
            if (Kind == Contracts.FieldTurretKind.Laser) animator.SetBool("isOn", active);
        }

        public void ClearRemoteVisual()
        {
            if (!_remote) return;
            _remote = false;
            _gunHeatStrength = 0;
            if (PresentationBeam != null) PresentationBeam.gameObject.SetActive(false);
            if (animator != null && animator.isInitialized) animator.SetBool("isShoot", false);
        }
    }
}
