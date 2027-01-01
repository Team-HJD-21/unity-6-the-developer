using System;
using System.Collections.Generic;
using System.IO;

namespace TeamHJD.Game.Contracts
{
    /// <summary>이번 출격에 사용할 액티브 스킬 수준, 후보 네 칸과 Q/E의 사본입니다.</summary>
    public sealed class MatchSkillLoadout
    {
        public const int CandidateCount = 4;
        public const int MaximumSkills = 32;
        public IReadOnlyList<byte> Levels { get; }
        public IReadOnlyList<byte> Candidates { get; }
        public byte Q { get; }
        public byte E { get; }

        public MatchSkillLoadout(byte[] levels, byte[] candidates, byte q, byte e)
        {
            if (levels == null || levels.Length < 2 || levels.Length > MaximumSkills || levels[0] != 0 ||
                candidates == null || candidates.Length != CandidateCount)
                throw new ArgumentException("Invalid skill loadout size.");
            uint seen = 0;
            foreach (byte skill in candidates)
            {
                if (skill == 0) continue;
                if (skill >= levels.Length || levels[skill] == 0 || (seen & (1u << skill)) != 0)
                    throw new ArgumentException("Invalid skill candidate.");
                seen |= 1u << skill;
            }
            if (q >= levels.Length || e >= levels.Length || (q != 0 && (seen & (1u << q)) == 0) ||
                (e != 0 && (seen & (1u << e)) == 0) || (q != 0 && q == e))
                throw new ArgumentException("Invalid equipped skill.");
            Levels = Array.AsReadOnly((byte[])levels.Clone());
            Candidates = Array.AsReadOnly((byte[])candidates.Clone());
            Q = q;
            E = e;
        }

        public int Level(int skill) => (uint)skill < Levels.Count ? Levels[skill] : 0;

        public void Write(BinaryWriter writer)
        {
            writer.Write((byte)Levels.Count);
            foreach (byte level in Levels) writer.Write(level);
            foreach (byte candidate in Candidates) writer.Write(candidate);
            writer.Write(Q);
            writer.Write(E);
        }

        public static MatchSkillLoadout Read(BinaryReader reader)
        {
            int count = reader.ReadByte();
            if (count < 2 || count > MaximumSkills) throw new FormatException("Invalid skill count.");
            return new MatchSkillLoadout(reader.ReadBytes(count), reader.ReadBytes(CandidateCount),
                reader.ReadByte(), reader.ReadByte());
        }
    }
}
