using TeamHJD.Game.Contracts;
using UnityEngine;

/// <summary>방벽 소유권은 호스트에 두고, 게스트는 두 참가자가 설치한 방벽의 외형만 갱신합니다.</summary>
public sealed partial class PlayerBarrierSkill
{
    private PlayerFieldDevice[] _replicaWalls;

    // 이탈한 게스트의 방벽을 새로 만들면 기존 장치와 논리 ID가 겹치므로 소유 목록을 넘깁니다.
    internal void TakeOverFrom(PlayerBarrierSkill previous)
    {
        _charges.RestoreState(previous._charges.CaptureState());
        foreach (var barrier in previous._deployed)
        {
            if (barrier == null || !barrier.IsAlive) continue;
            barrier.GetComponent<PlayerDeviceSortingOrder>()?.Bind(transform);
            _deployed.Add(barrier);
        }
        previous._deployed.Clear();
    }

    internal FieldBarrierSlots CaptureBarriersInScene() => new(ReadBarrier(0), ReadBarrier(1), ReadBarrier(2));

    private FieldBarrier ReadBarrier(int index)
    {
        if (index >= _deployed.Count) return default;
        var wall = _deployed[index];
        if (wall == null || !wall.IsAlive || wall.gameObject.scene != gameObject.scene) return default;
        var a = wall.BarrierStart;
        var b = wall.BarrierEnd;
        byte hp = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * wall.Health / wall.MaxHealth), 1, 255);
        return new FieldBarrier(a.x, a.y, b.x, b.y, hp);
    }

    internal void ApplyReplicaBarriers(FieldBarrierSlots slots, bool partner)
    {
        if (!isActiveAndEnabled || _prefab == null || ControlState == null || !ControlState.IsCombatReplica) return;
        for (int i = 0; i < FieldBarrierSlots.Count; i++)
        {
            int index = partner ? FieldBarrierSlots.Count + i : i;
            var wall = slots[i];
            var view = _replicaWalls?[index];
            Vector2 a = new(wall.AX, wall.AY), b = new(wall.BX, wall.BY);
            if (view != null && (wall.Health == 0 || view.gameObject.scene != gameObject.scene ||
                view.BarrierStart != a || view.BarrierEnd != b))
            {
                RemoveReplica(index);
                view = null;
            }
            if (wall.Health == 0) continue;
            if (view == null)
            {
                _replicaWalls ??= new PlayerFieldDevice[2 * FieldBarrierSlots.Count];
                view = _replicaWalls[index] = Instantiate(_prefab, (a + b) * .5f, Quaternion.identity);
                MoveToOwnerScene(view.gameObject);
            }
            view.ShowReplicaBarrier(wall, _width, transform);
        }
    }

    internal void ClearReplicaBarriers()
    {
        if (_replicaWalls == null) return;
        for (int i = 0; i < _replicaWalls.Length; i++) RemoveReplica(i);
        _replicaWalls = null;
    }

    private void RemoveReplica(int index)
    {
        var view = _replicaWalls[index];
        _replicaWalls[index] = null;
        if (view == null) return;
        view.gameObject.SetActive(false);
        PlayerFieldDevice.Dispose(view.gameObject);
    }
}
