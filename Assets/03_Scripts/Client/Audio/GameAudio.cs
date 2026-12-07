using System;
using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    public enum AudioKind { Sfx, Bgm }

    /// <summary>
    /// 사운드 재생 창구. 클립은 Assets/06_Sound 의 파일 이름으로 찾는다 (SoundBank).
    ///  - 효과음: Play2D / PlayAt. 파일이 아직 없으면 fallback(임시음)을 대신 낸다.
    ///  - 루프(환경음·배경음·타는 중 소리): Loop(...) → AudioLoop 로 볼륨·정지를 조절.
    /// 볼륨은 옵션 창 값(GameSettings.SfxVolume01 / BgmVolume01)이 항상 곱해진다. 화면에 깔리는 환경음(바람·새 등)은 Bgm = 배경음 슬라이더를 따른다. 로컬 재생 — 동기화하지 않는다.
    /// </summary>
    public static class GameAudio
    {
        const string BankResource = "SoundBank";

        static SoundBank bank;
        static bool bankTried;
        static readonly Dictionary<string, int> lastIndex = new();
        static readonly HashSet<string> missingLogged = new();

        // ---------- 클립 찾기 ----------

        static SoundBank Bank
        {
            get
            {
                if (bank == null && !bankTried)
                {
                    bankTried = true;
                    bank = Resources.Load<SoundBank>(BankResource);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    if (bank == null) Debug.LogWarning("[Audio] Resources/SoundBank.asset 이 없다. 메뉴 Tools/Sound/Rebuild SoundBank 를 실행한다.");
#endif
                }
                return bank;
            }
        }

        /// <summary>이름으로 클립을 찾는다. 변형이 여러 개면 직전과 다른 것을 골라 준다. 없으면 null.</summary>
        public static AudioClip Get(string name)
        {
            var list = Bank != null ? Bank.Find(name) : null;
            if (list == null || list.Length == 0)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (missingLogged.Add(name)) Debug.Log($"[Audio] 사운드 없음: {name} (임시음 사용)");
#endif
                return null;
            }
            if (list.Length == 1) return list[0];
            lastIndex.TryGetValue(name, out int last);
            int i = UnityEngine.Random.Range(0, list.Length);
            if (i == last) i = (i + 1) % list.Length;
            lastIndex[name] = i;
            return list[i];
        }

        public static bool Has(string name) => Bank != null && Bank.Find(name) != null;

        /// <summary>파일이 있으면 그 클립, 없으면 fallback</summary>
        public static AudioClip Or(string name, AudioClip fallback) => Get(name) ?? fallback;

        public static float Volume(AudioKind kind) => kind == AudioKind.Bgm ? GameSettings.BgmVolume01 : GameSettings.SfxVolume01;

        // ---------- 한 번 재생 ----------

        /// <summary>화면 소리(위치 없음)</summary>
        public static bool Play2D(string name, float volume = 1f, float pitch = 1f, AudioClip fallback = null)
        {
            var clip = Get(name) ?? fallback;
            if (clip == null) return false;
            var src = Host.Take(false);
            src.clip = clip;
            src.volume = Mathf.Clamp01(volume * Volume(AudioKind.Sfx));
            src.pitch = pitch;
            src.spatialBlend = 0f;
            src.Play();
            return true;
        }

        /// <summary>그 자리에서 나는 소리 (거리에 따라 작아짐)</summary>
        public static bool PlayAt(string name, Vector3 position, float volume = 1f, float pitch = 1f, AudioClip fallback = null, float minDistance = 4f, float maxDistance = 45f)
        {
            var clip = Get(name) ?? fallback;
            if (clip == null) return false;
            var src = Host.Take(true);
            src.transform.position = position;
            src.clip = clip;
            src.volume = Mathf.Clamp01(volume * Volume(AudioKind.Sfx));
            src.pitch = pitch;
            src.spatialBlend = 1f;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.Play();
            return true;
        }

        // 같은 주인이 interval 안에 또 부르면 무시 (매 프레임·반복 호출 방지)
        static readonly Dictionary<object, float> nextAllowed = new();

        public static bool PlayAtEvery(object owner, float interval, string name, Vector3 position, float volume = 1f, float pitch = 1f, AudioClip fallback = null)
        {
            float now = Time.unscaledTime;
            if (nextAllowed.TryGetValue(owner, out float t) && now < t) return false;
            nextAllowed[owner] = now + interval;
            return PlayAt(name, position, volume, pitch, fallback);
        }

        // ---------- 루프 ----------

        /// <summary>반복 재생을 시작한다. 반환된 AudioLoop 로 볼륨·정지를 조절한다. 클립이 없으면 null.</summary>
        public static AudioLoop Loop(string name, AudioKind kind, float volume, float fadeIn = 0.5f, bool loop = true, Func<Vector3> position = null, float minDistance = 4f, float maxDistance = 45f)
        {
            var clip = Get(name);
            if (clip == null) return null;
            var src = Host.TakeDedicated(position != null);
            src.clip = clip;
            src.loop = loop;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.spatialBlend = position != null ? 1f : 0f;
            src.pitch = 1f;
            var l = new AudioLoop(src, kind, position, fadeIn);
            l.SetVolume(volume);
            src.volume = 0f;
            src.Play();
            Host.Register(l);
            return l;
        }

        // ---------- 소리 발생기(내부) ----------

        static AudioHost host;
        static AudioHost Host
        {
            get
            {
                if (host == null)
                {
                    var go = new GameObject("GameAudio (sound)");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    host = go.AddComponent<AudioHost>();
                }
                return host;
            }
        }

        sealed class AudioHost : MonoBehaviour
        {
            readonly List<AudioSource> pool2D = new(), pool3D = new();
            readonly List<AudioLoop> loops = new();

            public AudioSource Take(bool spatial)
            {
                var pool = spatial ? pool3D : pool2D;
                foreach (var s in pool)
                    if (s != null && !s.isPlaying) return Reset(s);
                if (pool.Count < 32) { var n = Make(spatial); pool.Add(n); return Reset(n); }
                // 다 쓰는 중이면 가장 오래된 것 재사용
                return Reset(pool[0]);
            }

            public AudioSource TakeDedicated(bool spatial) => Make(spatial);

            AudioSource Make(bool spatial)
            {
                var go = new GameObject(spatial ? "sfx3D" : "sfx2D");
                go.transform.SetParent(transform, false);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.rolloffMode = spatial ? AudioRolloffMode.Linear : AudioRolloffMode.Logarithmic; // 선형: 최대 거리에서 완전히 안 들림
                s.dopplerLevel = 0f;
                s.spatialBlend = spatial ? 1f : 0f;
                return s;
            }

            static AudioSource Reset(AudioSource s)
            {
                s.Stop();
                s.loop = false;
                return s;
            }

            public void Register(AudioLoop l) => loops.Add(l);

            void Update()
            {
                for (int i = loops.Count - 1; i >= 0; i--)
                {
                    var l = loops[i];
                    if (!l.Tick(Time.unscaledDeltaTime))
                    {
                        l.Release();
                        loops.RemoveAt(i);
                    }
                }
            }
        }

        /// <summary>반복 재생 중인 소리 하나</summary>
        public sealed class AudioLoop
        {
            readonly AudioSource src;
            readonly AudioKind kind;
            readonly Func<Vector3> position;
            readonly float defaultFade;
            float target, fadeTime;
            bool stopping;

            internal AudioLoop(AudioSource src, AudioKind kind, Func<Vector3> position, float fade)
            {
                this.src = src; this.kind = kind; this.position = position; defaultFade = fadeTime = Mathf.Max(0.01f, fade);
            }

            public bool IsPlaying => src != null && src.isPlaying && !stopping;
            public float Target => target;
            /// <summary>지금 실제로 들리는 볼륨(옵션 음량 곱하기 전이 아니라 소스 값)</summary>
            public float Level => src != null ? src.volume : 0f;

            /// <summary>목표 볼륨 (0~1, 옵션 볼륨 곱하기 전). 서서히 따라간다</summary>
            public void SetVolume(float v, float fade = -1f)
            {
                if (stopping) return;
                target = Mathf.Clamp01(v);
                fadeTime = fade > 0f ? fade : defaultFade;
            }

            public void SetPitch(float p) { if (src != null) src.pitch = p; }

            /// <summary>서서히 줄이고 정지한다</summary>
            public void Stop(float fade = 0.5f)
            {
                stopping = true;
                target = 0f;
                fadeTime = Mathf.Max(0.01f, fade);
            }

            internal bool Tick(float dt)
            {
                if (src == null) return false;
                if (position != null) src.transform.position = position();
                float goal = target * Volume(kind);
                src.volume = Mathf.MoveTowards(src.volume, goal, dt / fadeTime);
                if (stopping && src.volume <= 0.001f) return false;
                if (!src.loop && !src.isPlaying && src.time == 0f) return false; // 한 번 재생이 끝남
                return true;
            }

            internal void Release()
            {
                if (src == null) return;
                src.Stop();
                UnityEngine.Object.Destroy(src.gameObject);
            }
        }
    }
}
