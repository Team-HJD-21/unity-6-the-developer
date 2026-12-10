using System;
using UnityEngine;

namespace TeamHJD.Game.Presentation
{
    public readonly struct AudioVolumeState
    {
        public readonly float Master, Music, Effects;
        public readonly bool MasterMuted, MusicMuted, EffectsMuted;
        public float MasterOutput => MasterMuted ? 0 : Master;
        public float MusicOutput => MusicMuted ? 0 : Music;
        public float EffectsOutput => EffectsMuted ? 0 : Effects;
        public bool IsMusicSilent => MasterOutput <= 0 || MusicOutput <= 0;
        public bool AreEffectsSilent => MasterOutput <= 0 || EffectsOutput <= 0;

        public AudioVolumeState(float master, float music, float effects, bool masterMuted = false,
            bool musicMuted = false, bool effectsMuted = false)
        {
            Master = GameAudioSettings.Sanitize(master);
            Music = GameAudioSettings.Sanitize(music);
            Effects = GameAudioSettings.Sanitize(effects);
            MasterMuted = masterMuted;
            MusicMuted = musicMuted;
            EffectsMuted = effectsMuted;
        }
    }

    /// <summary>로컬 출력 설정. 미리듣기와 저장을 분리하고 게임 Save/네트워크 상태를 변경하지 않습니다.</summary>
    public sealed class GameAudioSettings
    {
        public const string MasterKey = "CBC.Audio.Master", MusicKey = "CBC.Audio.Music", EffectsKey = "CBC.Audio.Effects";
        public const string MasterMuteKey = "CBC.Audio.MasterMuted", MusicMuteKey = "CBC.Audio.MusicMuted",
            EffectsMuteKey = "CBC.Audio.EffectsMuted";
        public AudioVolumeState Values { get; private set; }
        public event Action<AudioVolumeState> Changed;
        public GameAudioSettings(bool loadSaved = true) => Values = loadSaved
            ? new AudioVolumeState(PlayerPrefs.GetFloat(MasterKey, 1), PlayerPrefs.GetFloat(MusicKey, 1), PlayerPrefs.GetFloat(EffectsKey, 1),
                PlayerPrefs.GetInt(MasterMuteKey, 0) != 0, PlayerPrefs.GetInt(MusicMuteKey, 0) != 0, PlayerPrefs.GetInt(EffectsMuteKey, 0) != 0)
            : new AudioVolumeState(1, 1, 1);
        public static float Sanitize(float value) => float.IsFinite(value) ? Mathf.Round(Mathf.Clamp01(value) * 100) / 100 : 1;
        public static float Decibels(float value) => value <= 0 ? -80 : Mathf.Clamp(20 * Mathf.Log10(Sanitize(value)), -80, 0);
        public void Set(float master, float music, float effects) =>
            Restore(new AudioVolumeState(master, music, effects, Values.MasterMuted, Values.MusicMuted, Values.EffectsMuted));

        public void SetMute(bool master, bool music, bool effects) =>
            Restore(new AudioVolumeState(Values.Master, Values.Music, Values.Effects, master, music, effects));

        public void Restore(AudioVolumeState state)
        {
            if (Values.Master == state.Master && Values.Music == state.Music && Values.Effects == state.Effects &&
                Values.MasterMuted == state.MasterMuted && Values.MusicMuted == state.MusicMuted &&
                Values.EffectsMuted == state.EffectsMuted) return;
            Values = state;
            Changed?.Invoke(state);
        }
        public void Save()
        {
            PlayerPrefs.SetFloat(MasterKey, Values.Master); PlayerPrefs.SetFloat(MusicKey, Values.Music);
            PlayerPrefs.SetFloat(EffectsKey, Values.Effects);
            PlayerPrefs.SetInt(MasterMuteKey, Values.MasterMuted ? 1 : 0);
            PlayerPrefs.SetInt(MusicMuteKey, Values.MusicMuted ? 1 : 0);
            PlayerPrefs.SetInt(EffectsMuteKey, Values.EffectsMuted ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
