using UnityEngine;
using UnityEngine.UI;

/// <summary>미니맵 클릭을 월드 사격으로 전달하지 않습니다. 원 바깥의 여백은 통과시킵니다.</summary>
public sealed class LocalMinimapGraphic : RawImage
{
    public override bool Raycast(Vector2 screen, Camera eventCamera)
    {
        if (!base.Raycast(screen, eventCamera) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, eventCamera, out var local))
            return false;

        Rect rect = rectTransform.rect;
        Vector2 offset = local - rect.center;
        return offset.sqrMagnitude <= rect.width * rect.width * .25f;
    }
}
