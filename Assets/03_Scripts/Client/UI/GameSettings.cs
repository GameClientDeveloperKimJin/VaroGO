using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace VaroGO.Client
{
    /// <summary>
    /// 옵션 창 설정값 (이 PC에만 저장, PlayerPrefs). 2026-11-29 옵션 통합(타이틀·인게임 같은 창).
    /// - 배경음·효과음 0~100: 아직 배경음/효과음 믹서가 없어 값만 저장한다. 오디오 담당이 BgmVolume01/SfxVolume01을 읽어 쓰면 된다.
    /// - 언어: 아직 번역 시스템이 없어 값만 저장한다.
    /// - 마우스 감도: PlayerCameraController가 튜닝 값에 곱한다 (1 = 튜닝 그대로).
    /// - 조작키: 플레이어 입력(PlayerInput.inputactions)의 바꾼 키를 JSON으로 저장. PlayerInputReader가 시작할 때와 바뀔 때 적용한다.
    /// </summary>
    public static class GameSettings
    {
        const string KeyBgm = "settings.bgm";
        const string KeySfx = "settings.sfx";
        const string KeyLanguage = "settings.language";
        const string KeyMouse = "settings.mouseSensitivity";
        const string KeyBindings = "settings.bindings";

        public const int DefaultBgm = 80, DefaultSfx = 60;
        public const float DefaultMouse = 1f, MinMouse = 0.2f, MaxMouse = 3f;

        public static readonly string[] Languages = { "한국어", "English" };

        public static event Action Changed;
        public static event Action BindingsChanged;

        public static int BgmVolume
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(KeyBgm, DefaultBgm), 0, 100);
            set { PlayerPrefs.SetInt(KeyBgm, Mathf.Clamp(value, 0, 100)); PlayerPrefs.Save(); Changed?.Invoke(); }
        }

        public static int SfxVolume
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(KeySfx, DefaultSfx), 0, 100);
            set { PlayerPrefs.SetInt(KeySfx, Mathf.Clamp(value, 0, 100)); PlayerPrefs.Save(); Changed?.Invoke(); }
        }

        public static float BgmVolume01 => BgmVolume / 100f;
        public static float SfxVolume01 => SfxVolume / 100f;

        // Languages 인덱스
        public static int Language
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(KeyLanguage, 0), 0, Languages.Length - 1);
            set { PlayerPrefs.SetInt(KeyLanguage, Mathf.Clamp(value, 0, Languages.Length - 1)); PlayerPrefs.Save(); Changed?.Invoke(); }
        }

        public static float MouseSensitivity
        {
            get => Mathf.Clamp(PlayerPrefs.GetFloat(KeyMouse, DefaultMouse), MinMouse, MaxMouse);
            set { PlayerPrefs.SetFloat(KeyMouse, Mathf.Clamp(value, MinMouse, MaxMouse)); PlayerPrefs.Save(); Changed?.Invoke(); }
        }

        // ---------- 조작키 ----------

        public static string BindingsJson => PlayerPrefs.GetString(KeyBindings, "");

        public static void ApplyBindings(InputActionMap map)
        {
            if (map == null) return;
            map.RemoveAllBindingOverrides();
            string json = BindingsJson;
            if (!string.IsNullOrEmpty(json)) map.LoadBindingOverridesFromJson(json);
        }

        public static void SaveBindings(InputActionMap map)
        {
            PlayerPrefs.SetString(KeyBindings, map != null ? map.SaveBindingOverridesAsJson() : "");
            PlayerPrefs.Save();
            BindingsChanged?.Invoke();
        }

        public static void ResetBindings()
        {
            PlayerPrefs.DeleteKey(KeyBindings);
            PlayerPrefs.Save();
            BindingsChanged?.Invoke();
        }

        // 사운드 기본값 (배경음·효과음·언어). 음성 설정은 VoiceSettings가 따로 가진다
        public static void ResetSound()
        {
            PlayerPrefs.DeleteKey(KeyBgm);
            PlayerPrefs.DeleteKey(KeySfx);
            PlayerPrefs.DeleteKey(KeyLanguage);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }
    }
}
