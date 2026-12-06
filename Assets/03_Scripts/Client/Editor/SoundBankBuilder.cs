using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    /// <summary>
    /// Assets/06_Sound 아래 오디오 파일 → Assets/Resources/SoundBank.asset 자동 정리.
    ///  - 06_Sound에 파일을 넣거나 바꾸면 자동으로 다시 만든다. 수동: 메뉴 Tools/Sound/Rebuild SoundBank
    ///  - 빌드 직전에도 한 번 다시 만든다.
    ///  - 가져오기 설정도 이름 규칙으로 맞춘다: bgm_ = 스트리밍, amb_ = 압축 상태로 메모리, 그 외(sfx_·ui_) = 로드 때 풀기.
    /// 파일 이름 규칙은 SoundBank 참고.
    /// </summary>
    public sealed class SoundBankBuilder : AssetPostprocessor, IPreprocessBuildWithReport
    {
        const string SoundRoot = "Assets/06_Sound";
        const string BankPath = "Assets/Resources/SoundBank.asset";
        static readonly string[] Exts = { ".wav", ".mp3", ".ogg", ".aif", ".aiff", ".flac" };

        public int callbackOrder => 0;
        public void OnPreprocessBuild(BuildReport report) => Rebuild(false);

        [MenuItem("Tools/Sound/Rebuild SoundBank")]
        static void RebuildMenu() => Rebuild(true);

        [InitializeOnLoadMethod]
        static void EnsureExists()
        {
            // 에디터를 열 때 은행이 없으면 만든다 (자산 임포트가 끝난 뒤)
            EditorApplication.delayCall += () =>
            {
                if (!File.Exists(BankPath) && Directory.Exists(SoundRoot)) Rebuild(false);
            };
        }

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (!imported.Concat(deleted).Concat(moved).Concat(movedFrom).Any(IsSoundPath)) return;
            EditorApplication.delayCall += () => Rebuild(false);
        }

        static bool IsSoundPath(string p) =>
            p.StartsWith(SoundRoot + "/") && Exts.Contains(Path.GetExtension(p).ToLowerInvariant());

        // ---------- 가져오기 설정 ----------

        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(SoundRoot + "/")) return;
            var importer = (AudioImporter)assetImporter;
            string n = Path.GetFileNameWithoutExtension(assetPath);

            var s = importer.defaultSampleSettings;
            if (n.StartsWith("bgm_"))
            {
                s.loadType = AudioClipLoadType.Streaming;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.6f;
            }
            else if (n.StartsWith("amb_"))
            {
                s.loadType = AudioClipLoadType.CompressedInMemory;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.6f;
            }
            else
            {
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.75f;
            }
            importer.defaultSampleSettings = s;
            importer.loadInBackground = true;
            // 위치가 있는 소리는 mono 파일이 좋다. 직접 만든 파일은 그대로 둔다 (forceToMono 건드리지 않음)
        }

        // ---------- 은행 만들기 ----------

        static void Rebuild(bool log)
        {
            if (!Directory.Exists(SoundRoot)) return;
            var guids = AssetDatabase.FindAssets("t:AudioClip", new[] { SoundRoot });
            var groups = new SortedDictionary<string, List<(string name, AudioClip clip)>>(System.StringComparer.Ordinal);
            var seen = new Dictionary<string, string>();

            foreach (var g in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(g);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip == null) continue;
                if (seen.TryGetValue(clip.name, out var other))
                {
                    Debug.LogWarning($"[SoundBank] 같은 이름 파일이 둘이다: {clip.name} ({other}, {path}) — 하나만 쓴다");
                    continue;
                }
                seen[clip.name] = path;
                string group = SoundBank.GroupName(clip.name);
                if (!groups.TryGetValue(group, out var list)) groups[group] = list = new List<(string, AudioClip)>();
                list.Add((clip.name, clip));
            }

            var entries = groups.Select(kv => new SoundBank.Entry
            {
                name = kv.Key,
                clips = kv.Value.OrderBy(x => x.name, System.StringComparer.Ordinal).Select(x => x.clip).ToArray(),
            }).ToArray();

            var bank = AssetDatabase.LoadAssetAtPath<SoundBank>(BankPath);
            if (bank == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(BankPath));
                bank = ScriptableObject.CreateInstance<SoundBank>();
                bank.entries = entries;
                AssetDatabase.CreateAsset(bank, BankPath);
            }
            else
            {
                if (SameEntries(bank.entries, entries)) { if (log) Debug.Log($"[SoundBank] 변경 없음 ({entries.Length}묶음)"); return; }
                bank.entries = entries;
                EditorUtility.SetDirty(bank);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[SoundBank] 갱신: {entries.Length}묶음 / 클립 {entries.Sum(e => e.clips.Length)}개");
        }

        static bool SameEntries(SoundBank.Entry[] a, SoundBank.Entry[] b)
        {
            if (a == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].name != b[i].name || a[i].clips == null || a[i].clips.Length != b[i].clips.Length) return false;
                for (int k = 0; k < a[i].clips.Length; k++) if (a[i].clips[k] != b[i].clips[k]) return false;
            }
            return true;
        }
    }
}
