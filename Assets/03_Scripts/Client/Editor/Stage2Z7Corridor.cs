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
    // 2026-12-09: 오르막 아래 낭떠러지(BuildPit) 추가. 2026-12-10: 낭떠러지 바닥 용암, 오르막 가로 턱(BuildRidges) 추가.
    public static class Stage2Z7Corridor
    {
        public const float Half = 5f, RefugeDepth = 3.5f, RefugeHalfLen = 2f, WallThick = 1.2f;
        const float Slope = 0.2f; // 오르막 기울기 (z 1m당 높이 0.2m, y = 9 + (z-298)×0.2)
        const string HazardMat = "Assets/04_Resources/KIMJIN_ArtWork/VFX/Materials/M_VFX_HazardMarker.mat";

        // 2026-12-09 Z6 확장: Z7 전체가 z +14.4, y +1.35 (Stage2GimmickSetup.Z6Shift). 아래 숫자는 옮기기 전 값 + DZ/DY
        const float DZ = 14.4f, DY = 1.35f;
        public static float RampY(float z) => 9f + DY + (z - (298f + DZ)) * Slope;
        static float TrapHalf(float z) => 12f - (z - (298f + DZ)) * (12f - 4.25f) / 60f;
        public static float RefugeZ(int k) => 303f + DZ + 10f * k;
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
                float z = 296f + DZ;
                foreach (var c in cuts) { walls += Run(root, wallsMat, side, z, c.x); z = c.y; }
                walls += Run(root, wallsMat, side, z, 360f + DZ);
            }
            // Z7 입구 연결 바닥(Z7_Link, x ±6, z 292~298) 양옆: 넉백으로 옆 낭떠러지에 떨어지지 않게 벽 (평가 1회차)
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                Box(root, "Link_Wall_" + (side < 0 ? "L" : "R"), wallsMat, new Vector3(side * (6f + WallThick * 0.5f), 11f + DY, 293.5f + DZ), new Vector3(WallThick, 6f, 5.2f), false);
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
                // 예고 화살표(warningArrow)는 2026-12-04 롤러 모양 유령으로 바뀌며 없어졌다 → 있을 때만 연결
                var arrowProp = so.FindProperty("warningArrow");
                if (arrowProp != null) arrowProp.objectReferenceValue = arrow;
                so.FindProperty("landingMarker").objectReferenceValue = land;
                so.FindProperty("diagonalChance").floatValue = 0.3f; // 평가 2회차 (사용자 결정): 비스듬 30%
                so.ApplyModifiedProperties();
                extra = "착지 원판 연결, 비스듬 30%";
            }
            extra += "\n" + BuildPit();
            extra += "\n" + BuildRidges();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return "통로 벽 " + walls + ", 홈 6, " + extra;
        }

        // ---- 오르막 아래 낭떠러지 (2026-12-09 빌드 테스트 피드백, 사용자 결정) ----
        // 오르막 시작(z 298) 앞 평지를 3m 잘라 통로 폭 전체 틈을 만든다. 롤러는 여기로 떨어져 사라지고, 사람은 점프로 건넌다(평지 점프 약 4.3m).
        // 빠지면 KillZone → CP_Z7_Entry. 다시 실행해도 같은 결과가 나온다.
        public const float PitMinZ = 295f + DZ, PitMaxZ = 298f + DZ;
        const float LinkMinZ = 292f + DZ, PitSpawnZ = 293.3f + DZ;
        const string LavaMat = "Assets/04_Resources/Map/Stage2/Shaders/M_Stage2_Lava.mat";
        const float PitLavaTop = 5f, PitGlowRange = 8f, PitGlowIntensity = 6f;

        // ---- 오르막 가로 턱 2줄 (2026-12-10 팀 테스트, 사용자 결정) ----
        // 대피 홈(317.4+10k) 사이, 오르막을 20m씩 셋으로 나누는 자리. 높이 0.25m(캐릭터 stepOffset 0.3보다 낮아 걸어서 넘음).
        // 롤러는 턱 충돌체와 부딪히지 않고 DebrisCourse.ridgeZ에서 코드로 튄다. 다시 실행하면 지우고 새로 만든다.
        public static readonly float[] RidgeZ = { 332.4f, 352.4f };
        const float RidgeHeight = 0.25f, RidgeDepth = 0.5f, RidgeEmbed = 0.3f;
        const string RidgeLook = "P_FW01_Ruins_Int_Floor_Trim_2m_01"; // 2.0×0.28×0.61, 긴 축 x

        [MenuItem("VaroGO/Stage2/Z7 오르막 턱 만들기")]
        static void RidgesMenu() => Debug.Log("[Stage2Z7Corridor] " + BuildRidges());

        public static string BuildRidges()
        {
            var stage = GameObject.Find("Stage02_Rough_20261127")?.transform;
            var corridor = stage?.Find("Z7_Narrowing_Roller_Ascent/Z7_Corridor");
            var stoneMat = stage?.Find("Z3_Z5_Link/Rest_Connector")?.GetComponent<MeshRenderer>()?.sharedMaterial;
            if (corridor == null || stoneMat == null) return "턱: Z7_Corridor 또는 Stone 재질 없음";
            var old = corridor.Find("Ridges"); if (old) Undo.DestroyObjectImmediate(old.gameObject);
            var holder = new GameObject("Ridges").transform; Undo.RegisterCreatedObjectUndo(holder.gameObject, "Z7 ridges");
            holder.SetParent(corridor, true);
            var rot = Quaternion.Euler(-Mathf.Atan(Slope) * Mathf.Rad2Deg, 0f, 0f);
            var normal = rot * Vector3.up;
            var cols = new System.Collections.Generic.List<Collider>();
            var log = new System.Text.StringBuilder("턱: ");
            foreach (float z in RidgeZ)
            {
                // 실제 오르막 윗면 (광선, 못 찾으면 계산값)
                float y = RampY(z);
                foreach (var hit in Physics.RaycastAll(new Vector3(0f, y + 5f, z), Vector3.down, 10f, ~0, QueryTriggerInteraction.Ignore))
                    if (!hit.collider.transform.IsChildOf(holder) && Mathf.Abs(hit.point.y - y) < 1f) { y = hit.point.y; break; }
                float thick = RidgeHeight + RidgeEmbed;
                var t = Box(holder, "Ridge_" + z.ToString("F0"), stoneMat, new Vector3(0f, y, z) + normal * (RidgeHeight - thick * 0.5f), new Vector3(Half * 2f, thick, RidgeDepth), true);
                cols.Add(t.GetComponent<Collider>());
                // 겉모습: FW01 바닥 테두리 돌 2m × 5 (회색 상자는 충돌만). 늘린 민무늬 상자는 오르막 돌바닥과 안 어울렸다
                t.GetComponent<MeshRenderer>().enabled = false;
                var look = new GameObject(t.name + "_Look").transform; Undo.RegisterCreatedObjectUndo(look.gameObject, "Z7 ridges");
                look.SetParent(holder, true);
                int n = Mathf.RoundToInt(Half * 2f / 2f);
                for (int i = 0; i < n; i++)
                {
                    float x = -Half + (i + 0.5f) * (Half * 2f / n);
                    Stage2Dresser.Fit(RidgeLook, look, new Vector3(x, y, z) + normal * (RidgeHeight - 0.15f), rot, new Vector3(Half * 2f / n * 1.005f, 0.3f, RidgeDepth));
                }
                log.Append("z " + z + " 바닥 y " + y.ToString("F2") + "; ");
            }
            var dc = Object.FindAnyObjectByType<DebrisCourse>();
            if (dc != null)
            {
                var so = new SerializedObject(dc);
                var zp = so.FindProperty("ridgeZ"); zp.arraySize = RidgeZ.Length;
                for (int i = 0; i < RidgeZ.Length; i++) zp.GetArrayElementAtIndex(i).floatValue = RidgeZ[i];
                var cp = so.FindProperty("ridges"); cp.arraySize = cols.Count;
                for (int i = 0; i < cols.Count; i++) cp.GetArrayElementAtIndex(i).objectReferenceValue = cols[i];
                so.FindProperty("hopChance").floatValue = 0f; // 무작위 튀기 뺌
                so.ApplyModifiedProperties();
                log.Append("롤러 연결, 무작위 튀기 0");
            }
            EditorSceneManager.MarkSceneDirty(corridor.gameObject.scene);
            return log.ToString();
        }

        [MenuItem("VaroGO/Stage2/Z7 오르막 아래 낭떠러지 만들기")]
        public static string BuildPit()
        {
            var stage = GameObject.Find("Stage02_Rough_20261127")?.transform;
            var z7 = stage?.Find("Z7_Narrowing_Roller_Ascent");
            var link = stage?.Find("Z6_Lava_IronSwings/Z7_Link");
            var corridor = z7?.Find("Z7_Corridor");
            if (z7 == null || link == null || corridor == null) return "낭떠러지: Z7_Link 또는 Z7_Corridor 없음";
            var log = new System.Text.StringBuilder("낭떠러지 z " + PitMinZ + "~" + PitMaxZ + ": ");

            // 1) 평지를 z 292~295로 줄인다
            float len = PitMinZ - LinkMinZ;
            Undo.RecordObject(link, "Z7 pit");
            link.position = new Vector3(link.position.x, link.position.y, (LinkMinZ + PitMinZ) * 0.5f);
            link.localScale = new Vector3(link.localScale.x, link.localScale.y, len);

            // 2) 틈 위에 남은 바닥 겉모습(3m 타일 줄)을 지운다
            int tiles = 0;
            var floor = stage.Find("Stage2_Dress/Z6/Floor_Z7_Link");
            if (floor != null)
                for (int i = floor.childCount - 1; i >= 0; i--)
                {
                    var t = floor.GetChild(i);
                    var rs = t.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length == 0) continue;
                    var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                    if (b.center.z > PitMinZ) { Undo.DestroyObjectImmediate(t.gameObject); tiles++; }
                }
            log.Append("바닥 타일 " + tiles + "개 지움, ");

            // 3) 체크포인트: 범위를 남은 평지에 맞추고 부활 자리를 틈에서 떼어 놓는다
            var cp = z7.Find("CP_Z7_Entry");
            if (cp != null)
            {
                var bc = cp.GetComponent<BoxCollider>();
                if (bc != null)
                {
                    Undo.RecordObject(bc, "Z7 pit");
                    float sz = Mathf.Max(0.0001f, cp.lossyScale.z);
                    bc.size = new Vector3(bc.size.x, bc.size.y, len / sz);
                    bc.center = new Vector3(bc.center.x, bc.center.y, ((LinkMinZ + PitMinZ) * 0.5f - cp.position.z) / sz);
                }
                var spawn = cp.Find("Spawn");
                if (spawn != null) { Undo.RecordObject(spawn, "Z7 pit"); spawn.position = new Vector3(spawn.position.x, spawn.position.y, PitSpawnZ); }
                log.Append("체크포인트 부활 자리 z " + PitSpawnZ + ", ");
            }

            // 4) 구덩이: 안쪽 벽(아래가 뚫려 보이지 않게) + 낙사 범위
            var old = corridor.Find("Pit"); if (old) Undo.DestroyObjectImmediate(old.gameObject);
            var pit = new GameObject("Pit").transform; Undo.RegisterCreatedObjectUndo(pit.gameObject, "Z7 pit");
            pit.SetParent(corridor, true);
            var wallsMat = FindMat("Walls");
            float top = link.position.y - link.localScale.y * 0.5f; // 평지 아랫면
            const float bottom = -2f + DY, wallX = 6.6f;
            // 체크포인트 쪽 면, 양옆 면 (오르막 쪽은 오르막 덩어리가 y 0까지 내려와 있다)
            Box(pit, "Pit_Wall_South", wallsMat, new Vector3(0f, (top + bottom) * 0.5f, PitMinZ - 0.6f), new Vector3(wallX * 2f + 1.2f, top - bottom, 1.2f), false);
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? -1f : 1f;
                Box(pit, "Pit_Wall_" + (side < 0 ? "L" : "R"), wallsMat, new Vector3(side * wallX, (8f + DY + bottom) * 0.5f, (PitMinZ + PitMaxZ) * 0.5f), new Vector3(1.2f, 8f + DY - bottom, PitMaxZ - PitMinZ + 0.1f), false);
            }
            // 오르막 쪽 면: 오르막 덩어리의 앞면은 겉모습이 없어 검게 뚫려 보였다 (2026-12-10 용암을 깔며 발견) → 겉모습만 있는 벽 (충돌은 오르막 덩어리가 맡음)
            float rampTop = RampY(PitMaxZ) - 0.05f;
            var north = Box(pit, "Pit_Wall_North", wallsMat, new Vector3(0f, (rampTop + bottom) * 0.5f, PitMaxZ + 0.6f), new Vector3(wallX * 2f + 1.2f, rampTop - bottom, 1.2f), false);
            Object.DestroyImmediate(north.GetComponent<Collider>());
            var kill = new GameObject("Pit_KillZone"); Undo.RegisterCreatedObjectUndo(kill, "Z7 pit");
            kill.transform.SetParent(pit, true);
            kill.transform.position = new Vector3(0f, 3f + DY, (PitMinZ + PitMaxZ) * 0.5f);
            kill.tag = "KillZone";
            var kc = kill.AddComponent<BoxCollider>(); kc.isTrigger = true; kc.size = new Vector3(12f, 4f, PitMaxZ - PitMinZ);
            log.Append("구덩이 벽 4 + KillZone, ");

            // 4-1) 바닥 용암 (2026-12-10 팀 테스트: 출발 발판 아래 빈 곳을 용암으로). Z6 Lava_Death_Surface와 같은 재질·얇은 판, 충돌 없음.
            //      윗면 y PitLavaTop(위 평지보다 5.4m 아래), 죽음은 위 KillZone(y 2.4~6.4)이 맡는다
            var lavaMat = AssetDatabase.LoadAssetAtPath<Material>(LavaMat);
            var lava = GameObject.CreatePrimitive(PrimitiveType.Cube); Undo.RegisterCreatedObjectUndo(lava, "Z7 pit");
            lava.name = "Pit_Lava"; lava.transform.SetParent(pit, true);
            Object.DestroyImmediate(lava.GetComponent<Collider>());
            lava.transform.position = new Vector3(0f, PitLavaTop - 0.1f, (PitMinZ + PitMaxZ) * 0.5f);
            lava.transform.localScale = new Vector3(wallX * 2f - 1.2f, 0.2f, PitMaxZ - PitMinZ + 0.1f);
            var lmr = lava.GetComponent<MeshRenderer>(); if (lavaMat) lmr.sharedMaterial = lavaMat;
            lmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var glow = new GameObject("Pit_LavaGlow"); Undo.RegisterCreatedObjectUndo(glow, "Z7 pit");
            glow.transform.SetParent(pit, true);
            glow.transform.position = new Vector3(0f, PitLavaTop + 1.5f, (PitMinZ + PitMaxZ) * 0.5f);
            var light = glow.AddComponent<Light>(); light.type = LightType.Point; light.color = new Color(1f, 0.3f, 0.05f);
            light.range = PitGlowRange; light.intensity = PitGlowIntensity; light.shadows = LightShadows.None;
            log.Append("용암" + (lavaMat ? "" : "(재질 없음)") + " 윗면 y " + PitLavaTop + ", ");

            // 5) 롤러 값: 사라지는 조건·낭떠러지 범위
            var dc = Object.FindAnyObjectByType<DebrisCourse>();
            if (dc != null)
            {
                var so = new SerializedObject(dc);
                so.FindProperty("pitZ").vector2Value = new Vector2(PitMinZ, PitMaxZ);
                so.FindProperty("despawnZ").floatValue = PitMinZ - 5f;   // 안전망 (보통은 높이로 사라진다)
                so.FindProperty("despawnY").floatValue = PitLavaTop - 1.5f; // 용암에 반쯤 잠긴 뒤 사라짐 (2026-12-10, 전: 5.35)
                so.FindProperty("activeZ").vector2Value = new Vector2(LinkMinZ, so.FindProperty("activeZ").vector2Value.y);
                // 난이도 값(간격·거대 확률·빠르기)은 여기서 덮어쓰지 않는다 (2026-12-09: 옛 값으로 되돌리던 함정). DebrisCourse 기본값·씬 값이 기준
                so.ApplyModifiedProperties();
                log.Append("롤러: 낭떠러지·사라짐·작동 범위");
            }
            EditorSceneManager.MarkSceneDirty(link.gameObject.scene);
            return log.ToString();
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
