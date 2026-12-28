using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>레벨 보상의 토큰 지급 규칙과 중복 지급 기록입니다.</summary>
public static class PlayerLevelTokenRewards
{
    public static bool HasSkill(int level) => level >= 2;
    public static bool HasWeapon(int level) => level >= 2 && (level % 10 == 0 || level % 20 == 5);
    public static string Describe(int level) => "스킬 토큰 +1" + (HasWeapon(level) ? " · 무기 토큰 +1" : "");
    internal sealed class Ledger
    {
        private readonly HashSet<int> _received = new();
        private int _legacyThrough = 1, _legacyTokens;
        public int Total => _legacyTokens + _received.Count;
        public int Grant(int achieved, Func<int, bool> claimed, bool skill, bool allSkillLevels = false)
        {
            int granted = 0;
            for (int level = Math.Max(2, _legacyThrough + 1); level <= achieved; level++)
                if (Eligible(level, skill, allSkillLevels) && claimed(level) && _received.Add(level)) granted++;
            return granted;
        }
        public static Ledger Legacy(int through, int tokens) => new() { _legacyThrough = through, _legacyTokens = tokens };
        public Ledger Clone()
        {
            var copy = Legacy(_legacyThrough, _legacyTokens);
            copy._received.UnionWith(_received); return copy;
        }
        public void Write(BinaryWriter writer)
        {
            writer.Write(_legacyThrough); writer.Write(_legacyTokens); writer.Write(_received.Count);
            foreach (int level in _received.OrderBy(level => level)) writer.Write(level);
        }
        public static Ledger Read(BinaryReader reader, int maximum, bool skill, bool allSkillLevels = false)
        {
            int through = reader.ReadInt32(), tokens = reader.ReadInt32(), count = reader.ReadInt32();
            if (through < 1 || through > maximum || tokens < 0 || tokens > 100000 || count < 0 || count > 1000)
                throw new InvalidDataException("Invalid level token history.");
            var result = Legacy(through, tokens);
            for (int i = 0; i < count; i++)
            {
                int level = reader.ReadInt32();
                if (level <= through || level > maximum || !Eligible(level, skill, allSkillLevels) || !result._received.Add(level))
                    throw new InvalidDataException("Invalid or duplicated token reward level.");
            }
            return result;
        }
        // 이전 체크포인트는 토큰을 지급하던 지정 레벨만 허용합니다.
        private static bool Eligible(int level, bool skill, bool allSkillLevels) =>
            skill ? HasSkill(level) && (allSkillLevels || level % 10 == 0 || level % 20 == 15) : HasWeapon(level);
    }
}
