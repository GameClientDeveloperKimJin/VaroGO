using System;
using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// Assets/06_Sound 아래 사운드 클립 목록 (파일 이름 → 클립). Assets/Resources/SoundBank.asset 한 개.
    /// 직접 고치지 않는다 — 06_Sound에 파일을 넣으면 에디터가 자동으로 다시 만든다 (SoundBankBuilder). 수동: 메뉴 Tools/Sound/Rebuild SoundBank.
    /// 이름 규칙: 파일명(확장자 제외)이 곧 사운드 이름. 이름 끝의 번호(_01, 1)는 변형으로 묶여 랜덤으로 나온다.
    ///   예) sfx_s1_thorn_struggle1·2·3 → "sfx_s1_thorn_struggle" 로 요청하면 셋 중 하나
    /// </summary>
    public sealed class SoundBank : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public string name;       // 묶음 이름 (번호 뗀 것)
            public AudioClip[] clips; // 변형들 (번호 순)
        }

        public Entry[] entries = new Entry[0];

        Dictionary<string, AudioClip[]> map;

        public AudioClip[] Find(string name)
        {
            if (map == null)
            {
                map = new Dictionary<string, AudioClip[]>(entries.Length * 2);
                foreach (var e in entries)
                {
                    if (string.IsNullOrEmpty(e.name) || e.clips == null) continue;
                    map[e.name] = e.clips;
                    // 클립 이름 그대로(번호 포함)로도 찾을 수 있게
                    foreach (var c in e.clips)
                        if (c != null && !map.ContainsKey(c.name)) map[c.name] = new[] { c };
                }
            }
            return map.TryGetValue(name, out var list) ? list : null;
        }

        void OnEnable() => map = null;

        /// <summary>파일 이름에서 변형 번호를 뗀 묶음 이름. "a_b_01" → "a_b", "a_b2" → "a_b"</summary>
        public static string GroupName(string clipName)
        {
            int end = clipName.Length;
            int i = end;
            while (i > 0 && char.IsDigit(clipName[i - 1])) i--;
            if (i == end || i == 0 || end - i > 2) return clipName; // 번호 없음 / 숫자만 / 세 자리 이상은 이름의 일부
            if (i > 0 && clipName[i - 1] == '_') i--;
            return i > 0 ? clipName.Substring(0, i) : clipName;
        }
    }
}
