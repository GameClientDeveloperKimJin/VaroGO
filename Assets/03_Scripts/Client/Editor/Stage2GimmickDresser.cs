#if UNITY_EDITOR
using System.Linq;
using System.Text;
using HiddenPath.Stage2Z2;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // Stage2 기믹 겉모습 (기존 에셋 채택분): Z2 발판·리프트, Z3 밀기 박스(프리팹), Z3 선반.
    // 동작 컴포넌트·충돌은 그대로 두고 보이는 것만 바꾼다. 다시 실행하면 이전 겉모습을 지우고 새로 만든다.
    public static class Stage2GimmickDresser
    {
        const string MagicPlatformPath = "Assets/04_Resources/KIMJIN_ArtWork/Model/MagicPlatform/MagicPlatform_Visual.prefab";
        // 2026-12-10: 디졸브용 복사본 (원본 KIMJIN_ArtWork/.../M_MagicPlatform_Red·Blue는 그대로, 셰이더 VAROGO/MagicCrystalDissolve)
        const string MatRed = "Assets/04_Resources/Map/Stage2/Materials/M_Z2Platform_Red_Dissolve.mat";
        const string MatBlue = "Assets/04_Resources/Map/Stage2/Materials/M_Z2Platform_Blue_Dissolve.mat";
        const string CratePath = "Assets/04_Resources/Map/TriForge Assets/Fantasy Worlds - Forest/Prefabs/Doodads/P_FW01_Crate_A_02.prefab";
        const string FloorPath = "Assets/04_Resources/Map/TriForge Assets/Fantasy Worlds - Forest/Prefabs/Ruins/Interior/P_FW01_Ruins_Int_Floor_4x4_01.prefab";
        const string TrimPath = "Assets/04_Resources/Map/TriForge Assets/Fantasy Worlds - Forest/Prefabs/Ruins/Interior/P_FW01_Ruins_Int_Floor_Trim_4m_01.prefab";
        const string CrateMatFolder = "Assets/04_Resources/Material/Client/Stage2Crate";
        const string VisualName = "FW_Visual";

        static StringBuilder log;

        static Bounds LocalBounds(GameObject prefab)
        {
            var rs = prefab.GetComponentsInChildren<Renderer>().Where(r => !(r is ParticleSystemRenderer)).ToArray();
            var lg = prefab.GetComponent<LODGroup>();
            if (lg != null && lg.lodCount > 0) rs = lg.GetLODs()[0].renderers.Where(r => r != null).ToArray();
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
        }

        // 프리팹 모양을 월드 상자(center, rot, size)에 맞춰 parent 아래에 둔다(부모 크기가 달라도 월드 모양 유지)
        static GameObject FitWorld(GameObject prefab, Transform parent, Vector3 center, Quaternion rot, Vector3 size)
        {
            var b = LocalBounds(prefab);
            var scale = new Vector3(size.x / b.size.x, size.y / b.size.y, size.z / b.size.z);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
            if (go == null) go = (GameObject)PrefabUtility.InstantiatePrefab(prefab); // 프리팹 편집 중(씬 없음)
            go.transform.localScale = scale; go.transform.rotation = rot;
            go.transform.position = center - rot * Vector3.Scale(b.center, scale);
            go.transform.SetParent(parent, true);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (var l in go.GetComponentsInChildren<Light>(true)) l.enabled = false;
            return go;
        }

        static GameObject Container(Transform parent)
        {
            var old = parent.Find(VisualName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var g = new GameObject(VisualName);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = Vector3.zero; g.transform.localRotation = Quaternion.identity; g.transform.localScale = Vector3.one;
            return g;
        }

        static void SetMaterial(GameObject go, Material m) { foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { var arr = r.sharedMaterials; for (int i = 0; i < arr.Length; i++) arr[i] = m; r.sharedMaterials = arr; } }

        public static string DressAll()
        {
            if (Application.isPlaying) return "Play 중에는 안 됨";
            log = new StringBuilder();
            DressZ2Platforms();
            DressCratePrefabs();
            DressShelves();
            // 유리 칸 테두리는 넣지 않는다 (사용자 결정 2026-11-29: 유리판만, 칸 사이는 살짝 틈) → DressFinish의 RemoveGlassFrames
            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return log.ToString();
        }

        // Z2 발판: 판(Deck)·날개(L_Wing) 모양에 MagicPlatform을 맞추고 역할 색을 입힌다. 표시등(rim)은 남긴다 (이동 화살표 Motion_Glyph는 2026-12-04 삭제).
        static void DressZ2Platforms()
        {
            var mp = AssetDatabase.LoadAssetAtPath<GameObject>(MagicPlatformPath);
            var red = AssetDatabase.LoadAssetAtPath<Material>(MatRed); var blue = AssetDatabase.LoadAssetAtPath<Material>(MatBlue);
            var floor = AssetDatabase.LoadAssetAtPath<GameObject>(FloorPath);
            int n = 0, lifts = 0;
            foreach (var p in Object.FindObjectsByType<Z2Platform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var av = p.visible; if (av == null) continue;
                if (p.role == VaroGO.Shared.PlayerRole.None)
                {
                    // 입구 리프트(돌 판) → 돌바닥 타일. 판 자체가 visible이라 그 아래에 둔다(꺼질 때 같이 꺼짐)
                    var g = Container(av);
                    var t = av; var liftLook = FitWorld(floor, g.transform, t.position, t.rotation, t.lossyScale);
                    // 리프트는 움직인다: Ruins 바닥 프리팹은 원래 전부 Static이라, 그대로 두면 빌드에서 겉모습만 아래에 남고 충돌만 올라간다
                    // ("허공인데 서 있었다" — 2026-12-09 빌드 테스트)
                    foreach (var st in liftLook.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(st.gameObject, 0);
                    var mr = av.GetComponent<MeshRenderer>(); if (mr) mr.enabled = false;
                    lifts++; continue;
                }
                var mat = p.role == VaroGO.Shared.PlayerRole.A_Red ? red : blue;
                RemoveWing(p);
                var c = Container(av);
                foreach (Transform part in av)
                {
                    if (part.name == VisualName) continue;
                    var r = part.GetComponent<MeshRenderer>(); if (r == null) continue;
                    if (part.name == "Deck")
                    {
                        var go = FitWorld(mp, c.transform, part.position, part.rotation, part.lossyScale);
                        SetMaterial(go, mat); go.name = "Magic_" + part.name;
                        r.enabled = false;
                    }
                    else if (part.name == "Rim") r.enabled = false; // MagicPlatform 모양에 테두리가 있다
                }
                n++;
            }
            log.AppendLine("Z2 발판 " + n + "개, 입구 리프트 " + lifts + "개");
        }

        // 발판 옆 작은 날개 판(기획자 Z2CoopBuilder가 만든 L_Wing) 삭제: 큰 판 하나만 둔다 (사용자 결정 2026-12-09).
        // 겉모습(Active_Visual/L_Wing·Wing_Edge, 겉모습 묶음의 Magic_L_Wing)·충돌(L_Wing_Collision)·감지(L_Wing_Sensor)를 지우고 surfaces에서 뺀다.
        // 주의: 기획자 빌더(Assets/Stage2_Z2/Editor/Z2CoopBuilder.cs)를 다시 돌리면 날개가 다시 생긴다.
        public static int RemoveWing(Z2Platform p)
        {
            int removed = 0;
            foreach (var t in p.GetComponentsInChildren<Transform>(true).Where(t => t != p.transform &&
                     (t.name == "L_Wing" || t.name == "Wing_Edge" || t.name == "Magic_L_Wing" || t.name == "L_Wing_Collision" || t.name == "L_Wing_Sensor")).ToList())
            { Undo.DestroyObjectImmediate(t.gameObject); removed++; }
            if (p.surfaces != null && p.surfaces.Any(s => s == null))
            {
                Undo.RecordObject(p, "Remove Wing");
                p.surfaces = p.surfaces.Where(s => s != null).ToArray();
                EditorUtility.SetDirty(p);
            }
            return removed;
        }

        static Material CrateMat(string role, Material src)
        {
            if (!AssetDatabase.IsValidFolder(CrateMatFolder)) AssetDatabase.CreateFolder("Assets/04_Resources/Material/Client", "Stage2Crate");
            string path = CrateMatFolder + "/M_Stage2Crate_" + role + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(src); AssetDatabase.CreateAsset(m, path); }
            m.CopyPropertiesFromMaterial(src);
            var tint = role == "Red" ? new Color(1f, 0.35f, 0.3f, 1) : new Color(0.35f, 0.55f, 1f, 1);
            if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
            if (m.HasProperty("_BaseColorSaturation")) m.SetFloat("_BaseColorSaturation", 1.4f);
            EditorUtility.SetDirty(m);
            return m;
        }

        // Z3 밀기 박스 프리팹(Net·Client 각 4종): 회색 큐브(Visual)의 렌더러를 지우고 그 상자 크기에 FW01 상자를 맞춘다.
        // 렌더러를 끄지 않고 지우는 이유: 전용 박스의 MagicVisibility가 자식 렌더러를 모두 켜고 끈다.
        static void DressCratePrefabs()
        {
            var crate = AssetDatabase.LoadAssetAtPath<GameObject>(CratePath);
            var srcMat = crate.GetComponentInChildren<Renderer>().sharedMaterial;
            string[] prefabs =
            {
                "Assets/02_Prefabs/Net/Level/Obstacles/PushCrate_1Step_Net.prefab", "Assets/02_Prefabs/Net/Level/Obstacles/PushCrate_2Step_Net.prefab",
                "Assets/02_Prefabs/Net/Level/Obstacles/PushCrate_RedOnly_Net.prefab", "Assets/02_Prefabs/Net/Level/Obstacles/PushCrate_BlueOnly_Net.prefab",
                "Assets/02_Prefabs/Client/Level/Obstacles/PushCrate_1Step.prefab", "Assets/02_Prefabs/Client/Level/Obstacles/PushCrate_2Step.prefab",
                "Assets/02_Prefabs/Client/Level/Obstacles/PushCrate_RedOnly.prefab", "Assets/02_Prefabs/Client/Level/Obstacles/PushCrate_BlueOnly.prefab",
            };
            foreach (var path in prefabs)
            {
                var rootGo = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var v = rootGo.transform.Find("Visual");
                    var mr = v.GetComponent<MeshRenderer>(); var mf = v.GetComponent<MeshFilter>();
                    if (mr) Object.DestroyImmediate(mr);
                    if (mf) Object.DestroyImmediate(mf);
                    var c = Container(v);
                    var size = v.lossyScale; var center = v.position;
                    bool two = path.Contains("2Step");
                    int stack = two ? 2 : 1;
                    for (int i = 0; i < stack; i++)
                    {
                        var cc = center + Vector3.up * (size.y * ((i + 0.5f) / stack - 0.5f));
                        var go = FitWorld(crate, c.transform, cc, i == 1 ? Quaternion.Euler(0, 90, 0) : Quaternion.identity, i == 1 ? new Vector3(size.z, size.y / stack, size.x) : new Vector3(size.x, size.y / stack, size.z));
                        go.name = "Crate_" + i;
                        if (path.Contains("RedOnly")) SetMaterial(go, CrateMat("Red", srcMat));
                        if (path.Contains("BlueOnly")) SetMaterial(go, CrateMat("Blue", srcMat));
                    }
                    PrefabUtility.SaveAsPrefabAsset(rootGo, path);
                    log.AppendLine("박스 프리팹: " + path);
                }
                finally { PrefabUtility.UnloadPrefabContents(rootGo); }
            }
        }

        // 유리 칸 테두리 없애기 (사용자 결정 2026-11-29): 유리판만 두고 칸 사이는 살짝 틈.
        // 씬의 FW01 테두리(Stage2_Dress/Z1_GlassFrames)와 세트 프리팹의 FW_Frame을 지우고, 원래 가는 막대(Frame)도 꺼 둔다.
        public static string RemoveGlassFrames()
        {
            var root = GameObject.Find("Stage02_Rough_20261127").transform;
            var old = root.Find("Stage2_Dress/Z1_GlassFrames"); if (old != null) Object.DestroyImmediate(old.gameObject);
            int off = 0;
            foreach (Transform t in root.Find("Z1_GlassMemory_5x6/Bridge_30_GlassTiles_SWITCH_OFF"))
                if (t.name == "Frame") { var mr = t.GetComponent<MeshRenderer>(); if (mr && mr.enabled) { mr.enabled = false; } off++; }
            foreach (var path in new[] { "Assets/02_Prefabs/Client/Level/Magic/Set_GlassBridge_5x5.prefab", "Assets/02_Prefabs/Net/Level/Magic/Set_GlassBridge_5x5_Net.prefab" })
            {
                var pr = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    foreach (var t in pr.GetComponentsInChildren<Transform>(true).ToList())
                    {
                        if (t == null) continue;
                        if (t.name == "FW_Frame") Object.DestroyImmediate(t.gameObject);
                        else if (t.name == "Frame") { var mr = t.GetComponent<MeshRenderer>(); if (mr) mr.enabled = false; }
                    }
                    PrefabUtility.SaveAsPrefabAsset(pr, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(pr); }
            }
            return "유리 테두리 없앰 (막대 " + off + "개 숨김, 세트 프리팹 2개)";
        }

        // (사용 안 함) Z1 유리 칸 테두리(칸마다 가는 막대 4개, 충돌 없음) → FW01 돌 테두리. 유리판(Glass_R*_C*)은 GlassBridge가 직접 다루므로 건드리지 않는다.
        static void DressGlassFrames()
        {
            var trim = AssetDatabase.LoadAssetAtPath<GameObject>(TrimPath);
            var bridge = GameObject.Find("Stage02_Rough_20261127/Z1_GlassMemory_5x6/Bridge_30_GlassTiles_SWITCH_OFF");
            var dress = GameObject.Find("Stage02_Rough_20261127").transform.Find("Stage2_Dress");
            var old = dress.Find("Z1_GlassFrames"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var g = new GameObject("Z1_GlassFrames").transform; g.SetParent(dress, false);
            int n = 0;
            foreach (Transform t in bridge.transform)
            {
                if (t.name != "Frame") continue;
                var s = t.lossyScale; bool alongZ = s.z > s.x; float len = alongZ ? s.z : s.x;
                var rot = alongZ ? Quaternion.Euler(0, 90, 0) : Quaternion.identity; // 테두리 모듈은 로컬 x가 길이
                var go = FitWorld(trim, g, t.position + Vector3.up * 0.02f, rot, new Vector3(len + 0.22f, 0.12f, 0.24f));
                go.name = "Frame";
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var mr = t.GetComponent<MeshRenderer>(); if (mr) mr.enabled = false;
                n++;
            }
            log.AppendLine("유리 칸 테두리 " + n + "개");
        }

        // 마무리: 유리판 재질, 문턱, 바닥 안내 표시, 관측대 빛
        const string GlassMatPath = "Assets/04_Resources/Material/Client/Stage2Glass/M_Stage2_Glass.mat";
        const string RuneMatPath = "Assets/04_Resources/Material/Client/Stage2Glass/M_Stage2_GuideRune.mat";

        // VARCO 유리판(2026-12-04)이 있으면 그 공용 유리 재질을 그대로 쓴다 (색·투명도는 재질 파일에서 직접 조절)
        const string VarcoGlassMatPath = "Assets/04_Resources/Material/Client/Z1GlassTile/M_Z1Glass_Common.mat";

        static Material GlassMat()
        {
            var varco = AssetDatabase.LoadAssetAtPath<Material>(VarcoGlassMatPath);
            if (varco != null) return varco;
            if (!AssetDatabase.IsValidFolder("Assets/04_Resources/Material/Client/Stage2Glass")) AssetDatabase.CreateFolder("Assets/04_Resources/Material/Client", "Stage2Glass");
            var m = AssetDatabase.LoadAssetAtPath<Material>(GlassMatPath);
            if (m == null)
            {
                // 기획자 유리(Stage2_Rough/Materials/Glass)를 복사해 시작 (투명 설정·키워드가 이미 맞음)
                m = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Stage2_Rough/Materials/Glass.mat"));
                AssetDatabase.CreateAsset(m, GlassMatPath);
            }
            m.SetColor("_BaseColor", new Color(0.62f, 0.86f, 1f, 0.38f)); // 맑게: 아래 구덩이가 비쳐 보이게
            m.SetFloat("_Smoothness", 0.85f); // 0.95면 옆 횃불 빛이 한 칸에 강하게 맺혀 탑뷰에서 힌트처럼 보였다 (평가 2회차)
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", new Color(0.07f, 0.15f, 0.24f)); // 어두운 홀에서도 판 모양이 읽히게 약하게
            // 달빛 반짝임(스펙큘러)이 탑뷰에서 한 칸에 크게 맺혀 힌트처럼 보였다 (평가 2회차) → 끈다. 환경 반사는 유리 느낌이라 둔다
            m.SetFloat("_SpecularHighlights", 0f); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m.SetFloat("_EnvironmentReflections", 1f); m.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material RuneMat()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(RuneMatPath);
            if (m == null) { m = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Stage2_Rough/Materials/Look_GoldRune.mat")); AssetDatabase.CreateAsset(m, RuneMatPath); }
            m.SetColor("_BaseColor", new Color(0.42f, 0.3f, 0.12f, 1));
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", new Color(0.32f, 0.18f, 0.04f)); // 은은하게 빛나는 안내 룬 (어두운 바닥에서 보일 만큼만)
            EditorUtility.SetDirty(m);
            return m;
        }

        public static string DressFinish()
        {
            if (Application.isPlaying) return "Play 중에는 안 됨";
            var sb = new StringBuilder();
            var root = GameObject.Find("Stage02_Rough_20261127").transform;
            var glass = GlassMat(); var rune = RuneMat();

            // 유리판 30칸 (GlassBridge가 깨진 조각에도 이 재질을 그대로 쓴다)
            int g = 0;
            foreach (Transform t in root.Find("Z1_GlassMemory_5x6/Bridge_30_GlassTiles_SWITCH_OFF"))
                if (t.name.StartsWith("Glass_R")) { t.GetComponent<MeshRenderer>().sharedMaterial = glass; g++; }
            sb.AppendLine("유리판 " + g + "칸");
            sb.AppendLine(RemoveGlassFrames());

            // 문턱(Route 색 판) → 돌 문지방. 문틀 아치가 이미 길을 알려 준다
            var trim = AssetDatabase.LoadAssetAtPath<GameObject>(TrimPath);
            var dress = root.Find("Stage2_Dress");
            var old = dress.Find("Finish"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var fin = new GameObject("Finish").transform; fin.SetParent(dress, false);
            foreach (var t in root.GetComponentsInChildren<Transform>(false).Where(x => x.name.EndsWith("_Threshold")).ToList())
            {
                var r = t.GetComponent<MeshRenderer>(); if (r == null) continue;
                var s = t.lossyScale;
                FitWorld(trim, fin, t.position + Vector3.up * 0.02f, t.rotation, new Vector3(s.x, 0.12f, s.z)).name = "Sill_" + t.parent.name;
                r.enabled = false;
            }
            sb.AppendLine("문턱 → 돌 문지방");

            // 바닥 안내 표시(화살표·착지·구조 대기·쌓기 자리)는 쓰지 않는다 (2026-12-04 사용자 결정: 스테이지2 안내 표시 전부 삭제).
            // 기획자 빌더를 다시 돌려 생겼으면 여기서 지운다
            int marks = 0;
            foreach (var t in root.GetComponentsInChildren<Transform>(true).Where(x => x.name.StartsWith("To_Storage_Arrow")
                || x.name == "Drop_Landing_Marker" || x.name == "Rescue_Floor_Mark" || x.name == "Stack_Target_Footprint").ToList())
            { Object.DestroyImmediate(t.gameObject); marks++; }
            sb.AppendLine("안내 표시 " + marks + "개 삭제");

            // 관측대 수정구 빛(작은 푸른 점광원, 그림자 없음)
            var console = root.Find("Z1_GlassMemory_5x6/Observation_Console");
            var lg = new GameObject("Console_OrbLight"); lg.transform.SetParent(fin, false);
            lg.transform.position = new Vector3(console.position.x, 1.9f, console.position.z);
            var l = lg.AddComponent<Light>(); l.type = LightType.Point; l.range = 4f; l.intensity = 2.5f; l.color = new Color(0.45f, 0.75f, 1f); l.shadows = LightShadows.None;
            sb.AppendLine("관측대 빛 추가");

            // Z3 창고 가운데 보조광: 벽 횃불이 닿지 않아 박스가 안 보이던 곳 (URP 점광원은 거리 제곱으로 약해져 5m 높이·세기 12)
            foreach (var p in new[] { new Vector3(-70, 11, 92), new Vector3(-56, 11, 98), new Vector3(-43, 11, 90) })
            {
                var fl = new GameObject("Z3_FillLight"); fl.transform.SetParent(fin, false); fl.transform.position = p;
                var li = fl.AddComponent<Light>(); li.type = LightType.Point; li.range = 16f; li.intensity = 12f; li.color = new Color(1f, 0.78f, 0.55f); li.shadows = LightShadows.None;
            }
            sb.AppendLine("Z3 창고 보조광 3개");

            // (평가 1회차) Z3 위층 갤러리가 너무 어두움 → 갤러리 조명을 바닥 가까이·세게
            foreach (var gl in root.Find("Z3_Warehouse_Puzzle").GetComponentsInChildren<Light>(true).Where(x => x.name == "Gallery_Light"))
            {
                Undo.RecordObject(gl, "Finish"); Undo.RecordObject(gl.transform, "Finish");
                gl.intensity = 12f; gl.range = 16f;
                var gp = gl.transform.position; gl.transform.position = new Vector3(gp.x, 16.3f, gp.z);
            }
            // (평가 1회차) 출구 다리가 어둠 속으로 끝남 → 다리 양옆 횃불 2개 + 착지 발판 빛
            var torchPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/04_Resources/Map/TriForge Assets/Fantasy Worlds - Forest/Prefabs/Doodads/P_FW01_StandingTorch_Lit_01.prefab");
            var tb = LocalBounds(torchPrefab);
            foreach (var tp in new[] { new Vector3(-21f, 13.2f, 116.1f), new Vector3(-10f, 13.2f, 119.9f) })
            {
                var tgo = FitWorld(torchPrefab, fin, tp + Vector3.up * (tb.size.y * 0.5f), Quaternion.identity, tb.size); tgo.name = "BridgeTorch";
                var tl = new GameObject("BridgeTorch_Light"); tl.transform.SetParent(fin, false); tl.transform.position = tp + Vector3.up * (tb.size.y + 0.1f);
                var li = tl.AddComponent<Light>(); li.type = LightType.Point; li.range = 10f; li.intensity = 8f; li.color = new Color(1f, 0.55f, 0.22f); li.shadows = LightShadows.None;
            }
            var land = new GameObject("Landing_Light"); land.transform.SetParent(fin, false); land.transform.position = new Vector3(-5f, 9.5f, 118f);
            var ll = land.AddComponent<Light>(); ll.type = LightType.Point; ll.range = 12f; ll.intensity = 10f; ll.color = new Color(1f, 0.72f, 0.4f); ll.shadows = LightShadows.None;
            sb.AppendLine("Z3 위층 조명 강화, 출구 다리 횃불 2개, 착지 발판 빛");

            // 세트 프리팹 유리판에도 같은 재질
            foreach (var path in new[] { "Assets/02_Prefabs/Client/Level/Magic/Set_GlassBridge_5x5.prefab", "Assets/02_Prefabs/Net/Level/Magic/Set_GlassBridge_5x5_Net.prefab" })
            {
                var pr = PrefabUtility.LoadPrefabContents(path);
                try { foreach (var t in pr.GetComponentsInChildren<Transform>(true)) if (t.name.StartsWith("Glass_R")) { var mr = t.GetComponent<MeshRenderer>(); if (mr) mr.sharedMaterial = glass; } PrefabUtility.SaveAsPrefabAsset(pr, path); }
                finally { PrefabUtility.UnloadPrefabContents(pr); }
            }
            sb.AppendLine("유리 다리 세트 프리팹 2개 재질 갱신");
            AssetDatabase.SaveAssets();
            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return sb.ToString();
        }

        // Z3 위층 선반(나무 상자 모양 충돌) → FW01 상자 2x2로 쌓은 모양
        static void DressShelves()
        {
            var crate = AssetDatabase.LoadAssetAtPath<GameObject>(CratePath);
            int n = 0;
            foreach (var t in GameObject.Find("Stage02_Rough_20261127/Z3_Warehouse_Puzzle").transform.Cast<Transform>().Where(x => x.name == "Upper_Supply_Shelf").ToList())
            {
                var c = Container(t);
                var s = t.lossyScale; var rot = t.rotation;
                for (int i = 0; i < 2; i++)
                    for (int j = 0; j < 2; j++)
                    {
                        var local = new Vector3((i + 0.5f) / 2 - 0.5f, (j + 0.5f) / 2 - 0.5f, 0);
                        var go = FitWorld(crate, c.transform, t.TransformPoint(local), rot * Quaternion.Euler(0, (i + j) % 2 == 0 ? 0 : 180, 0), new Vector3(s.x / 2 * 0.97f, s.y / 2 * 0.98f, s.z));
                        go.name = "Crate";
                    }
                var mr = t.GetComponent<MeshRenderer>(); if (mr) mr.enabled = false;
                n++;
            }
            log.AppendLine("선반 " + n + "개");
        }
    }
}
#endif
