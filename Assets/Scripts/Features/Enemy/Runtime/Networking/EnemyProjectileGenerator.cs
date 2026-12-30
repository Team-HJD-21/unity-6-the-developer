using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 생성 권한을 확인하고 공격 투사체와 회복 구슬을 초기화해 네트워크에 등록한다.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class EnemyProjectileGenerator : NetworkBehaviour
{
    [SerializeField, Min(0.1f)] private float projectileSpeedMultiplier = 1f;
    internal float ProjectileSpeedMultiplier => projectileSpeedMultiplier;
    [SerializeField] private Animator launchEffectPrefab;
    [SerializeField, Min(0.1f)] private float launchEffectPlaybackSpeed = 1f;

    /// <summary>
    /// 공격 투사체에 방향·피해량과 생성자의 Match 수명을 연결한 뒤 네트워크에 등록한다.
    /// </summary>
    public bool TrySpawn(
        EnemyDamageProjectile prefab,
        Vector3 position,
        Vector2 direction,
        int damage, Component owner = null, bool suppressesSecondaryEffects = false, float speedMultiplier = 1f)
    {
        EnemyDamageProjectile projectile = CreateProjectile(prefab, position, owner);
        if (projectile == null) return false;

        projectile.Initialize(damage, direction, suppressesSecondaryEffects, projectileSpeedMultiplier * speedMultiplier);
        SpawnNetworkProjectile(projectile);

        return true;
    }

    /// <summary>발사 위치에서 지정된 효과를 로컬 또는 관전 클라이언트에 한 번 재생한다.</summary>
    internal void PlayLaunchEffect(Vector3 position, float scale)
    {
        if (launchEffectPrefab == null)
            return;

        if (IsSpawned)
        {
            if (IsServer)
                PlayLaunchEffectRpc(position, scale);
        }
        else
            SpawnLaunchEffect(position, scale);
    }

    /// <summary>서버가 정한 위치와 크기로 각 화면에서 발사 효과를 재생한다.</summary>
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlayLaunchEffectRpc(Vector3 position, float scale)
    {
        SpawnLaunchEffect(position, scale);
    }

    /// <summary>발사 효과를 같은 씬에 생성하고 퀸의 발사점에는 점액 파편을 더한다.</summary>
    private void SpawnLaunchEffect(Vector3 position, float scale)
    {
        if (launchEffectPrefab == null)
            return;

        Animator effect = Instantiate(launchEffectPrefab, position, Quaternion.identity);
        if (effect.gameObject.scene != gameObject.scene)
            SceneManager.MoveGameObjectToScene(effect.gameObject, gameObject.scene);
        effect.transform.localScale *= scale;
        effect.speed = launchEffectPlaybackSpeed;
        if (TryGetComponent<SlimeMidbossVisual>(out var slime))
            slime.SplashOnLaunch(position, scale);
    }

    /// <summary>
    /// 회복 대상과 회복량을 초기화한 구슬을 생성하고 네트워크에 등록한다.
    /// </summary>
    public bool TrySpawn(
        HealingOrbProjectile prefab,
        Vector3 position,
        EnemyHealth target,
        int healAmount)
    {
        if (target == null ||
            !target.CanBeHealed ||
            healAmount <= 0)
        {
            return false;
        }

        HealingOrbProjectile projectile = CreateProjectile(prefab, position, this);
        if (projectile == null)
            return false;

        projectile.Initialize(target, healAmount);
        SpawnNetworkProjectile(projectile);

        return true;
    }

    /// <summary>실행 권한을 확인하고 초기화할 투사체를 생성한다.</summary>
    private T CreateProjectile<T>(T prefab, Vector3 position, Component owner) where T : EnemyProjectile
    {
        if (prefab == null)
            return null;

        var manager = Unity.Netcode.NetworkManager.Singleton;
        bool networkRunning = manager != null && manager.IsListening;

        if (networkRunning && (!IsSpawned || !IsServer))
            return null;

        Component source = owner != null ? owner : this;
        if (source is Behaviour behaviour && !behaviour.isActiveAndEnabled) return null;
        if (!FieldSimulationTime.CanAdvance(source)) return null;

        T projectile = Instantiate(prefab, position, Quaternion.identity);
        projectile.BindOwner(source, destroyOnCompletion: !networkRunning);
        return projectile;
    }

    /// <summary>초기화한 투사체를 네트워크에 등록한다.</summary>
    private static void SpawnNetworkProjectile(EnemyProjectile projectile)
    {
        var manager = Unity.Netcode.NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
            projectile.NetworkObject.Spawn();
    }
}
