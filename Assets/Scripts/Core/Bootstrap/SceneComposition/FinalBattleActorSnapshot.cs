// 최종 Scene 준비 전의 실제 참가자 Scene/부모/위치를 보존하고 실패·안전장치 복귀 때 되돌립니다.
// HP·성장·전투 상태의 원본은 저장 writer가 맡으며 이 임시 값은 체크포인트로 저장하지 않습니다.
using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scene = UnityEngine.SceneManagement.Scene;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    internal sealed class FinalBattleActorSnapshot
    {
        public GameObject Actor { get; private set; }
        private readonly Transform _parent;
        private readonly Scene _scene;
        private readonly CheckpointTransformState _pose;
        private readonly Vector2 _velocity;
        private readonly float _angularVelocity;
        public FinalBattleActorSnapshot(GameObject actor)
        {
            Actor = actor != null ? actor : throw new ArgumentNullException(nameof(actor));
            _parent = actor.transform.parent; _scene = actor.scene; _pose = CheckpointTransformState.Capture(actor.transform);
            if (actor.TryGetComponent<Rigidbody2D>(out var body))
            { _velocity = body.linearVelocity; _angularVelocity = body.angularVelocity; }
        }
        // 전투 중 교대는 현재 전투 위치만 넘깁니다. 이 객체가 기억하는 전장 복귀 위치는 그대로 둡니다.
        public void HandOffTo(GameObject replacement)
        {
            if (replacement == null) throw new ArgumentNullException(nameof(replacement));
            new FinalBattleActorSnapshot(Actor).RestoreTo(replacement);
            Actor = replacement;
        }

        public void Restore() => RestoreTo(Actor);

        private void RestoreTo(GameObject actor)
        {
            if (actor == null) return; // 사망/Match 종료로 제거된 이전 객체를 다시 만들지 않습니다.
            if (!_scene.IsValid() || !_scene.isLoaded) throw new InvalidOperationException("참가자가 돌아갈 원래 Scene이 없습니다.");
            actor.transform.SetParent(null, true);
            if (actor.scene != _scene) SceneManager.MoveGameObjectToScene(actor, _scene);
            if (_parent != null && _parent.gameObject.scene == _scene) actor.transform.SetParent(_parent, true);
            _pose.Apply(actor.transform);
            if (actor.TryGetComponent<Rigidbody2D>(out var body))
            {
                body.position = _pose.Position; body.rotation = _pose.Rotation.eulerAngles.z;
                body.linearVelocity = _velocity; body.angularVelocity = _angularVelocity;
            }
        }
        public bool IsInScene(Scene scene) => Actor != null && Actor.scene == scene;
    }
}
