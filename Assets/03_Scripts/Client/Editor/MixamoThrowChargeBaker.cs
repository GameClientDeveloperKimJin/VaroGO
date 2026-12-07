using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // 돌 던지기 애니 (2026-12-07 KJ): Mixamo "Throw Object"를 C1/C2 리그로 옮겨 굽는다.
    //  - C1/C2_ThrowCharge (E 누르는 동안, 0.8초 반복): 팔을 뒤로 끝까지 뺀 2.2초 프레임. 2.2 ↔ 2.17초를 오가며 살짝 당김
    //  - C1/C2_Throw (E를 뗀 뒤): 2.2 ~ 4.0초. 시작 자세가 ThrowCharge와 같다
    // 게임은 상체 레이어(골반 아래 제외)로 재생해서, Mixamo의 골반 회전(옆으로 선 자세)이 빠지면
    // 가슴은 오른쪽, 얼굴은 왼쪽으로 돌아간다 → 가슴·머리를 몸 정면(에임 방향)으로 돌려 굽는다.
    // ThrowCharge는 계속 정면, Throw는 시작부터 FaceFadeTime 동안 보정이 풀려 원래 던지는 동작으로 이어진다.
    // 원본은 Source/*_before_mixamo.anim에 한 번만 백업. 여러 번 실행해도 같은 결과.
    public static class MixamoThrowChargeBaker
    {
        const string Dir = "Assets/04_Resources/KIMJIN_ArtWork/Player/Animations/";
        const string Src = Dir + "Source/Mixamo_ThrowObject.fbx";

        const float HoldTime = 2.2f;     // 팔을 뒤로 끝까지 뺀 순간
        const float PullBack = 0.03f;    // 반복 중 이만큼 앞 프레임까지 살짝 풀렸다 돌아옴 (초). 크면 손·돌이 많이 흔들림
        const float ChargeLoop = 0.8f;
        const float ThrowEnd = 4.0f;
        const float FaceFadeTime = 0.3f; // 던지기: 정면 보정이 이 시간 동안 풀린다
        const float Fps = 30f;

        static readonly string[] Bones =
        {
            "spine", "spine.001", "spine.002", "spine.003", "spine.004", "spine.005",
            "shoulder.L", "upper_arm.L", "forearm.L", "hand.L",
            "shoulder.R", "upper_arm.R", "forearm.R", "hand.R",
            "thigh.L", "shin.L", "foot.L", "toe.L", "thigh.R", "shin.R", "foot.R", "toe.R",
        };

        // 2026-12-07: ThrowCharge는 아트팀장이 새로 만든 오버핸드 자세로 교체됨 → 이 메뉴는 Throw만 굽는다 (ThrowCharge 덮어쓰기 금지)
        [MenuItem("VaroGO/Animator/던지기(Throw) Mixamo로 굽기")]
        public static void Run()
        {
            AnimationClip mclip = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(Src))
                if (o is AnimationClip c && !c.name.StartsWith("__preview")) mclip = c;
            var srcPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Src);
            if (mclip == null || srcPrefab == null) { Debug.LogError("[ThrowBake] Mixamo_ThrowObject.fbx 또는 클립 없음"); return; }

            var srcGo = Object.Instantiate(srcPrefab);
            var log = new System.Text.StringBuilder();
            try
            {
                foreach (var ch in new[] { "C1", "C2" })
                {
                    log.Append(Bake(ch, "Throw", mclip, srcGo, false));
                }
            }
            finally { Object.DestroyImmediate(srcGo); }
            AssetDatabase.SaveAssets();
            Debug.Log("[ThrowBake] 완료\n" + log);
        }

        static string Bake(string ch, string kind, AnimationClip mclip, GameObject srcGo, bool charge)
        {
            string refPath = Dir + "Source/" + ch + "_AvatarRef.fbx";
            string dstPath = Dir + ch + "_" + kind + ".anim";
            Avatar av = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(refPath)) if (o is Avatar a) av = a;
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(dstPath);
            if (av == null || !av.isHuman || clip == null) { Debug.LogError($"[ThrowBake] {ch}: 아바타({refPath}) 또는 클립({dstPath}) 없음"); return ""; }

            string backup = Dir + "Source/" + ch + "_" + kind + "_before_mixamo.anim";
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(backup) == null) AssetDatabase.CopyAsset(dstPath, backup);

            var dstGo = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(refPath));
            try
            {
                var all = dstGo.GetComponentsInChildren<Transform>(true);
                var bones = new List<Transform>();
                var paths = new List<string>();
                foreach (var bn in Bones)
                    foreach (var t in all)
                        if (t.name == bn) { bones.Add(t); paths.Add(AnimationUtility.CalculateTransformPath(t, dstGo.transform)); break; }
                Transform hips = bones[0], chest = Find(bones, "spine.001"), neck = Find(bones, "spine.004"), head = Find(bones, "spine.005");
                Transform armL = Find(bones, "upper_arm.L"), armR = Find(bones, "upper_arm.R");
                Quaternion restHipsLocal = hips.localRotation;
                Quaternion restHead = head.rotation; // 기본 자세의 머리 (얼굴 정면 = +Z)

                var srcH = new HumanPoseHandler(srcGo.GetComponent<Animator>().avatar, srcGo.transform);
                var dstH = new HumanPoseHandler(av, dstGo.transform);
                var pose = new HumanPose();
                mclip.SampleAnimation(srcGo, HoldTime);
                srcH.GetHumanPose(ref pose);
                Vector3 baseBody = pose.bodyPosition;

                float len = charge ? ChargeLoop : ThrowEnd - HoldTime;
                int n = Mathf.RoundToInt(len * Fps) + 1;
                var curves = new AnimationCurve[bones.Count * 4];
                for (int i = 0; i < curves.Length; i++) curves[i] = new AnimationCurve();
                var hp = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
                float firstFace = 0f, firstShoulder = 0f;

                for (int f = 0; f < n; f++)
                {
                    float kt = f / Fps;
                    float srcT = charge
                        ? HoldTime - PullBack * (1f - Mathf.Cos(2f * Mathf.PI * kt / ChargeLoop)) * 0.5f // 0→1→0 반복
                        : HoldTime + kt;
                    mclip.SampleAnimation(srcGo, srcT);
                    srcH.GetHumanPose(ref pose);
                    pose.bodyPosition = new Vector3(baseBody.x, pose.bodyPosition.y, baseBody.z);
                    dstH.SetHumanPose(ref pose);

                    // 게임에서 보이는 모습으로: 골반은 기본 자세(상체 레이어가 골반을 안 건드림)
                    hips.localRotation = restHipsLocal;

                    // 정면 보정 (ThrowCharge = 항상, Throw = 처음부터 서서히 0으로)
                    float w = charge ? 1f : 1f - Mathf.SmoothStep(0f, 1f, kt / FaceFadeTime);
                    float sh = ShoulderYaw(armL, armR);
                    if (f == 0) firstShoulder = sh;
                    if (w > 0f)
                    {
                        chest.rotation = Quaternion.AngleAxis(-sh * w, Vector3.up) * chest.rotation;
                        float face = FaceYaw(head, restHead);
                        neck.rotation = Quaternion.AngleAxis(-face * w, Vector3.up) * neck.rotation;
                    }
                    if (f == 0) firstFace = FaceYaw(head, restHead);

                    for (int b = 0; b < bones.Count; b++)
                    {
                        var q = bones[b].localRotation;
                        curves[b * 4].AddKey(kt, q.x); curves[b * 4 + 1].AddKey(kt, q.y);
                        curves[b * 4 + 2].AddKey(kt, q.z); curves[b * 4 + 3].AddKey(kt, q.w);
                    }
                    var lp = hips.localPosition;
                    hp[0].AddKey(kt, lp.x); hp[1].AddKey(kt, lp.y); hp[2].AddKey(kt, lp.z);
                }

                clip.ClearCurves();
                clip.frameRate = Fps;
                string[] comp = { "x", "y", "z", "w" };
                for (int b = 0; b < bones.Count; b++)
                    for (int q = 0; q < 4; q++)
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(paths[b], typeof(Transform), "m_LocalRotation." + comp[q]), curves[b * 4 + q]);
                for (int q = 0; q < 3; q++)
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(paths[0], typeof(Transform), "m_LocalPosition." + comp[q]), hp[q]);
                var st = AnimationUtility.GetAnimationClipSettings(clip);
                st.loopTime = charge;
                AnimationUtility.SetAnimationClipSettings(clip, st);
                EditorUtility.SetDirty(clip);
                return $"{ch}_{kind}: {clip.length:F2}초, 시작 자세 어깨 {firstShoulder:F0}° → 얼굴 {firstFace:F0}° (0 = 정면)\n";
            }
            finally { Object.DestroyImmediate(dstGo); }
        }

        static Transform Find(List<Transform> bones, string name) => bones.Find(t => t.name == name);

        // 어깨선이 정면에서 돌아간 각도 (위에서 봐서, +는 오른쪽으로)
        static float ShoulderYaw(Transform l, Transform r)
        {
            Vector3 right = r.position - l.position;
            right.y = 0f;
            Vector3 fwd = Vector3.Cross(right.normalized, Vector3.up);
            return Vector3.SignedAngle(Vector3.forward, fwd, Vector3.up);
        }

        // 얼굴이 정면에서 돌아간 각도
        static float FaceYaw(Transform head, Quaternion restHead)
        {
            Vector3 f = Vector3.ProjectOnPlane(head.rotation * Quaternion.Inverse(restHead) * Vector3.forward, Vector3.up);
            return Vector3.SignedAngle(Vector3.forward, f, Vector3.up);
        }
    }
}
