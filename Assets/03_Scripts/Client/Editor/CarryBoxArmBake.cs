using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    /// <summary>
    /// 상자 든 자세 클립(C1/C2_CarryBox.anim) 팔 다시 굽기 (2026-12-10 로드맵 21번, 사용자 결정: 밑을 받쳐 들기).
    /// 상자(폭 1.12m)가 팔 길이(약 0.4m)보다 훨씬 넓어 옆면에는 손이 안 닿는다 → 두 손바닥을 위로 향해 상자 밑면 몸 쪽 모서리를 받친다.
    /// 방법: 기본 자세(Idle) 위에 지금 상자 클립을 얹은 뒤, 팔마다 두 뼈 IK(위팔·아래팔)로 손목을 목표 자리에 두고
    /// 손은 손가락 쪽이 앞, 손바닥이 위를 보게 돌려 그 로컬 회전을 클립 곡선에 쓴다 (클립은 한 프레임 자세).
    /// 손바닥 축은 돌 들기 자세(CarryHold, 손바닥 위)에서 위를 보는 손 뼈 축으로 찾는다 (손가락 뼈 없음).
    /// 상자 위치는 CarryCrate.HoldPose가 두 손목 가운데를 기준으로 맞춘다.
    /// </summary>
    public static class CarryBoxArmBake
    {
        const string PlayerPrefab = "Assets/02_Prefabs/Client/Player.prefab";
        const string Folder = "Assets/04_Resources/KIMJIN_ArtWork/Player/CarryReview_VARCO/";

        // 손목 목표 (캐릭터 루트 기준: 좌우 ±x, 높이 y, 앞 z, m)
        public static Vector3 Target = new Vector3(0.2f, 0.74f, 0.40f);
        // 손가락 쪽을 안쪽으로 모으는 정도 (0 = 똑바로 앞)
        public static float Inward = 0.25f;
        const float MaxReach = 0.9f;

        [MenuItem("VaroGO/Player/상자 든 자세 팔 다시 굽기 (밑 받치기)")]
        static void Menu() => Debug.Log(Bake(Target, Inward));

        public static string Bake(Vector3 target, float inward)
        {
            var log = new StringBuilder("상자 든 자세 팔 굽기 " + target.ToString("F2") + "\n");
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(pf);
            inst.transform.SetPositionAndRotation(new Vector3(0f, -200f, 0f), Quaternion.identity);
            try
            {
                foreach (var model in new[] { "Model_C1", "Model_C2" })
                {
                    var m = inst.GetComponentsInChildren<Animator>(true).Where(x => x.name == model).Select(x => x.transform).FirstOrDefault();
                    if (m == null) { log.AppendLine("  없음: " + model); continue; }
                    m.gameObject.SetActive(true);
                    var anim = m.GetComponent<Animator>();
                    string tag = model.EndsWith("C1") ? "C1" : "C2";
                    var idle = Clip(anim, "C1_Idle");
                    var hold = Clip(anim, "C1_CarryHold");
                    var box = AssetDatabase.LoadAssetAtPath<AnimationClip>(Folder + tag + "_CarryBox.anim");
                    if (idle == null || hold == null || box == null) { log.AppendLine("  클립 없음: " + tag); continue; }
                    var bones = m.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());

                    // 손바닥 축 (돌 들기 자세에서 위를 보는 손 축)
                    idle.SampleAnimation(m.gameObject, 0f); hold.SampleAnimation(m.gameObject, 0f);
                    var palmL = UpAxis(bones["hand.L"]); var palmR = UpAxis(bones["hand.R"]);

                    idle.SampleAnimation(m.gameObject, 0f); box.SampleAnimation(m.gameObject, 0f);
                    var root = inst.transform;
                    foreach (var side in new[] { -1, 1 })
                    {
                        string s = side < 0 ? "L" : "R";
                        Transform a = bones["upper_arm." + s], b = bones["forearm." + s], c = bones["hand." + s];
                        Vector3 t = root.TransformPoint(new Vector3(target.x * side, target.y, target.z));
                        Vector3 pole = a.position + root.TransformDirection(new Vector3(side * 0.35f, -0.25f, -0.15f));
                        // 팔이 짧은 캐릭터(C2)는 쭉 펴지지 않게 팔 길이 90%까지만 뻗는다 (상자는 손을 따라오므로 조금 덜 나가도 된다)
                        float arm = Vector3.Distance(a.position, b.position) + Vector3.Distance(b.position, c.position);
                        if (Vector3.Distance(a.position, t) > arm * MaxReach) t = a.position + (t - a.position).normalized * arm * MaxReach;
                        float reach = SolveTwoBone(a, b, c, t, pole);
                        // 손: 손가락 쪽(뼈 +Y) = 앞·조금 안쪽, 손바닥 = 위
                        Vector3 fingers = root.TransformDirection(new Vector3(-side * inward, 0f, 1f).normalized);
                        Vector3 palm = side < 0 ? palmL : palmR;
                        c.rotation = AxesRotation(fingers, root.up, palm);
                        log.AppendLine($"  {tag} {s}: 손목 오차 {Vector3.Distance(c.position, t):F3}m, 팔 펴짐 {reach:F2}");
                    }
                    Write(box, bones, m);
                    log.AppendLine($"  {tag} 저장: {AssetDatabase.GetAssetPath(box)}");
                    m.gameObject.SetActive(model == "Model_C1");
                }
            }
            finally { Object.DestroyImmediate(inst); }
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        // 컨트롤러(또는 오버라이드)에서 이름으로 클립 찾기
        static AnimationClip Clip(Animator anim, string baseName)
        {
            var ctrl = anim.runtimeAnimatorController;
            if (ctrl is AnimatorOverrideController aoc)
            {
                var list = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                aoc.GetOverrides(list);
                foreach (var kv in list) if (kv.Key != null && kv.Key.name == baseName) return kv.Value != null ? kv.Value : kv.Key;
            }
            return ctrl.animationClips.FirstOrDefault(c => c.name == baseName);
        }

        // 손 뼈 로컬 축 중 월드 위를 가장 많이 보는 축 (±X, ±Z. Y는 손가락 방향)
        static Vector3 UpAxis(Transform hand)
        {
            Vector3[] axes = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            return axes.OrderByDescending(ax => Vector3.Dot(hand.TransformDirection(ax), Vector3.up)).First();
        }

        // 뼈 로컬 Y가 fingers, 로컬 palmAxis가 up을 보게 하는 월드 회전
        static Quaternion AxesRotation(Vector3 fingers, Vector3 up, Vector3 palmAxis)
        {
            Vector3 upOrtho = Vector3.ProjectOnPlane(up, fingers).normalized;
            // 로컬 기준틀: Y = 손가락, palmAxis = 손바닥. 같은 틀을 월드에서 만든 뒤 차이를 구한다
            Quaternion local = Quaternion.LookRotation(palmAxis, Vector3.up);   // 로컬: forward=palm, up=Y
            Quaternion world = Quaternion.LookRotation(upOrtho, fingers);       // 월드: forward=위, up=손가락
            return world * Quaternion.Inverse(local);
        }

        // 위팔 a·아래팔 b·손 c, 손목 목표 t, 팔꿈치 방향 pole. 반환 = 펴진 정도 (거리 / 팔 길이)
        static float SolveTwoBone(Transform a, Transform b, Transform c, Vector3 t, Vector3 pole)
        {
            float la = Vector3.Distance(a.position, b.position), lb = Vector3.Distance(b.position, c.position);
            Vector3 toT = t - a.position;
            float d = Mathf.Min(toT.magnitude, (la + lb) * 0.999f);
            Vector3 dir = toT.normalized;
            float cosA = Mathf.Clamp((la * la + d * d - lb * lb) / (2f * la * d), -1f, 1f);
            Vector3 bend = Vector3.ProjectOnPlane(pole - a.position, dir).normalized;
            Vector3 elbow = a.position + dir * (la * cosA) + bend * (la * Mathf.Sqrt(1f - cosA * cosA));
            a.rotation = Quaternion.FromToRotation(b.position - a.position, elbow - a.position) * a.rotation;
            b.rotation = Quaternion.FromToRotation(c.position - b.position, a.position + dir * d - b.position) * b.rotation;
            return toT.magnitude / (la + lb);
        }

        // 위팔·아래팔·손 로컬 회전을 클립의 모든 키에 쓴다 (어깨·몸은 그대로)
        static void Write(AnimationClip clip, Dictionary<string, Transform> bones, Transform model)
        {
            foreach (var name in new[] { "upper_arm.L", "forearm.L", "hand.L", "upper_arm.R", "forearm.R", "hand.R" })
            {
                var bone = bones[name];
                string path = AnimationUtility.CalculateTransformPath(bone, model);
                Quaternion q = bone.localRotation;
                float[] v = { q.x, q.y, q.z, q.w };
                string[] comp = { "x", "y", "z", "w" };
                for (int i = 0; i < 4; i++)
                {
                    var binding = EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalRotation." + comp[i]);
                    var curve = AnimationUtility.GetEditorCurve(clip, binding) ?? new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(clip.length, 0f));
                    var keys = curve.keys;
                    for (int k = 0; k < keys.Length; k++) { keys[k].value = v[i]; keys[k].inTangent = keys[k].outTangent = 0f; }
                    curve.keys = keys;
                    AnimationUtility.SetEditorCurve(clip, binding, curve);
                }
            }
            EditorUtility.SetDirty(clip);
        }
    }
}
