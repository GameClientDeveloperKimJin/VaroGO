using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    /// <summary>
    /// VARCO 동작(사람형 리그 FBX: Hips·Spine·LeftArm…)을 플레이어 VARCO 리그(C1/C2_VarcoRig: spine·upper_arm.L…)의
    /// 윗몸 동작 클립으로 옮긴다 (2026-12-09 방패·상자 들기).
    /// 방법: 두 리그의 바인드 자세(둘 다 T자세)를 기준으로, 원본 뼈의 월드 회전 변화량을 대상 뼈에 그대로 준다.
    ///   대상 월드 = 원본 월드(t) × 원본 바인드⁻¹ × 대상 바인드 → 부모 기준 로컬 회전으로 저장
    /// 윗몸 마스크(AM_Player_UpperBody) 뼈만 곡선으로 쓴다. 다리는 기본 레이어 걷기·달리기 그대로.
    /// </summary>
    public static class VarcoCarryRetarget
    {
        // 원본 뼈 → 대상 뼈 (Hips → spine은 계산용, 곡선은 쓰지 않음)
        static readonly (string src, string dst)[] Map =
        {
            ("Hips", "spine"), ("Spine", "spine.001"), ("Spine1", "spine.002"), ("Spine2", "spine.003"),
            ("Neck", "spine.004"), ("Head", "spine.005"),
            ("LeftShoulder", "shoulder.L"), ("LeftArm", "upper_arm.L"), ("LeftForeArm", "forearm.L"), ("LeftHand", "hand.L"),
            ("RightShoulder", "shoulder.R"), ("RightArm", "upper_arm.R"), ("RightForeArm", "forearm.R"), ("RightHand", "hand.R"),
        };
        static readonly HashSet<string> Written = new HashSet<string>
        {
            "spine.001", "spine.002", "spine.003", "spine.004", "spine.005",
            "shoulder.L", "upper_arm.L", "forearm.L", "hand.L", "shoulder.R", "upper_arm.R", "forearm.R", "hand.R",
        };

        static Dictionary<string, Transform> Bones(GameObject go) =>
            go.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());

        /// <summary>바인드 자세의 뼈 월드 회전 (모델 루트를 원점·무회전에 둔 상태)</summary>
        static Dictionary<string, Quaternion> BindRotations(GameObject go)
        {
            var result = new Dictionary<string, Quaternion>();
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var bp = smr.sharedMesh != null ? smr.sharedMesh.bindposes : null;
                if (bp == null) continue;
                for (int i = 0; i < smr.bones.Length && i < bp.Length; i++)
                {
                    var b = smr.bones[i];
                    if (b == null || result.ContainsKey(b.name)) continue;
                    Matrix4x4 world = smr.transform.localToWorldMatrix * bp[i].inverse;
                    result[b.name] = world.rotation;
                }
            }
            return result;
        }

        static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var c = t; c != null && c != root; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// <summary>
        /// srcFbx의 [from, to]초 구간을 targetFbx 뼈대의 윗몸 클립으로 구워 outPath(.anim)에 저장한다.
        /// hold면 구간 평균이 아니라 구간을 그대로 반복하는 클립(끝을 처음과 이어 붙임)
        /// </summary>
        public static string Bake(string srcFbx, string targetFbx, float from, float to, string outPath, float fps = 30f)
            => Bake(srcFbx, targetFbx, from, to, outPath, fps, false);

        /// <param name="armsOnly">팔 뼈(어깨~손)만 쓴다. 등·목·머리는 기본 레이어(걷기·달리기) 그대로 →
        /// 상자 들기에서 원본의 숙인 등·고개 때문에 머리가 상자에 박히던 문제 (2026-12-09)</param>
        public static string Bake(string srcFbx, string targetFbx, float from, float to, string outPath, float fps, bool armsOnly)
        {
            var srcAsset = AssetDatabase.LoadAssetAtPath<GameObject>(srcFbx);
            var dstAsset = AssetDatabase.LoadAssetAtPath<GameObject>(targetFbx);
            var clip = AssetDatabase.LoadAllAssetsAtPath(srcFbx).OfType<AnimationClip>().First(c => !c.name.StartsWith("__"));
            var src = Object.Instantiate(srcAsset);
            var dst = Object.Instantiate(dstAsset);
            try
            {
                src.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                dst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var sBind = BindRotations(src);
                var dBind = BindRotations(dst);
                var sb = Bones(src);
                var db = Bones(dst);
                var pairs = Map.Where(m => sb.ContainsKey(m.src) && db.ContainsKey(m.dst) && sBind.ContainsKey(m.src) && dBind.ContainsKey(m.dst)).ToList();

                var curves = new Dictionary<string, AnimationCurve[]>();
                foreach (var p in pairs) if (Written.Contains(p.dst) && (!armsOnly || !p.dst.StartsWith("spine"))) curves[p.dst] = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };

                int frames = Mathf.Max(1, Mathf.RoundToInt((to - from) * fps));
                var world = new Dictionary<string, Quaternion>();
                Quaternion[] last = new Quaternion[pairs.Count];
                for (int f = 0; f <= frames; f++)
                {
                    float t = Mathf.Min(from + f / fps, clip.length);
                    clip.SampleAnimation(src, t);
                    world.Clear();
                    for (int i = 0; i < pairs.Count; i++)
                    {
                        var p = pairs[i];
                        world[p.dst] = sb[p.src].rotation * Quaternion.Inverse(sBind[p.src]) * dBind[p.dst];
                    }
                    // 팔만 쓸 때: 몸통은 곧게 선 바인드 자세로 두고, 팔은 원본의 월드 방향(앞으로 내민 모양)을 그 몸통 기준으로 옮긴다.
                    // 원본 몸통의 Hips 방향(서 있는 방향)은 맞춰야 하므로 Hips 변화량만 몸통 전체에 준다
                    if (armsOnly)
                    {
                        var hp = pairs.FirstOrDefault(q => q.dst == "spine");
                        Quaternion hipDelta = hp.src != null ? sb[hp.src].rotation * Quaternion.Inverse(sBind[hp.src]) : Quaternion.identity;
                        foreach (var q in pairs) if (q.dst.StartsWith("spine")) world[q.dst] = hipDelta * dBind[q.dst];
                    }
                    for (int i = 0; i < pairs.Count; i++)
                    {
                        var p = pairs[i];
                        if (!curves.ContainsKey(p.dst)) continue;
                        var bone = db[p.dst];
                        Quaternion parentWorld = world.ContainsKey(bone.parent.name) ? world[bone.parent.name] : bone.parent.rotation;
                        Quaternion local = Quaternion.Inverse(parentWorld) * world[p.dst];
                        // 이웃 프레임과 같은 반구로 (곡선 보간이 뒤집히지 않게)
                        if (f > 0 && Quaternion.Dot(last[i], local) < 0f) local = new Quaternion(-local.x, -local.y, -local.z, -local.w);
                        last[i] = local;
                        float time = f / fps;
                        var c = curves[p.dst];
                        c[0].AddKey(time, local.x); c[1].AddKey(time, local.y); c[2].AddKey(time, local.z); c[3].AddKey(time, local.w);
                    }
                }

                var outClip = new AnimationClip { frameRate = fps };
                var root = dst.transform;
                string[] props = { "m_LocalRotation.x", "m_LocalRotation.y", "m_LocalRotation.z", "m_LocalRotation.w" };
                foreach (var kv in curves)
                {
                    string path = PathOf(db[kv.Key], root);
                    for (int k = 0; k < 4; k++)
                        outClip.SetCurve(path, typeof(Transform), props[k], kv.Value[k]);
                }
                outClip.EnsureQuaternionContinuity();
                var settings = AnimationUtility.GetAnimationClipSettings(outClip);
                settings.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(outClip, settings);

                var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
                if (existing != null) { EditorUtility.CopySerialized(outClip, existing); EditorUtility.SetDirty(existing); }
                else AssetDatabase.CreateAsset(outClip, outPath);
                AssetDatabase.SaveAssets();
                return $"{outPath}: {frames + 1}프레임, 뼈 {curves.Count}개";
            }
            finally
            {
                Object.DestroyImmediate(src);
                Object.DestroyImmediate(dst);
            }
        }

        /// <summary>바인드 자세 손 위치 비교 (두 리그가 같은 T자세인지 확인용)</summary>
        public static string CheckBind(string fbx)
        {
            var go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(fbx));
            try
            {
                var log = new StringBuilder(fbx + "\n");
                foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var bp = smr.sharedMesh.bindposes;
                    for (int i = 0; i < smr.bones.Length; i++)
                    {
                        var n = smr.bones[i].name;
                        if (n.Contains("Hand") || n.StartsWith("hand") || n == "Hips" || n == "spine" || n == "Head" || n == "spine.005")
                            log.AppendLine($"  {n}: {(smr.transform.localToWorldMatrix * bp[i].inverse).GetColumn(3):F2}");
                    }
                }
                return log.ToString();
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
