using System;
using System.Collections.Generic;
using UnityEngine;

namespace TeamHJD.Game.Presentation
{
    /// <summary>화면 전환 동안 HUD 표시만 보류합니다. 게임 상태·알림 수명·입력 권한은 변경하지 않습니다.</summary>
    public static class HudPresentationVisibility
    {
        private static readonly HashSet<Scope> Scopes = new();
        private static readonly HashSet<Scope> WorldFeedbackScopes = new();
        public static bool IsSuppressed => Scopes.Count > 0;
        public static bool IsWorldFeedbackSuppressed => IsSuppressed || WorldFeedbackScopes.Count > 0;

        public static IDisposable Suppress() => new Scope(Scopes);

        /// <summary>전술 화면에 들어갈 때 일반 공격의 화면 공간 효과를 보류합니다.</summary>
        public static IDisposable SuppressWorldFeedback() => new Scope(WorldFeedbackScopes);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() { Scopes.Clear(); WorldFeedbackScopes.Clear(); }

        private sealed class Scope : IDisposable
        {
            private readonly HashSet<Scope> _owners;
            public Scope(HashSet<Scope> owners) { _owners = owners; owners.Add(this); }
            public void Dispose() => _owners.Remove(this);
        }
    }
}
