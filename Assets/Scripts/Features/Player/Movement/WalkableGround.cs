using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 플레이어가 걸을 수 있는 타일맵에 붙입니다. 육지와 다리 상판을 함께 지정하면
/// 두 타일맵에 걸친 발도 지지합니다. 설치물의 지면이나 난간 충돌은 바꾸지 않습니다.
/// </summary>
[DisallowMultipleComponent, RequireComponent(typeof(Tilemap))]
public sealed class WalkableGround : MonoBehaviour
{
}
