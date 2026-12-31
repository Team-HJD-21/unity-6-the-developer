using System;
using System.Collections.Generic;
using TeamHJD.Game.Bootstrap.SceneComposition;
using EntityId = TeamHJD.Game.Domain.EntityId;
using TeamHJD.Game.Infrastructure;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeamHJD.Game.FieldTurrets
{
    [DefaultExecutionOrder(500)]
    public sealed class TurretCombatView : MonoBehaviour
    {
        const string Channel = "defense.visual.1";
        const float Interval = 1f / 30;
        struct Pose : INetworkSerializeByMemcpy
        {
            public Guid Match;
            public UnityEngine.Hash128 Tower;
            public int Tick, Shot;
            public float Angle, Heat;
            public Color32 Tint;
            public byte Shooting, Beam, Impact;
            public Vector3 Position, Scale;
            public float Rotation;
            public Color32 BeamTint;
        }

        sealed class ShotHistory
        {
            const float Retention = 5f;
            readonly Dictionary<int, int> lastTicks = new();
            readonly Queue<(int id, int tick, float until)> pending = new();

            public void Remember(int id, int tick, float now)
            {
                if (lastTicks.TryGetValue(id, out int last) && last >= tick) return;
                lastTicks[id] = tick;
                pending.Enqueue((id, tick, now + Retention));
            }

            public bool Blocks(int id, int tick) => lastTicks.TryGetValue(id, out int last) && tick <= last;

            public void Prune(float now)
            {
                while (pending.Count > 0 && pending.Peek().until <= now)
                {
                    var entry = pending.Dequeue();
                    if (lastTicks.TryGetValue(entry.id, out int last) && last == entry.tick)
                        lastTicks.Remove(entry.id); // 만료 뒤 명중한 경우 더 최근의 종료 기록은 유지한다.
                }
            }

            public void Clear()
            {
                lastTicks.Clear();
                pending.Clear();
            }
        }

        readonly ShotHistory history = new();

        sealed class Ghost
        {
            public SpriteRenderer Image;
            public float Expiry;
            public int Tick;
        }

        readonly Dictionary<UnityEngine.Hash128, FieldTurretBase> towers = new();
        readonly Dictionary<FieldTurretBase, UnityEngine.Hash128> keys = new();
        readonly Dictionary<UnityEngine.Hash128, EntityId> ids = new();
        readonly Dictionary<UnityEngine.Hash128, int> ticks = new();
        readonly List<(UnityEngine.Hash128 key, SpriteRenderer actor, int id)> flights = new();
        readonly Dictionary<int, Ghost> ghosts = new();
        readonly List<int> expired = new();
        InitialStageNetworkBinding binding;
        NetworkManager manager;
        CustomMessagingManager messages;
        Guid match;
        int nextShot;
        float nextUpdate, nextIdle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            SceneManager.sceneLoaded -= Attach;
            SceneManager.sceneLoaded += Attach;
        }

        static void Attach(Scene scene, LoadSceneMode mode)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var net = root.GetComponentInChildren<InitialStageNetworkBinding>(true);
                if (net == null || net.GetComponent<TurretCombatView>() != null) continue;
                net.gameObject.AddComponent<TurretCombatView>();
                break;
            }
        }

        static event Action<GameObject, Vector3> Impact;

        internal static void NotifyImpact(GameObject shot, Vector3 point) => Impact?.Invoke(shot, point);

        void OnImpact(GameObject shot, Vector3 point)
        {
            if (!manager || !manager.IsServer || !manager.IsListening || messages == null) return;
            for (int i = flights.Count - 1; i >= 0; --i)
            {
                var flight = flights[i];
                if (!flight.actor || flight.actor.gameObject != shot) continue;
                flights.RemoveAt(i);
                Send(new Pose { Tower = flight.key, Shot = -flight.id, Position = point, Impact = 1 });
                return;
            }
        }

        void OnEnable()
        {
            binding = GetComponent<InitialStageNetworkBinding>();
            FieldTurretInstanceRegistry.Registered += Track;
            FieldTurretInstanceRegistry.Unregistered += Forget;
            Impact += OnImpact;
            FieldTurretBase.ProjectileSpawned += Launch;
            foreach (var tower in FieldTurretInstanceRegistry.GetAll()) Track(tower);
        }

        void Track(FieldTurretBase tower)
        {
            if (tower.gameObject.scene != gameObject.scene || !tower.TryGetEntityId(out var id)) return;
            var key = UnityEngine.Hash128.Compute(id.Value); // 로컬 생성 순서와 무관한 배치 ID로 두 화면을 맞춘다.
            towers[key] = tower;
            keys[tower] = key;
            ids[key] = id;
        }

        void Forget(FieldTurretBase tower)
        {
            if (!keys.Remove(tower, out var key) || towers[key] != tower) return;
            towers.Remove(key);
            ids.Remove(key);
            ticks.Remove(key);
        }

        void Launch(FieldTurretBase tower, GameObject shot)
        {
            if (messages != null && manager && manager.IsListening && manager.IsServer && manager.ConnectedClientsIds.Count > 1 &&
                keys.TryGetValue(tower, out var key) && shot.TryGetComponent<SpriteRenderer>(out var image))
            {
                flights.Add((key, image, ++nextShot));
                SendFlight(key, image, nextShot); // 다음 송신 주기 전에 명중하는 근거리 탄환도 표시한다.
            }
        }

        void LateUpdate()
        {
            var net = (binding.Connection as NgoNetworkSession)?.Manager;
            var frame = binding.TurretPresentation?.Snapshot;
            if (net == null || !net.IsListening || net.CustomMessagingManager == null || frame == null)
            {
                if (messages != null) ResetView();
                return;
            }
            if (messages != net.CustomMessagingManager || match != frame.DescriptorId)
            {
                ResetView();
                manager = net;
                match = frame.DescriptorId;
                messages = net.CustomMessagingManager;
                if (!net.IsServer) messages.RegisterNamedMessageHandler(Channel, Receive);
            }
            float now = Time.unscaledTime;
            if (!net.IsServer)
            {
                history.Prune(now);
                foreach (var pair in ghosts)
                    if (pair.Value.Expiry <= now) expired.Add(pair.Key);
                foreach (int id in expired)
                {
                    history.Remember(id, ghosts[id].Tick, now); // 표시만 만료된 경우 더 최신 위치는 허용한다.
                    Destroy(ghosts[id].Image.gameObject);
                    ghosts.Remove(id);
                }
                expired.Clear();
                return;
            }
            if (now < nextUpdate) return;
            nextUpdate = now + Interval;
            if (net.ConnectedClientsIds.Count < 2) { flights.Clear(); return; }
            bool heartbeat = now >= nextIdle;
            if (heartbeat) nextIdle = now + .4f;
            foreach (var pair in towers)
            {
                var t = pair.Value;
                if (!t || !t.IsInitialized || !t.HasStateAuthority) continue;
                if (!heartbeat && !t.IsActivated && !t.IsCoolingDown && t.VisualHeat == 0) continue;
                var pose = new Pose { Tower = pair.Key, Angle = t.GunAngle, Heat = t.VisualHeat,
                    Tint = t.GunTint, Shooting = (byte)(t.Shooting ? 1 : 0) };
                var beam = t.PresentationBeam;
                if (beam && beam.enabled && beam.gameObject.activeInHierarchy)
                {
                    pose.Beam = 1;
                    pose.Position = beam.transform.position;
                    pose.Scale = beam.transform.localScale;
                    pose.Rotation = beam.transform.eulerAngles.z;
                    pose.BeamTint = beam.color;
                }
                Send(pose);
            }
            for (int i = flights.Count - 1; i >= 0; --i)
            {
                var shot = flights[i];
                if (!shot.actor || !shot.actor.gameObject.activeInHierarchy || !shot.actor.enabled)
                {
                    Send(new Pose { Tower = shot.key, Shot = -shot.id }); // 명중 후에는 만료 시간을 기다리지 않는다.
                    flights.RemoveAt(i);
                    continue;
                }
                SendFlight(shot.key, shot.actor, shot.id);
            }
        }

        void SendFlight(UnityEngine.Hash128 key, SpriteRenderer image, int id)
        {
            var tr = image.transform;
            Send(new Pose { Tower = key, Shot = id, Position = tr.position,
                Rotation = tr.eulerAngles.z, Scale = tr.lossyScale });
        }

        void Send(Pose pose)
        {
            pose.Match = match;
            pose.Tick = Time.frameCount;
            using var writer = new FastBufferWriter(192, Allocator.Temp);
            writer.WriteValueSafe(pose);
            foreach (ulong id in manager.ConnectedClientsIds)
                if (id != manager.LocalClientId)
                    messages.SendNamedMessage(Channel, id, writer, pose.Impact == 0 ? NetworkDelivery.Unreliable : NetworkDelivery.ReliableSequenced);
        }

        void Receive(ulong sender, FastBufferReader reader)
        {
            if (sender != NetworkManager.ServerClientId || manager.IsServer ||
                reader.Length - reader.Position != FastBufferWriter.GetWriteSize<Pose>()) return;
            reader.ReadValueSafe(out Pose p);
            if (p.Match != match) return;
            if (p.Shot < 0)
            {
                history.Remember(-p.Shot, int.MaxValue, Time.unscaledTime); // 첫 위치보다 명중이 먼저 도착할 수 있다.
                if (ghosts.TryGetValue(-p.Shot, out var hit))
                {
                    ghosts.Remove(-p.Shot);
                    hit.Image.gameObject.SetActive(false);
                    Destroy(hit.Image.gameObject);
                }
                if (p.Impact == 0) return;
            }
            if (!towers.TryGetValue(p.Tower, out var t) || !t || t.HasStateAuthority) return;
            var frame = binding.TurretPresentation?.Snapshot;
            if (frame == null || frame.DescriptorId != match || !frame.TryGet(ids[p.Tower], out var row)) return;
            if (p.Shot < 0)
            {
                DrawImpact(t, p.Position);
                return;
            }
            if (p.Shot != 0)
            {
                DrawShot(t, p);
                return;
            }
            if (ticks.TryGetValue(p.Tower, out int last) && last >= p.Tick) return;
            ticks[p.Tower] = p.Tick;
            t.ApplyRemoteVisual(row.IsActivated, row.IsLocked, row.CurrentHealth, row.IsCoolingDown,
                p.Angle, p.Heat, p.Tint, p.Shooting != 0);
            var beam = t.PresentationBeam;
            if (!beam) return;
            beam.gameObject.SetActive(p.Beam != 0);
            if (p.Beam == 0) return;
            beam.transform.SetPositionAndRotation(p.Position, Quaternion.Euler(0, 0, p.Rotation));
            beam.transform.localScale = p.Scale;
            beam.color = p.BeamTint;
        }

        static void DrawImpact(FieldTurretBase tower, Vector3 point)
        {
            var prefab = tower.PresentationProjectile;
            if (!prefab) return; // Guest는 충돌 판정 없이 Host가 확정한 위치에 연출만 재생한다.
            if (prefab.TryGetComponent<FieldTurretBullet>(out var bullet) && bullet.ImpactEffect)
            {
                var spark = Instantiate(bullet.ImpactEffect, point, Quaternion.identity);
                SceneManager.MoveGameObjectToScene(spark.gameObject, tower.gameObject.scene);
                spark.SetTint(new Color(1f, .5f, .1f), prefab.GetComponent<SpriteRenderer>());
            }
            else if (prefab.TryGetComponent<FieldTurretMissile>(out var missile) && missile.ExplosionEffect)
            {
                var fx = Instantiate(missile.ExplosionEffect, point, Quaternion.identity);
                TeamHJD.Game.Presentation.Scene.FieldSimulationTime.BindSpawned(fx, tower);
                fx.GetComponent<Explode>().TriggerExplosion();
            }
        }

        void DrawShot(FieldTurretBase tower, Pose p)
        {
            if (history.Blocks(p.Shot, p.Tick)) return;
            if (!ghosts.TryGetValue(p.Shot, out var shot))
            {
                var prefab = tower.PresentationProjectile;
                if (!prefab || !prefab.TryGetComponent<SpriteRenderer>(out var source)) return;
                var go = new GameObject("Remote turret projectile"); // 물리, 피격, 데미지 컴포넌트는 Host에만 둔다.
                SceneManager.MoveGameObjectToScene(go, gameObject.scene);
                var image = go.AddComponent<SpriteRenderer>();
                image.sprite = source.sprite;
                image.sharedMaterial = source.sharedMaterial;
                image.color = source.color;
                image.sortingLayerID = source.sortingLayerID;
                image.sortingOrder = source.sortingOrder;
                if (prefab.TryGetComponent<Animator>(out var animation) && animation.runtimeAnimatorController)
                    go.AddComponent<Animator>().runtimeAnimatorController = animation.runtimeAnimatorController;
                ghosts.Add(p.Shot, shot = new Ghost { Image = image });
            }
            if (shot.Tick > p.Tick) return;
            shot.Tick = p.Tick;
            shot.Expiry = Time.unscaledTime + .095f;
            shot.Image.transform.SetPositionAndRotation(p.Position, Quaternion.Euler(0, 0, p.Rotation));
            shot.Image.transform.localScale = p.Scale;
        }

        void ResetView()
        {
            if (messages != null && manager && !manager.IsServer && manager.CustomMessagingManager == messages) messages.UnregisterNamedMessageHandler(Channel);
            messages = null;
            foreach (var t in towers.Values) if (t) t.ClearRemoteVisual();
            foreach (var shot in ghosts.Values) if (shot.Image) Destroy(shot.Image.gameObject);
            ghosts.Clear();
            history.Clear();
            ticks.Clear();
            flights.Clear();
        }

        void OnDisable()
        {
            FieldTurretInstanceRegistry.Registered -= Track;
            FieldTurretInstanceRegistry.Unregistered -= Forget;
            Impact -= OnImpact;
            FieldTurretBase.ProjectileSpawned -= Launch;
            ResetView();
            towers.Clear();
            keys.Clear();
            ids.Clear();
        }
    }
}
