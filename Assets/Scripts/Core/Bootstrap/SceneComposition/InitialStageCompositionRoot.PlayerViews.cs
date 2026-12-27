using System;
using System.Collections.Generic;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    /// <summary>일반 스폰에서 플레이어 화면을 제외할 때만 구현합니다. Match 해제 시 공급자를 null로 돌려놓습니다.</summary>
    public interface IEncounterPlayerViewConsumer
    {
        void SetPlayerViewSource(Func<MatchId, IReadOnlyList<Rect>> source);
    }

    public sealed partial class InitialStageCompositionRoot
    {
        private MatchCameraFollow _fieldFollow;

        /// <summary>Host가 현재 전장에 있는 생존자의 화면을 월드 XY로 반환합니다. 여유 거리는 Encounter에서 한 번만 적용합니다.</summary>
        public IReadOnlyList<Rect> GetPlayerViewBounds(MatchId matchId)
        {
            if (!HasCurrentMatch || _ownedMatchId != matchId || _matchSession == null ||
                _matchSession.IsDisposed || !_matchSession.IsGameplayRunning || _fieldFollow == null)
                return Array.Empty<Rect>();

            var camera = _fieldFollow.Manager;
            if (camera == null || camera.OutputCamera == null || !camera.OutputCamera.orthographic)
                return Array.Empty<Rect>();

            var views = new List<Rect>(2);
            var target = _fieldFollow.Target;
            if (target != null && target.gameObject.activeInHierarchy && target.gameObject.scene == gameObject.scene &&
                target.TryGetComponent<PlayerMatchPresence>(out var presence) && presence.MatchId == matchId &&
                presence.isActiveAndEnabled && presence.Location == MatchPlayerLocation.Field &&
                target.TryGetComponent<IDamageableTarget>(out var health) && health.CurrentHealth > 0 &&
                TryReadFieldCamera(camera, target, out var offset, out float aspect))
            {
                views.Add(FieldRect((Vector2)target.position + offset, camera.FieldOrthographicSize, aspect));
            }

            // Host만 우주선 안에 있어도 Guest가 남아 있는 전장에는 스폰 제한이 필요합니다.
            if (_networkBinding != null)
                _networkBinding.AppendGuestViews(views, camera.FieldOrthographicSize);
            return views;
        }

        internal static bool TryReadFieldCamera(CameraManager camera, Transform player, out Vector2 offset, out float aspect)
        {
            offset = default;
            aspect = 0;
            if (camera == null || camera.OutputCamera == null || !camera.OutputCamera.orthographic ||
                player == null || camera.gameObject.scene != player.gameObject.scene || camera.FieldOrthographicSize <= 0)
                return false;

            // 전술지도와 컷씬은 같은 Camera를 확대하거나 이동시킵니다. 이때는 원래 Field 크기만 적용합니다.
            if (camera.HasOverride || camera.IsBlending)
            {
                var viewport = camera.FieldViewport;
                aspect = Screen.width * viewport.width / Mathf.Max(1f, Screen.height * viewport.height);
            }
            else
            {
                if (camera.ActiveTarget != player) return false;
                offset = camera.transform.position - player.position;
                aspect = camera.OutputCamera.aspect;
            }
            return float.IsFinite(aspect) && aspect > 0 && float.IsFinite(offset.x) && float.IsFinite(offset.y);
        }

        internal static Rect FieldRect(Vector2 center, float halfHeight, float aspect)
        {
            Vector2 half = new Vector2(halfHeight * aspect, halfHeight);
            return new Rect(center - half, half * 2);
        }
    }
}
