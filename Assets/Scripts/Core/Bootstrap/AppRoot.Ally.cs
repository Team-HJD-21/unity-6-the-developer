using System;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeamHJD.Game.Bootstrap
{
    public sealed partial class AppRoot
    {
        private GameObject _hubAlly;
        private IFieldAllyProfile _allyProfile;
        private Scene _allyOrigin;
        private bool _allyTravelling;
        private bool _allyWasActive;
        private Transform _allyParent;

        /// <summary>우주선에서 이미 생성한 동료 하나를 예약한다. 호출 비용과 취소 시 개체 처리는 호출자가 소유한다.</summary>
        public bool TryRegisterHubAlly(GameObject actor)
        {
            if (!IsInitialized || actor == null || !CurrentMatchId.IsEmpty || _allyTravelling ||
                NetworkMatches?.Descriptor != null || NetworkSession?.State == NetworkConnectionState.ConnectedClient ||
                Services.SceneTransitions.IsTransitioning || GameFlow?.IsTransitioning == true ||
                actor.scene.path != DefaultHubScene || !actor.scene.isLoaded ||
                (_hubAlly != null && actor != _hubAlly)) return false;

            var profile = Resources.Load<ScriptableObject>("Core/FieldAlly") as IFieldAllyProfile;
            if (profile == null || !profile.Supports(actor)) return false;
            var identity = actor.GetComponent<PlayerActorIdentity>();
            if (identity != null && !identity.PlayerId.IsEmpty) return false;
            _hubAlly = actor;
            _allyProfile = profile;
            return true;
        }

        /// <summary>출격 전 취소에만 사용한다. 이전 호출의 해제 요청이 새 동료를 취소할 수 없다.</summary>
        public bool TryUnregisterHubAlly(GameObject actor)
        {
            if (actor == null || actor != _hubAlly || _allyTravelling) return false;
            ForgetAlly();
            return true;
        }

        private void PrepareAllyTravel(string path)
        {
            if (_hubAlly == null || path != DefaultStage1Scene) return;
            if (_allyTravelling) throw new InvalidOperationException("동료가 이미 출격 중입니다.");
            if (NetworkSession is TeamHJD.Game.Infrastructure.NgoNetworkSession ngo && ngo.State != NetworkConnectionState.Disconnected &&
                (!ngo.IsServer || ngo.ConnectedPeerIds.Count > 1)) return;

            // Single 로드 중에만 보존한다. AppRoot 전체나 우주선 부모 오브젝트를 복사하지 않는다.
            _allyOrigin = _hubAlly.scene;
            _allyParent = _hubAlly.transform.parent;
            _allyWasActive = _hubAlly.activeSelf;
            _allyTravelling = true;
            _hubAlly.SetActive(false);
            _hubAlly.transform.SetParent(null, true);
            DontDestroyOnLoad(_hubAlly);
        }

        internal GameObject AttachHubAlly(InitialStageCompositionRoot stage, Transform start, int humanCount)
        {
            if (!_allyTravelling || _hubAlly == null || humanCount != 1 ||
                stage.gameObject.scene.path != DefaultStage1Scene) return null;

            // 사람의 PlayerId, 프로필, 보상과 체크포인트 슬롯을 할당하지 않는다.
            var actor = _hubAlly;
            SceneManager.MoveGameObjectToScene(actor, stage.gameObject.scene);
            actor.transform.SetPositionAndRotation(start.position, start.rotation);
            // 동료는 사람의 Presence가 없으므로 첫 OnEnable부터 전장 시각과 취소를 직접 전달한다.
            FieldSimulationActor.Attach(actor, stage.FieldTime, stage.MatchCoordinator.GameplayCancellation);
            actor.SetActive(true);
            foreach (var component in actor.GetComponents<MonoBehaviour>())
                if (component is IPlayerPresentationRandomBinding binding)
                    binding.BindPresentationRandom(PresentationRandom);
            _allyProfile.Bind(actor, stage, start);
            ForgetAlly();
            return actor;
        }

        internal void FinishAllyTravel()
        {
            if (!_allyTravelling)
            {
                if (_hubAlly == null) ForgetAlly();
                return;
            }
            // 로드 실패로 허브가 남았을 때만 원래 참조를 복구한다. 유실된 씬의 개체를 다음 매치로 넘기지 않는다.
            if (_hubAlly != null && _allyOrigin.isLoaded && !_isDisposed)
            {
                SceneManager.MoveGameObjectToScene(_hubAlly, _allyOrigin);
                if (_allyParent != null) _hubAlly.transform.SetParent(_allyParent, true);
                _hubAlly.SetActive(_allyWasActive);
                _allyParent = null;
                _allyTravelling = false;
                return;
            }
            if (_hubAlly != null) Destroy(_hubAlly);
            ForgetAlly();
        }

        private void ForgetAlly()
        {
            _hubAlly = null;
            _allyProfile = null;
            _allyParent = null;
            _allyOrigin = default;
            _allyTravelling = false;
        }
    }
}
