#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // Stage2 Z7 재설계 (5단계 평가 1회차, 사용자 결정 2026-12-02):
    // 사다리꼴 오르막 가운데를 폭 ±5m 통로로 막고, 대피 홈 6개를 번갈아 새로 판다 (왼쪽 k=0·2·4, 오른쪽 k=1·3·5, z 303+10k).
    // 홈 입구에는 물건만 막는 투명 벽(DebrisBlocker). 기존 홈 12개·난간 조각은 끈다(지우지 않음).
    // 예고 원판 방향 화살표와 떨어질 자리 원판도 만든다. 다시 실행하면 지우고 새로 만든다. 겉모습은 Stage2Dresser.Dress("Z7").
    public static class Stage2Z7Corridor
    {
        public const float Half = 5f, RefugeDepth = 3.5f, RefugeHalfLen = 2f, WallThick = 1.2f;
        const float Slope = 0.2f; // 오르막 기울기 (z 1m당 높이 0.2m, y = 9 + (z-298)×0.2)
        const string HazardMat = "Assets/04_Resources/KIMJIN_ArtWork/VFX/Materials/M_VFX_HazardMarker.mat";

        public static float RampY(float z) => 9f + (z - 298f) * Slope;
        static float TrapHalf(float z) => 12f - (z - 298f) * (12f - 4.25f) / 60f;
        public static float RefugeZ(int k) => 303f + 10f * k;
        public static float RefugeSide(int k) => k % 2 == 0 ? -1f : 1f;

        [MenuItem("VaroGO/Stage2/Z7 통로·대피 홈 만들기")]
        public static string Build()
        {
            var stage = GameObject.Find("Stage02_Rough_20261127")?.transform;
            var z7 = stage?.Find("Z7_Narrowing_Roller_Ascent");
            if (z7 == null) return "Z7_Narrowing_Roller_Ascent 없음";
            var wallsMat = FindMat("Walls"); var stoneMat = stage.Find("Z3_Z5_Link/Rest_Connector")?.GetComponent<MeshRenderer>()?.sharedMaterial;
            if (wallsMat == null || stoneMat == null) return "Walls/Stone 재질 없음";

            var old = z7.Find("Z7_Corridor"); if (old) Undo.DestroyObjectImmediate(old.gameObject);
            foreach (var path in new[] { "Z7_Refuges", "Trapezoid_Ascent/Boundary_Segments" })
            { var t = z7.Find(path); if (t && t.gameObject.activeSelf) { Undo.RecordObject(t.gameObject, "Z7"); t.gameObject.SetActive(false); } }

            // 꼭대기 낙하 홈(블록아웃 철 판)은 꼭대기 카메라를 가린다 → 렌더러만 끈다 (충돌 없음)
            var chute = z7.Find("Z7_Continuous_Debris/Upper_Debris_Chute")?.GetComponent<MeshRenderer>();
            if (chute && chute.enabled) { Undo.RecordObject(chute, "Z7"); chute.enabled = false; }
            var root = new GameObject("Z7_Corridor").transform; Undo.RegisterCreatedObjectUndo(root.gameObject, "Z7");
            root.SetParent(z7, true);
            var markers = new GameObject("Markers").transform; markers.SetParent(root, true);

            int walls = 0;
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                // 이 쪽 홈 z 구간
                var cuts = new System.Collections.Generic.List<Vector2>();
                for (int k = 0; k < 6; k++) if (RefugeSide(k) == side) cuts.Add(new Vector2(RefugeZ(k) - RefugeHalfLen, RefugeZ(k) + RefugeHalfLen));
                float z = 296f;
                foreach (var c in cuts) { walls += Run(root, wallsMat, side, z, c.x); z = c.y; }
                walls += Run(root, wallsMat, side, z, 360f);
            }
            // Z7 입구 연결 바닥(Z7_Link, x ±6, z 292~298) 양옆: 넉백으로 옆 낭떠러지에 떨어지지 않게 벽 (평가 1회차)
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                Box(root, "Link_Wall_" + (side < 0 ? "L" : "R"), wallsMat, new Vector3(side * (6f + WallThick * 0.5f), 11f, 293.5f), new Vector3(WallThick, 6f, 5.2f), false);
                walls++;
            }
            // 홈: 기울어진 바닥 + 양옆 벽 + 뒷벽, 입구 투명 벽, 위치 표시
            for (int k = 0; k < 6; k++)
            {
                float side = RefugeSide(k), zk = RefugeZ(k), y = RampY(zk);
                string id = (side < 0 ? "L" : "R") + k;
                float inner = Mathf.Min(Half, TrapHalf(zk));
                // 오르막이 홈 안쪽까지 덮지 못하는 곳(꼭대기 쪽)만 홈 바닥을 깐다 (겹치면 바닥 타일이 깜빡임). 폭 1.6m 이상(얇으면 낮은 담으로 꾸며짐)
                float x1 = Half + RefugeDepth;
                if (TrapHalf(zk) < x1 - 0.05f)
                {
                    float x0 = Mathf.Min(TrapHalf(zk), x1 - 1.6f);
                    Box(root, "Refuge_Floor_" + id, stoneMat, new Vector3(side * (x0 + x1) * 0.5f, y - 0.6f, zk), new Vector3(x1 - x0, 1.2f, RefugeHalfLen * 2f + 0.4f), true);
                }
                for (int e = -1; e <= 1; e += 2)
                {
                    float ze = zk + e * (RefugeHalfLen + WallThick * 0.5f);
                    Box(root, "Refuge_Side_" + id + (e < 0 ? "a" : "b"), wallsMat, new Vector3(side * (Half + RefugeDepth * 0.5f + WallThick * 0.5f), RampY(ze) + 2f, ze), new Vector3(RefugeDepth + WallThick, 6f, WallThick), false);
                }
                Box(root, "Refuge_Back_" + id, wallsMat, new Vector3(side * (Half + RefugeDepth + WallThick * 0.5f), y + 2f, zk), new Vector3(WallThick, 7f, RefugeHalfLen * 2f + WallThick * 2f), false);
                var m = new GameObject("Refuge_" + id).transform; m.SetParent(markers, true); m.position = new Vector3(side * (Half + RefugeDepth * 0.5f), y, zk);
                var b = new GameObject("DebrisBlocker_" + id); Undo.RegisterCreatedObjectUndo(b, "Z7"); b.transform.SetParent(markers, true);
                b.transform.position = new Vector3(side * (inner + 0.15f), y + 1.5f, zk);
                var bc = b.AddComponent<BoxCollider>(); bc.size = new Vector3(0.3f, 5f, RefugeHalfLen * 2f);
                b.AddComponent<DebrisBlocker>(); b.layer = 2;
            }

            // 예고 화살표·떨어질 자리 원판 → DebrisCourse
            var dc = Object.FindAnyObjectByType<DebrisCourse>();
            string extra = "DebrisCourse 없음";
            if (dc != null)
            {
                var hz = AssetDatabase.LoadAssetAtPath<Material>(HazardMat);
                foreach (var n in new[] { "Warning_Arrow", "Landing_Marker" }) { var o = dc.transform.Find(n); if (o) Undo.DestroyObjectImmediate(o.gameObject); }
                var arrow = new GameObject("Warning_Arrow").transform; Undo.RegisterCreatedObjectUndo(arrow.gameObject, "Z7"); arrow.SetParent(dc.transform, false);
                // 평가 2회차: 멀리서도 방향이 읽히게 2배 (통로 아래에서 보면 작았음)
                Flat(arrow, hz, new Vector3(0f, 0f, 0.6f), Quaternion.identity, new Vector3(0.7f, 0.06f, 4.8f));
                Flat(arrow, hz, new Vector3(-0.9f, 0f, 2.5f), Quaternion.Euler(0f, 40f, 0f), new Vector3(0.7f, 0.06f, 2.8f));
                Flat(arrow, hz, new Vector3(0.9f, 0f, 2.5f), Quaternion.Euler(0f, -40f, 0f), new Vector3(0.7f, 0.06f, 2.8f));
                arrow.gameObject.SetActive(false);
                var land = new GameObject("Landing_Marker").transform; Undo.RegisterCreatedObjectUndo(land.gameObject, "Z7"); land.SetParent(dc.transform, false);
                var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder); Object.DestroyImmediate(disc.GetComponent<Collider>());
                disc.name = "Disc"; disc.transform.SetParent(land, false); disc.transform.localScale = new Vector3(1f, 0.01f, 1f);
                var mr = disc.GetComponent<MeshRenderer>(); mr.sharedMaterial = hz; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                land.gameObject.SetActive(false);
                var so = new SerializedObject(dc);
                so.FindProperty("warningArrow").objectReferenceValue = arrow;
                so.FindProperty("landingMarker").objectReferenceValue = land;
                // 평가 2회차 (사용자 결정): Z7을 조금 쉽게 — 간격 2.2~3.6초, 비스듬 30%
                so.FindProperty("gapSeconds").vector2Value = new Vector2(2.2f, 3.6f);
                so.FindProperty("diagonalChance").floatValue = 0.3f;
                so.ApplyModifiedProperties();
                extra = "화살표·착지 원판 연결, 간격 2.2~3.6초, 비스듬 30%";
            }
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return "통로 벽 " + walls + ", 홈 6, " + extra;
        }

        // 한쪽 통로 벽 z0~z1. 꼭대기 쪽은 오르막이 ±5m보다 좁아 그 폭을 따른다. 4m 단위로 나눠 높이를 계단처럼 맞춘다.
        static int Run(Transform root, Material mat, float side, float z0, float z1)
        {
            int n = 0;
            for (float a = z0; a < z1 - 0.01f; a += 4f)
            {
                float b = Mathf.Min(z1, a + 4f);
                float inner = Mathf.Min(Half, TrapHalf(b));
                float yb = RampY(a) - 1.5f, yt = RampY(b) + 5f;
                Box(root, $"Corridor_Wall_{(side < 0 ? "L" : "R")}_{a:F0}", mat, new Vector3(side * (inner + WallThick * 0.5f), (yb + yt) * 0.5f, (a + b) * 0.5f), new Vector3(WallThick, yt - yb, b - a + 0.05f), false);
                n++;
            }
            return n;
        }

        static Transform Box(Transform parent, string name, Material mat, Vector3 pos, Vector3 size, bool sloped)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube); Undo.RegisterCreatedObjectUndo(g, "Z7");
            g.name = name; g.transform.SetParent(parent, true);
            g.transform.SetPositionAndRotation(pos, sloped ? Quaternion.Euler(-Mathf.Atan(Slope) * Mathf.Rad2Deg, 0f, 0f) : Quaternion.identity);
            g.transform.localScale = size;
            g.GetComponent<MeshRenderer>().sharedMaterial = mat;
            g.isStatic = true;
            return g.transform;
        }

        static void Flat(Transform parent, Material mat, Vector3 pos, Quaternion rot, Vector3 size)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube); Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.transform.localRotation = rot; g.transform.localScale = size;
            var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static Material FindMat(string name)
        {
            foreach (var guid in AssetDatabase.FindAssets(name + " t:Material", new[] { "Assets/04_Resources/Map/Stage2", "Assets/Stage2_Rough" }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m != null && m.name == name) return m;
            }
            return null;
        }
    }
}
#endif
