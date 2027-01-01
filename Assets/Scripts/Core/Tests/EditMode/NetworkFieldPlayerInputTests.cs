using System;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

namespace TeamHJD.Game.Tests.EditMode
{
    /// <summary>호스트에 도착한 이동·전투 입력의 만료를 실제 네트워크 지연 없이 검증합니다.</summary>
    public sealed class NetworkFieldPlayerInputTests
    {
        private GameObject _actor;
        private RecordingBinding _binding;
        private object _player;

        [SetUp]
        public void SetUp()
        {
            // 필드 조립 내부의 원격 플레이어에 기록용 바인딩만 연결합니다.
            var type = typeof(InitialStageCompositionRoot).Assembly.GetType(
                "TeamHJD.Game.Bootstrap.SceneComposition.NetworkFieldPlayerScope+RemotePlayer", true);
            _player = Activator.CreateInstance(type, true);
            _actor = new GameObject("Remote player");
            _binding = new RecordingBinding();
            type.GetField("Actor").SetValue(_player, _actor);
            type.GetField("Input").SetValue(_player, _binding);
            type.GetField("Combat").SetValue(_player, _binding);
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_actor);

        private void Invoke(string method, params object[] args) =>
            _player.GetType().GetMethod(method).Invoke(_player, args);

        [Test]
        public void CombatDoesNotExtendTheLastMovementDirection()
        {
            Invoke("ReceiveMovement", 0d, Vector2.right, false);
            Invoke("ReceiveAction", .2d, new FieldCombatAction(FieldCombatKind.Fire, 1, 0));
            Invoke("ExpireInput", .29d, true);
            Assert.That(_binding.Direction, Is.EqualTo(Vector2.right));
            Invoke("ExpireInput", .3d, true);
            Assert.That(_binding.Direction, Is.EqualTo(Vector2.zero));
            Assert.That(_binding.Held, Is.EqualTo(FieldCombatKind.Fire));
            Invoke("ExpireInput", .51d, true);
            Invoke("ExpireInput", .8d, true);
            Assert.That(_binding.Cancellations, Is.EqualTo(1));
            Assert.That(_binding.MovementCalls, Is.EqualTo(2));
        }

        [TestCase(FieldCombatKind.Fire)]
        [TestCase(FieldCombatKind.SkillQ)]
        public void IdleMovementPacketsKeepHeldActionUntilInputStops(FieldCombatKind kind)
        {
            Invoke("ReceiveAction", 0d, new FieldCombatAction(kind, 1, 0, kind == FieldCombatKind.SkillQ ? (byte)9 : (byte)0));
            for (int tick = 1; tick <= 10; tick++)
            {
                Invoke("ReceiveMovement", tick * .1d, Vector2.zero, false);
                Invoke("ExpireInput", tick * .1d, true);
                Assert.That(_binding.Held, Is.EqualTo(kind));
            }
            Invoke("ExpireInput", 1.31d, true);
            Assert.That(_binding.Held, Is.Null);
            Assert.That(_binding.Cancellations, Is.EqualTo(1));
        }

        [Test]
        public void LosingControlImmediatelyStopsMovementAndCombat()
        {
            Invoke("ReceiveMovement", 1d, Vector2.up, false);
            Invoke("ReceiveAction", 1d, new FieldCombatAction(FieldCombatKind.SkillE, 0, 1, 9));
            Invoke("ExpireInput", 1.01d, false);
            Assert.That(_binding.Direction, Is.EqualTo(Vector2.zero));
            Assert.That(_binding.Held, Is.Null);
            Invoke("StopInput");
            Assert.That(_binding.Cancellations, Is.EqualTo(1));
        }

        private sealed class RecordingBinding : IFieldPlayerNetworkBinding, IFieldCombatBinding
        {
            public Vector2 Direction;
            public int MovementCalls, Cancellations;
            public FieldCombatKind? Held;
            public void ApplyRemoteMovement(Vector2 direction, bool dashPressed)
            {
                Direction = direction;
                MovementCalls++;
            }
            public void QueueRemoteRequest(FieldCombatAction action) => Held = action.Kind;
            public void CancelRemoteActions()
            {
                Held = null;
                Cancellations++;
            }

            public void BindRemoteAuthority() { }
            public void BindLocalReplica() { }
            public Vector2 ReadLocalMovement(out bool dashPressed) => throw new NotSupportedException();
            public float FieldSpeedMultiplier => 1;
            public bool IsFieldMovementRooted => false;
            public void ApplyAuthorityState(Vector2 position, int health, int maximumHealth, float speedMultiplier, bool rooted) { }
            public event Action<FieldCombatAction> Requested { add { } remove { } }
            public event Action<FieldCombatAction> Performed { add { } remove { } }
            public void PresentConfirmed(PlayerId actor, FieldCombatAction action) { }
            public void ApplyRemoteAim(float x, float y) { }
            public FieldCombatStatus CaptureCombatStatus() => default;
            public FieldActorPose CapturePose() => default;
            public void ApplyCombatStatus(FieldCombatStatus status) { }
            public void ShowPartner(FieldPartnerState? partner, FieldActorPose pose) { }
            public void UnbindFieldCombat() { }
        }
    }
}
