using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>훈련 대사와 조작 안내를 한 번 읽고 문구 ID로 조회합니다.</summary>
internal static class PlayerTutorialText
{
    private static readonly Dictionary<string, (string Speaker, string Text)> Lines = Load();

    internal static string Get(string id, params object[] args)
    {
        string text = Lines[id].Text;
        return args.Length == 0 ? text : string.Format(text, args);
    }

    internal static (string Speaker, string Text) Dialogue(string id)
    {
        var line = Lines[id];
        return (line.Speaker, string.Format(line.Text, PlayerTutorialCapture.HoldSeconds));
    }

    private static Dictionary<string, (string, string)> Load()
    {
        var result = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        var csv = Resources.Load<TextAsset>("PlayerTutorial");
        if (csv == null) throw new InvalidDataException("PlayerTutorial.csv 파일이 없습니다.");
        using var reader = new StringReader(csv.text.TrimStart('\uFEFF'));
        if (reader.ReadLine() != "id,speaker,text") throw new InvalidDataException("튜토리얼 CSV 열 이름을 확인하세요.");
        // 앞 두 열은 고정 식별자입니다. 마지막 열만 쉼표·따옴표를 허용하며 줄바꿈은 \n으로 적습니다.
        while (reader.ReadLine() is string row)
        {
            if (string.IsNullOrWhiteSpace(row)) continue;
            int first = row.IndexOf(',');
            int second = row.IndexOf(',', first + 1);
            if (first <= 0 || second <= first || second == row.Length - 1)
                throw new InvalidDataException($"잘못된 튜토리얼 문구 행입니다. {row}");
            string id = row.Substring(0, first);
            string speaker = row.Substring(first + 1, second - first - 1);
            string text = row.Substring(second + 1);
            if (text[0] == '"')
            {
                if (text.Length < 2 || text[^1] != '"') throw new InvalidDataException($"닫히지 않은 문구입니다. {id}");
                text = text.Substring(1, text.Length - 2).Replace("\"\"", "\"");
            }
            if (!result.TryAdd(id, (speaker, text.Replace("\\n", "\n"))))
                throw new InvalidDataException($"중복된 튜토리얼 문구입니다. {id}");
        }
        return result;
    }
}
