using TMPro;
using UnityEngine;
using UnityEngine.UI;
using TeamHJD.Game.Presentation;
using static PlayerTerminalUi;

public sealed partial class PlayerSkillTreePanel
{
    private void StyleStatus()
    {
        _window.anchoredPosition = Vector2.zero;
        var window = _windowBackground;
        var stats = window.Find("Base Stats Region");
        var character = window.Find("Character Region");
        var weapon = window.Find("Weapon Region");
        var rewards = window.Find("Level Rewards Region");
        if (!stats || !character || !weapon || !rewards) return;

        SurfaceAt(window, "Status surface", 6, 6, 1304, 764, Surface).transform.SetAsFirstSibling();
        SurfaceAt(window, "Header divider", 32, 76, 1252, 2, Line);
        var title = window.Find("Status Header").GetComponent<TMP_Text>();
        Format(title, 34, 12, 550, 56, 32, Paper);
        title.fontStyle = FontStyles.Bold;
        var close = window.Find("Close Button").GetComponent<Button>();
        Key(close, 1176, 17, 108, 45, 20);
        close.GetComponentInChildren<TMP_Text>(true).text = "닫기";

        void Panel(Transform area, float x, float y, float width, float height)
        {
            Box(area, x, y, width, height);
            var image = area.GetComponent<Image>();
            image.sprite = null;
            image.color = Line;
            SurfaceAt(area, "Inset", 2, 2, width - 4, height - 4, RowColor).transform.SetAsFirstSibling();
        }
        Panel(character, 32, 96, 280, 266);
        Panel(stats, 32, 380, 280, 360);
        Panel(weapon, 332, 96, 952, 266);
        Panel(rewards, 332, 380, 952, 360);
        Box(character.Find("Character Preview"), 20, 13, 240, 240);
        character.Find("Dash Label").gameObject.SetActive(false);
        character.Find("Dash Value").gameObject.SetActive(false);
        stats.Find("Available Stat Points").gameObject.SetActive(false);
        weapon.Find("Weapon Upgrade Placeholder").gameObject.SetActive(false);

        foreach (var area in new[] { stats, weapon, rewards })
        {
            foreach (var text in area.GetComponentsInChildren<TMP_Text>(true))
            {
                string key = text.name;
                bool heading = key == "Rewards Heading" || key == "Weapon Title" || key == "Level Value";
                text.font = MenuFont;
                text.fontSharedMaterial = MenuFont.material;
                text.margin = Vector4.zero;
                text.characterSpacing = 0;
                text.wordSpacing = -28;
                text.enableAutoSizing = true;
                text.fontSizeMax = heading ? 23 : key == "Claim Reward Label" ? 16 : 18;
                text.fontSizeMin = 11;
                text.color = key == "Level Value" || key == "Reward Level" ? Gold :
                    key == "Experience Value" || key == "Rewards Heading" ? Ready :
                    key.EndsWith(" Label") && key != "Claim Reward Label" ? Quiet : Paper;
                if (key.StartsWith("Base "))
                {
                    int row = key.Contains("공격력") ? 0 : key.Contains("이동속도") ? 1 : 2;
                    bool value = key.EndsWith(" Value");
                    Box(text.transform, value ? 126 : 20, 163 + row * 61, value ? 134 : 104, 44);
                    text.alignment = value ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
                    if (value) SurfaceAt(stats, "Divider", 20, 154 + row * 61, 240, 1, Line);
                }
            }
        }
        var level = stats.Find("Level Value").GetComponent<TMP_Text>();
        var experience = stats.Find("Experience Value").GetComponent<TMP_Text>();
        Box(level.transform, 16, 12, 80, 32);
        Box(experience.transform, 108, 12, 156, 32); // 다섯 자리 경험치도 레벨과 12만큼 띄운다.
        level.alignment = TextAlignmentOptions.Left;
        experience.alignment = TextAlignmentOptions.Right;
        experience.wordSpacing = -65;
        experience.fontSizeMin = 10;
        experience.fontSizeMax = 15;
        Box(stats.Find("Experience Track"), 16, 52, 248, 9);
        Box(stats.Find("Health Label"), 16, 80, 65, 32);
        Box(stats.Find("Health Value"), 83, 80, 181, 32);
        Box(stats.Find("Health Track"), 16, 120, 248, 9);
        Box(weapon.Find("Previous Weapon Button"), 16, 39, 36, 38);
        Box(weapon.Find("Next Weapon Button"), 256, 39, 36, 38);
        Box(weapon.Find("Weapon Title"), 56, 39, 196, 38);
        Box(weapon.Find("Weapon Icon"), 49, 81, 210, 90);
        var magazine = new GameObject("Magazine", typeof(RectTransform), typeof(HorizontalLayoutGroup))
            .GetComponent<HorizontalLayoutGroup>();
        magazine.transform.SetParent(weapon, false);
        Box(magazine.transform, 14, 184, 280, 42);
        magazine.childAlignment = TextAnchor.MiddleCenter;
        magazine.childForceExpandWidth = false; // 잔탄 자릿수가 바뀌어도 라벨과 수치를 한 묶음으로 중앙 정렬
        magazine.childControlWidth = true;
        magazine.spacing = 18;
        foreach (string key in new[] { "Magazine Label", "Magazine Value" })
        {
            var field = weapon.Find(key).GetComponent<TMP_Text>();
            field.alignment = TextAlignmentOptions.Center;
            field.transform.SetParent(magazine.transform, false);
        }
        SurfaceAt(weapon, "Weapon divider", 307, 24, 2, 218, Line);
        for (int i = 0; i < 3; i++)
        {
            var band = SurfaceAt(weapon, "Specification", 324, 35 + 66 * i, 606, 56, Surface);
            band.transform.SetSiblingIndex(1);
        }
        foreach (Transform item in weapon)
        {
            if (!item.name.StartsWith("Weapon ") || !item.TryGetComponent<TMP_Text>(out var text) ||
                !(item.name.EndsWith(" Label") || item.name.EndsWith(" Value"))) continue;
            bool value = item.name.EndsWith(" Value");
            var position = ((RectTransform)item).anchoredPosition;
            int cell = Mathf.RoundToInt((70 - position.y) / 50) * 2 + (position.x > 150 ? 1 : 0);
            Box(item, 340 + cell % 2 * 302 + (value ? 130 : 0), 35 + cell / 2 * 66, value ? 140 : 130, 56);
            text.alignment = value ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
        }
        foreach (var button in rewards.GetComponentsInChildren<Button>(true))
            MissionUiArt.SkinButton(button);
        SurfaceAt(rewards, "Rewards divider", 28, 56, 896, 1, Line);
    }
}
