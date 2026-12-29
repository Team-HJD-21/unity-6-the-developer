using System;
using UnityEngine;

/// <summary>서버의 필드 시각에서 마력 폭풍 본체와 순간이동 잔상의 자세를 함께 읽는다.</summary>
internal readonly struct GoblinMageStormVisual
{
    // 상수와 공통 식별자
    private const int StormColumns = 19;
    private const int BlinkColumns = 6;
    private const double BlinkDuration = .24d;
    // 128px 셀 좌상단 기준 보석 중심. 우측과 뒷면은 중앙 축을 기준으로 반전한다.
    private static readonly Vector2[] FrontTips =
    {
        new(56,58), new(54,59), new(52,55), new(53,45), new(53,39),
        new(53,38), new(53,38), new(53,39), new(52,40), new(54,39), new(56,35), new(58,37), new(54,49)
    };
    private static readonly Vector2[] SideTips =
    {
        new(55,58), new(54,59), new(52,55), new(53,45), new(53,37),
        new(54,37), new(54,37), new(53,38), new(53,38), new(54,37), new(56,34), new(58,37), new(54,49)
    };

    // 현재 프레임의 표시 정보
    internal readonly Sprite Body;
    internal readonly Sprite Departure;
    internal readonly Vector2 Origin;
    internal readonly Vector2 Staff;
    internal readonly float Time;
    internal readonly float Lift;
    internal readonly float Impact;
    internal readonly bool Resting;

    // 모션 프레임 계산
    /// <summary>조준 방향에 해당하는 네 방향 시트의 행을 구한다.</summary>
    internal static byte DirectionRow(Vector2 aim)
    {
        if (Mathf.Abs(aim.x) > Mathf.Abs(aim.y)) return (byte)(aim.x < 0f ? 1 : 2);
        return (byte)(aim.y > 0f ? 3 : 0);
    }

    /// <summary>현재 시각과 주문 상태로 본체와 잔상, 지팡이 끝의 위치를 정한다.</summary>
    internal GoblinMageStormVisual(GoblinMageBossAbility.Orbit orbit, GoblinMageBossAbility.MageCirclePatternState circles,
        double now, Sprite[] stormFrames, Sprite[] blinkFrames)
    {
        this = default;
        double blink = now - circles.StartedAt;
        if (circles.Blink && circles.Announced == 1 &&
            blink >= 0d && blink < BlinkDuration && blinkFrames?.Length == BlinkColumns * 4)
        {
            int step = Math.Min(BlinkColumns - 1, (int)(blink * BlinkColumns / BlinkDuration));
            Departure = blinkFrames[circles.BlinkSourceRow * BlinkColumns + step];
            Body = blinkFrames[circles.BlinkArrivalRow * BlinkColumns + BlinkColumns - 1 - step];
            Origin = circles.Position(0);
            return;
        }

        if (!orbit.Storm || stormFrames?.Length != StormColumns * 4) return;
        double elapsed = orbit.StormImpactAt > 0d
            ? 4d + (now - orbit.StormImpactAt)
            : Math.Min(now - orbit.StartedAt, 3.2d);
        if (elapsed < 0d || elapsed >= 4d + GoblinMageBossAbility.StormRecovery) return;
        Time = (float)elapsed;
        int frame = FrameAt(Time);
        int row = orbit.StormRow;
        Body = stormFrames[row * StormColumns + frame];
        if (Body == null) return;
        Resting = frame >= 13;
        Lift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.33f, .76f, Time)) *
               (1f - Mathf.InverseLerp(3.89f, 4.12f, Time));
        if (Resting)
        {
            Impact = Mathf.Clamp01((Time - 4f) / .48f);
            Staff = new Vector2(row >= 2 ? .11f : -.11f, 0f);
            return;
        }
        Vector2 pixel = (row is 1 or 2 ? SideTips : FrontTips)[frame];
        if (row >= 2) pixel.x = 128f - pixel.x;
        Staff = (new Vector2(pixel.x + .5f, 127.5f - pixel.y) - Body.pivot) / Body.pixelsPerUnit;
    }

    /// <summary>시전 경과 시간에 해당하는 모션 프레임을 구한다.</summary>
    private static int FrameAt(float time)
    {
        if (time < 1.2f)
            return time switch { < .14f => 0, < .33f => 1, < .53f => 2, < .76f => 3, _ => 4 };
        if (time < 3.21f)
            return ((time - 1.2f) % .67f) switch { < .17f => 5, < .34f => 6, < .51f => 7, _ => 8 };
        return time switch
        {
            < 3.45f => 9, < 3.70f => 10, < 3.89f => 11, < 4f => 12,
            < 4.14f => 13, < 4.35f => 14, < 4.77f => 15, < 5.15f => 16, < 5.38f => 17, _ => 18
        };
    }
}
