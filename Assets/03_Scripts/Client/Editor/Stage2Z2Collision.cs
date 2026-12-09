#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // Z2 장식 충돌 (2026-12-09 온라인 확인에서 "보이는데 통과되는 장식" 발견).
    // 겉모습 빌더(Stage2Dresser.Fit)는 FW01 충돌을 끄고 회색 도형 충돌을 쓰는데, 아래 장식은 회색 도형에도 충돌이 없었다.
    // → 겉모습 경계(LOD0) 크기로 충돌 상자를 만든다. 겉모습 빌더가 Stage2_Dress를 지워도 남도록 별도 루트(Z2_DecorCollision)에 둔다.
    // 다시 실행하면 지우고 새로 만든다. Stage2Dresser.Dress("Z2")·Stage2PropDresser.Dress() 끝에서도 불린다.
    public static class Stage2Z2Collision
    {
        const string RootName = "Stage02_Rough_20261127";
        const string HolderName = "Z2_DecorCollision";
        static readonly Bounds Z2Area = MinMax(new Vector3(-19, -3, 60), new Vector3(19, 16, 103));

        // (겉모습 묶음, 이름): 횃불 기둥·횃불, 리프트 가이드 기둥, 매달린 레일·멈춤쇠
        static readonly (string group, string name)[] Targets =
        {
            ("Stage2_Dress/Z2", "TorchColumn"), ("Stage2_Dress/Z2", "Torch"),
            ("Stage2_Dress/Props_FW01", "Beam_Lift_Guide_Tower"),
            ("Stage2_Dress/Props_FW01", "Beam_Shuttle_Suspended_Rail"), ("Stage2_Dress/Props_FW01", "Shuttle_Stop"),
        };

        static Bounds MinMax(Vector3 a, Vector3 b) { var x = new Bounds(); x.SetMinMax(a, b); return x; }

        [MenuItem("VaroGO/Stage2/Z2 장식 충돌 다시 만들기")]
        static void Menu() => Debug.Log("[Stage2Z2Collision] " + Build());

        public static string Build()
        {
            if (Application.isPlaying) return "Play 중에는 안 됨";
            var root = GameObject.Find(RootName)?.transform;
            if (root == null) return "Stage2 루트 없음";
            var old = root.Find(HolderName); if (old) Undo.DestroyObjectImmediate(old.gameObject);
            var holder = new GameObject(HolderName).transform;
            Undo.RegisterCreatedObjectUndo(holder.gameObject, "Z2 Collision");
            holder.SetParent(root, false);
            GameObjectUtility.SetStaticEditorFlags(holder.gameObject, StaticEditorFlags.BatchingStatic);

            var counts = new Dictionary<string, int>();
            foreach (var (group, name) in Targets)
            {
                var g = root.Find(group); if (g == null) continue;
                foreach (Transform t in g)
                {
                    if (t.name != name || !t.gameObject.activeInHierarchy) continue;
                    if (!TryBounds(t, out var b) || !Z2Area.Intersects(b)) continue;
                    // 리프트 가이드 기둥은 높이 눈금(Lift_Height_Marker, 같은 x·z)까지 감싼다
                    if (name == "Beam_Lift_Guide_Tower")
                        foreach (Transform m in g)
                            if (m.name == "Lift_Height_Marker" && TryBounds(m, out var mb) && Mathf.Abs(mb.center.x - b.center.x) < 0.3f && Mathf.Abs(mb.center.z - b.center.z) < 0.3f)
                                b.Encapsulate(mb);
                    var box = new GameObject("Col_" + name).transform;
                    box.SetParent(holder, false);
                    box.position = b.center;
                    box.gameObject.AddComponent<BoxCollider>().size = b.size;
                    counts[name] = counts.TryGetValue(name, out var c) ? c + 1 : 1;
                }
            }
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return string.Join(", ", counts.Select(kv => kv.Key + " " + kv.Value));
        }

        // LOD0(또는 LOD 없는 렌더러) 경계. LOD1·2는 같은 자리라 빼도 같다.
        static bool TryBounds(Transform t, out Bounds b)
        {
            b = default; bool first = true;
            foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.name.Contains("_LOD1") || r.name.Contains("_LOD2")) continue;
                if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
            }
            return !first;
        }
    }
}
#endif
