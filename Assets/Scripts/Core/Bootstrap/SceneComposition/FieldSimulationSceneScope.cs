// 권위/Client 조립부가 공유하는 필드 Feature 시간 바인딩의 수명만 관리합니다.
// 참가자 정책·Player 생성·네트워크 연결은 소유하지 않습니다.
using System;
using System.Collections.Generic;
using System.Threading;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    internal sealed class FieldSimulationSceneScope : IDisposable
    {
        private readonly List<IDisposable> _bindings = new();
        private readonly IMatchTime _time;
        private readonly FieldSimulationActor _controlUnit;
        private bool _disposed;
        public FieldSimulationSceneScope(IEnumerable<IFieldSimulationConsumer> features, GameObject controlUnit,
            IMatchTime time, CancellationToken gameplay)
        {
            _time = time;
            try
            {
                // CU는 FieldTurretBase 등록 목록에 없으므로 Scene이 확보한 실제 체력 오브젝트에 직접 연결합니다.
                _controlUnit = FieldSimulationActor.Attach(controlUnit, time, gameplay);
                foreach (var feature in features) _bindings.Add(feature.BindFieldSimulation(time, gameplay));
            }
            catch (Exception error)
            { try { Dispose(); } catch (Exception cleanup) { throw new AggregateException(error, cleanup); } throw; }
        }
        public void Dispose()
        {
            if (_disposed) return; _disposed = true;
            var errors = new List<Exception>();
            for (int i = _bindings.Count - 1; i >= 0; i--)
                try { _bindings[i].Dispose(); } catch (Exception error) { errors.Add(error); }
            _bindings.Clear();
            try { if (_controlUnit != null) _controlUnit.Unbind(_time); } catch (Exception error) { errors.Add(error); }
            if (errors.Count > 0) throw new AggregateException("Field simulation bindings were released with errors.", errors);
        }
    }
}
