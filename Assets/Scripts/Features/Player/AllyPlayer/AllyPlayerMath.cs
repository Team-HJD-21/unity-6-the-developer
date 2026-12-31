using UnityEngine;

/// <summary>Ally의 판단과 행동에서 사용하는 좌표를 검증합니다.</summary>
internal static class AllyPlayerMath
{
    internal static bool IsFinite(Vector2 point) => float.IsFinite(point.x) && float.IsFinite(point.y);
}
