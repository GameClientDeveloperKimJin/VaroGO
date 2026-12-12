using UnityEngine;

namespace VaroGO.Client.Voice
{
    /// <summary>
    /// 음성 설정 저장값 (이 PC에만 저장, PlayerPrefs). 마이크 켜짐·장치는 IVoiceChat에 넘기고,
    /// 상대 음성 볼륨은 클라가 상대 AudioSource에 직접 곱한다 (거리 감쇠 곡선 위에 곱해짐).
    /// </summary>
    public static class VoiceSettings
    {
        const string KeyMic = "voice.micEnabled";
        const string KeyDevice = "voice.micDevice";
        const string KeyVolume = "voice.partnerVolumePercent";
        const string KeyOldVolume = "voice.partnerVolume"; // 0~100만 되던 때의 저장값

        // 설계서는 0~100(기본 80)이었으나 "목소리가 작다"는 유저 피드백으로 확장. 100 = 원본 크기, 초과 = 증폭
        public const int MaxPartnerVolume = 200;
        public const int DefaultPartnerVolume = 160;

        public static bool MicEnabled
        {
            get => PlayerPrefs.GetInt(KeyMic, 1) == 1;
            set { PlayerPrefs.SetInt(KeyMic, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        // "" = 기본 장치
        public static string MicDevice
        {
            get => PlayerPrefs.GetString(KeyDevice, "");
            set { PlayerPrefs.SetString(KeyDevice, value ?? ""); PlayerPrefs.Save(); }
        }

        // 0~200 (%). 예전 저장값은 슬라이더 위치가 유지되도록 2배로 읽는다
        public static int PartnerVolume
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(KeyVolume,
                PlayerPrefs.GetInt(KeyOldVolume, DefaultPartnerVolume / 2) * 2), 0, MaxPartnerVolume);
            set { PlayerPrefs.SetInt(KeyVolume, Mathf.Clamp(value, 0, MaxPartnerVolume)); PlayerPrefs.Save(); }
        }
    }
}
