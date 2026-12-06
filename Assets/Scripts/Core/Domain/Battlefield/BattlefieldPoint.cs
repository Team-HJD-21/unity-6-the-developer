// 엔진 좌표와 분리된 전장 평면의 2차원 위치 값입니다.

using System;

namespace TeamHJD.Game.Domain
{
    public readonly struct BattlefieldPoint : IEquatable<BattlefieldPoint>
    {
        public double X { get; }
        public double Y { get; }

        public BattlefieldPoint(double x, double y)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) throw new ArgumentOutOfRangeException(nameof(x));
            if (double.IsNaN(y) || double.IsInfinity(y)) throw new ArgumentOutOfRangeException(nameof(y));
            X = x;
            Y = y;
        }

        /// <summary>전장 XY 평면에서 두 점 사이 직선거리의 제곱을 반환합니다.</summary>
        public static double DistanceSquared(BattlefieldPoint from, BattlefieldPoint to)
        {
            double deltaX = from.X - to.X;
            double deltaY = from.Y - to.Y;
            return deltaX * deltaX + deltaY * deltaY;
        }

        /// <summary>이 점에서 다른 점까지 직선거리의 제곱을 반환합니다.</summary>
        public double DistanceSquaredTo(BattlefieldPoint other) => DistanceSquared(this, other);

        public bool Equals(BattlefieldPoint other) => X.Equals(other.X) && Y.Equals(other.Y);
        public override bool Equals(object obj) => obj is BattlefieldPoint other && Equals(other);
        public override int GetHashCode() => unchecked((X.GetHashCode() * 397) ^ Y.GetHashCode());
        public static bool operator ==(BattlefieldPoint left, BattlefieldPoint right) => left.Equals(right);
        public static bool operator !=(BattlefieldPoint left, BattlefieldPoint right) => !left.Equals(right);
    }
}
