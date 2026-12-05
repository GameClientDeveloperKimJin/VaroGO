#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // Stage2에 남은 기본 도형(소품·구조 장식)을 FW01 프리팹으로 바꾼다 (2026-12-05 사용자 요청: "Stage2 모든 기본에셋을 제작에셋으로", 범위 A+B+C).
    // 규칙은 Stage2Dresser와 같다: 원래 도형의 충돌·이름·위치는 그대로, MeshRenderer만 끈다. 겉모습은 Stage2_Dress/Props_FW01 아래.
    // 기믹이 켜고 끄는 물체(Z3 창살·출구 문)는 그 물체의 자식(_Dress)으로 달아 같이 켜지고 꺼지게 한다.
    // 그대로 두는 것(기능·효과용): 용암·심연 면, 용암탄·경고 원판, 문 색 판·룬, 유물 안내판, 구역 입구 표시, 작동 표시등, Z8 둥근 바닥, 천장 판(FW01 천장 모듈 뒤 배경).
    // VARCO로 바꾸는 것(발판·골·유물·봉인·깃발)은 DressVarco에서 따로 한다.
    public static class Stage2PropDresser
    {
        const string RootName = "Stage02_Rough_20261127";
        const string GroupName = "Props_FW01";
        const string MoverDress = "_Dress";

        const string Beam = "P_FW01_Prison_Beam_01";      // 철 들보 (0.13×2.09×0.16, 긴 축 y)
        const string BeamThin = "P_FW01_Prison_Beam_02";  // 가는 철 들보
        const string Joint = "P_FW01_Prison_Beam_Joint_01";
        const string LinkA = "P_FW01_Chainlink_01", LinkB = "P_FW01_Chainlink_02";
        const string Wall = "P_FW01_Ruins_Int_Wall_A_4x6_01"; // 높은 곳 장식 벽: Stage2Dresser 위쪽 줄 규칙과 같은 단순한 벽 (삼각형 464)
        const string Grille = "P_FW01_Prison_Wall_4x4_01";

        // 이 도구가 끄는 도형 이름 (되돌리기용)
        static readonly string[] Handled = { "Hanging_Chain", "Bridge_Frame_Post", "Barrel", "Hoop", "Iron_Masonry_Band", "Lift_Guide_Tower", "Shuttle_Suspended_Rail",
            "Upper_Exit_Trim", "Lift_Height_Marker", "Shuttle_Stop", "UpperHall_Frieze", "UpperSanctum_Wall", "Rescue_Grille", "Reunion_Exit_Gate" };

        static StringBuilder log;

        [MenuItem("VaroGO/Stage2/기본 도형 → FW01 소품·구조")]
        static void DressMenu() => Debug.Log("[Stage2PropDresser] " + Dress());

        public static string Dress()
        {
            if (Application.isPlaying) return "Play 중에는 안 됨";
            var root = GameObject.Find(RootName)?.transform;
            if (root == null) return "Stage2 루트 없음";
            log = new StringBuilder();
            Restore(root);
            var dressRoot = root.Find("Stage2_Dress");
            var parent = Stage2Dresser.NewChild(dressRoot, GroupName);
            var counts = new Dictionary<string, int>();
            void Count(string k) => counts[k] = counts.TryGetValue(k, out var c) ? c + 1 : 1;

            int barrel = 0;
            foreach (var t in Targets(root).ToList())
            {
                string n = BaseName(t.name);
                switch (n)
                {
                    case "Hanging_Chain": ChainAlong(parent, t); break;
                    case "Bridge_Frame_Post": Stage2Dresser.Fit(Beam, parent, t.position, t.rotation, new Vector3(t.lossyScale.x, t.lossyScale.y, t.lossyScale.z)).name = "Post"; break;
                    case "Barrel": Stage2Dresser.FitBox(barrel++ % 2 == 0 ? "P_FW01_Barrel_A_01" : "P_FW01_Barrel_B_01", parent, Bounds(t)); break;
                    case "Hoop": break; // FW01 술통에 테가 있다
                    case "Iron_Masonry_Band": Frame(parent, t); break;
                    case "Lift_Guide_Tower": case "Shuttle_Suspended_Rail": case "Upper_Exit_Trim": BeamTiled(parent, t, 2f); break;
                    case "Lift_Height_Marker": case "Shuttle_Stop":
                        {
                            // 높이 눈금·멈춤 쇠: 모양은 철 이음쇠, 색은 원래 금색 그대로(읽기 쉽게)
                            var go = Stage2Dresser.Fit(Joint, parent, t.position, t.rotation, t.lossyScale); go.name = n;
                            var mat = t.GetComponent<MeshRenderer>().sharedMaterial;
                            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true)) r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray();
                            break;
                        }
                    case "UpperHall_Frieze": case "UpperSanctum_Wall": FitOriented(Wall, parent, t).name = n; break;
                    case "Rescue_Grille": case "Reunion_Exit_Gate":
                        FitOriented(Grille, Stage2Dresser.MoverHolder(t), t).name = n == "Rescue_Grille" ? "Grille" : "ExitGrille"; break;
                    default: continue;
                }
                Stage2Dresser.Hide(t);
                Count(n);
            }
            foreach (var mr in parent.GetComponentsInChildren<MeshRenderer>(true))
                GameObjectUtility.SetStaticEditorFlags(mr.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return string.Join(", ", counts.Select(kv => kv.Key + " " + kv.Value)) + "\n" + log;
        }

        // 켜져 있는 기본 도형 중 이 도구 대상
        static IEnumerable<Transform> Targets(Transform root)
        {
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!mr.enabled) continue;
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || !AssetDatabase.GetAssetPath(mf.sharedMesh).Contains("unity default resources")) continue;
                if (Handled.Contains(BaseName(mr.name))) yield return mr.transform;
            }
        }

        static string BaseName(string n) => System.Text.RegularExpressions.Regex.Replace(n, @"[_ ]?\(?\d+\)?$", "");
        static Bounds Bounds(Transform t) => t.GetComponent<Renderer>().bounds;

        // 프리팹을 도형의 회전·크기에 맞춘다. 높이(y)는 그대로 두고, 수평 두 축은 얇은 축끼리 맞춘다.
        static GameObject FitOriented(string prefab, Transform parent, Transform t)
        {
            var b = Stage2Dresser.LocalBounds(prefab);
            var s = t.lossyScale;
            bool prefabThinX = b.size.x < b.size.z, targetThinX = s.x < s.z;
            var rot = t.rotation * (prefabThinX == targetThinX ? Quaternion.identity : Quaternion.Euler(0, 90, 0));
            var size = prefabThinX == targetThinX ? s : new Vector3(s.z, s.y, s.x);
            return Stage2Dresser.Fit(prefab, parent, t.position, rot, size);
        }

        // 긴 축을 따라 철 들보를 약 seg m 간격으로 이어 붙인다 (늘림이 심하지 않게)
        static void BeamTiled(Transform parent, Transform t, float seg)
        {
            var s = t.lossyScale;
            int ax = s.x >= s.y && s.x >= s.z ? 0 : s.y >= s.z ? 1 : 2;
            var axes = new[] { Vector3.right, Vector3.up, Vector3.forward };
            var rot = t.rotation * Quaternion.FromToRotation(Vector3.up, axes[ax]);
            float len = s[ax]; int n = Mathf.Max(1, Mathf.RoundToInt(len / seg));
            float thick = (s.x + s.y + s.z - len) * 0.5f;
            var g = Stage2Dresser.NewChild(parent, "Beam_" + t.name);
            for (int i = 0; i < n; i++)
            {
                var local = Vector3.zero; local[ax] = (i + 0.5f) / n - 0.5f;
                Stage2Dresser.Fit(Beam, g, t.TransformPoint(local), rot, new Vector3(thick, len / n * 1.01f, thick));
            }
        }

        // 납작한 정사각 철판(기둥 띠) → 네 변을 가는 철 들보로 두른 테
        static void Frame(Transform parent, Transform t)
        {
            var s = t.lossyScale; var g = Stage2Dresser.NewChild(parent, "Band_" + t.name);
            float th = Mathf.Max(0.1f, s.y);
            for (int side = 0; side < 4; side++)
            {
                bool alongX = side < 2; float sign = side % 2 == 0 ? 1 : -1;
                var offset = alongX ? new Vector3(0, 0, (s.z * 0.5f - th * 0.5f) * sign) : new Vector3((s.x * 0.5f - th * 0.5f) * sign, 0, 0);
                var rot = t.rotation * Quaternion.FromToRotation(Vector3.up, alongX ? Vector3.right : Vector3.forward);
                Stage2Dresser.Fit(BeamThin, g, t.position + t.rotation * offset, rot, new Vector3(th, alongX ? s.x : s.z, th));
            }
        }

        // 사슬 도막: 긴 축을 따라 FW01 고리를 엇갈려 잇는다
        static void ChainAlong(Transform parent, Transform t)
        {
            var s = t.lossyScale;
            int ax = s.x >= s.y && s.x >= s.z ? 0 : s.y >= s.z ? 1 : 2;
            var axes = new[] { Vector3.right, Vector3.up, Vector3.forward };
            var dir = t.rotation * axes[ax];
            var lb = Stage2Dresser.LocalBounds(LinkA);
            const float k = 0.9f;
            float pitch = lb.size.y * k * 0.72f, len = s[ax];
            int n = Mathf.Max(1, Mathf.CeilToInt(len / pitch));
            var g = Stage2Dresser.NewChild(parent, "Chain_" + t.name);
            var baseRot = Quaternion.FromToRotation(Vector3.up, dir);
            for (int i = 0; i < n; i++)
            {
                var p = t.position + dir * (((i + 0.5f) / n - 0.5f) * len);
                var rot = Quaternion.AngleAxis(i % 2 == 0 ? 0 : 90, dir) * baseRot;
                Stage2Dresser.Fit(i % 2 == 0 ? LinkA : LinkB, g, p, rot, lb.size * k);
            }
        }

        // ── VARCO 모델 (2026-12-05) ───────────────────────────────
        // 모델 Assets/04_Resources/Model/<이름>/<이름>.fbx → 텍스처 추출, 재질 Material/Client/<이름>/, 겉모습 프리팹 <이름>_Visual.prefab
        const string ModelDir = "Assets/04_Resources/Model/";
        const string MatDir = "Assets/04_Resources/Material/Client/";
        const string VarcoGroup = "VARCO_S2";
        static readonly string[] VarcoHandled = { "JointArrival_A", "JointArrival_B", "Spawn_A", "Spawn_B", "GoalMarker", "Banner", "Banner_Rod", "Diamond_Emblem" };

        // fbx를 이미 같은 경로에 복사해 둔 뒤 부른다. tint가 있으면 색 변형 재질(이름_suffix)도 만든다.
        public static string ImportModel(string name, float emission = 0f, Color? emissionColor = null)
        {
            string dir = ModelDir + name + "/", fbx = dir + name + ".fbx";
            var imp = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (imp == null) return "fbx 없음: " + fbx;
            imp.bakeAxisConversion = true;
            imp.materialImportMode = ModelImporterMaterialImportMode.None;
            imp.importCameras = false; imp.importLights = false; imp.importAnimation = false;
            imp.SaveAndReimport();
            imp.ExtractTextures(dir);
            AssetDatabase.Refresh();
            Texture2D baseTex = null, normalTex = null;
            foreach (var g in AssetDatabase.FindAssets("t:Texture2D", new[] { dir.TrimEnd('/') }))
            {
                var p = AssetDatabase.GUIDToAssetPath(g); var low = System.IO.Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
                if (low.Contains("normal")) { var ti = (TextureImporter)AssetImporter.GetAtPath(p); if (ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); } normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(p); }
                else if (low.Contains("base") || low.Contains("color") || low.Contains("albedo") || low.Contains("diffuse")) baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
            }
            var mat = MakeMat(name, "M_" + name, baseTex, normalTex, Color.white, emission, emissionColor ?? Color.white);
            // 겉모습 프리팹: 빈 뿌리 + 모델(재질 입힘). 원점 = 모델 바닥 가운데(내보낼 때 pivot 바닥)
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var rootGo = new GameObject(name + "_Visual");
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model, rootGo.transform);
            foreach (var r in inst.GetComponentsInChildren<MeshRenderer>(true)) r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray();
            int tris = inst.GetComponentsInChildren<MeshFilter>(true).Sum(f => f.sharedMesh ? f.sharedMesh.triangles.Length / 3 : 0);
            var b = new Bounds(); bool first = true;
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true)) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            PrefabUtility.SaveAsPrefabAsset(rootGo, dir + name + "_Visual.prefab");
            Object.DestroyImmediate(rootGo);
            return $"{name}: 삼각형 {tris}, 크기 {b.size:F2}, 중심 {b.center:F2}, 결 {(baseTex ? baseTex.name : "없음")}, 노멀 {(normalTex ? normalTex.name : "없음")}";
        }

        static Material MakeMat(string name, string matName, Texture baseTex, Texture normalTex, Color tint, float emission, Color emissionColor)
        {
            System.IO.Directory.CreateDirectory(MatDir + name);
            string path = MatDir + name + "/" + matName + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, path); }
            mat.SetTexture("_BaseMap", baseTex); mat.SetColor("_BaseColor", tint);
            if (normalTex) { mat.SetTexture("_BumpMap", normalTex); mat.EnableKeyword("_NORMALMAP"); }
            mat.SetFloat("_Smoothness", 0.15f);
            if (emission > 0)
            {
                // 결 그림을 발광 지도로: 밝은 부분(수정·룬)만 빛난다. GI 플래그가 None이면 URP가 저장 때 발광을 끈다
                mat.SetTexture("_EmissionMap", baseTex);
                mat.SetColor("_EmissionColor", emissionColor * emission);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                mat.EnableKeyword("_EMISSION");
            }
            else { mat.DisableKeyword("_EMISSION"); mat.SetColor("_EmissionColor", Color.black); }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // 기본 재질을 바탕으로 색 변형 재질
        static Material Variant(string name, string suffix, Color tint, float emission, Color emissionColor)
        {
            var src = AssetDatabase.LoadAssetAtPath<Material>(MatDir + name + "/M_" + name + ".mat");
            return MakeMat(name, "M_" + name + "_" + suffix, src.GetTexture("_BaseMap"), src.GetTexture("_BumpMap"), tint, emission, emissionColor);
        }

        static GameObject Visual(string name) => AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir + name + "/" + name + "_Visual.prefab");

        // 겉모습 프리팹을 놓는다: 수평 지름 width에 맞춰 고르게 키우고, height>0이면 높이만 따로 맞춘다. 바닥 = bottomY
        static GameObject Place(GameObject prefab, Transform parent, Vector3 center, float bottomY, Quaternion rot, float width, float height = 0f)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.rotation = rot; go.transform.localScale = Vector3.one;
            var b = RenderBounds(go);
            float k = width / Mathf.Max(b.size.x, b.size.z);
            float ky = height > 0 ? height / b.size.y : k;
            go.transform.localScale = new Vector3(k, ky, k);
            b = RenderBounds(go);
            go.transform.position += new Vector3(center.x - b.center.x, bottomY - b.min.y, center.z - b.center.z);
            return go;
        }

        static Bounds RenderBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true); var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
        }

        static void SetMat(GameObject go, Material m) { foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true)) r.sharedMaterials = Enumerable.Repeat(m, r.sharedMaterials.Length).ToArray(); }

        [MenuItem("VaroGO/Stage2/기본 도형 → VARCO 모델 (발판·골·유물·봉인·깃발)")]
        static void DressVarcoMenu() => Debug.Log("[Stage2PropDresser] " + DressVarco());

        public static string DressVarco()
        {
            if (Application.isPlaying) return "Play 중에는 안 됨";
            var root = GameObject.Find(RootName)?.transform;
            if (root == null) return "Stage2 루트 없음";
            var sb = new StringBuilder();
            RestoreVarco(root);
            var parent = Stage2Dresser.NewChild(root.Find("Stage2_Dress"), VarcoGroup);
            var red = new Color(1f, 0.25f, 0.2f); var blue = new Color(0.25f, 0.5f, 1f);
            var targets = root.GetComponentsInChildren<MeshRenderer>(false).Where(r => r.enabled && VarcoHandled.Contains(r.name)).Select(r => r.transform).ToList();

            // Z5 유물: 기획 v1.0에서 예전 단서(유물 이름)가 없어져 놓지 않는다 (2026-12-06). 원래 도형은 SetupZ5가 끈다.
            // Z5 봉인 16개 (Z5_Seal_Rxx/_Look): 16방 모두 같은 VARCO 봉인 → 출구가 겉으로 드러나지 않음
            int seals = 0;
            if (Visual("Z5_ExitSeal") != null)
                foreach (var look in root.GetComponentsInChildren<Transform>(true).Where(t => t.name == "_Look" && t.parent.name.StartsWith("Z5_Seal_R")).ToList())
                {
                    for (int i = look.childCount - 1; i >= 0; i--) Undo.DestroyObjectImmediate(look.GetChild(i).gameObject);
                    var go = Place(Visual("Z5_ExitSeal"), look, look.position, look.position.y + 0.01f, Quaternion.identity, 2.2f, 0.2f);
                    go.name = "ExitSeal";
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                    seals++;
                }
            sb.AppendLine("Z5 봉인 " + seals);

            // Z5 열쇠·단서판·해독 벽화 (2026-12-06 VARCO). 겉모습은 각 물건의 _Look 아래. 모델 앞면 = 로컬 −z
            void Strip(GameObject go)
            {
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            }
            void Clear(Transform look, System.Func<Transform, bool> which)
            {
                for (int i = look.childCount - 1; i >= 0; i--) if (which(look.GetChild(i))) Undo.DestroyObjectImmediate(look.GetChild(i).gameObject);
            }
            int z5 = 0;
            var looks = root.GetComponentsInChildren<Transform>(true).Where(t => t.name == "_Look").ToList();
            if (Visual("Z5_Key") != null)
                foreach (var look in looks.Where(t => t.parent.name.StartsWith("Z5_Key_")))
                {
                    Clear(look, _ => true);
                    // 받침대 위에 눕혀 띄운다 (고리 = 동쪽). 길이 0.8m
                    var go = Place(Visual("Z5_Key"), look, look.position, look.position.y - 0.2f, Quaternion.Euler(0f, 90f, 0f), 0.8f);
                    go.name = "Key"; Strip(go); z5++;
                }
            if (Visual("Z5_ClueTablet") != null)
                foreach (var look in looks.Where(t => t.parent.name.StartsWith("Z5_Clue_")))
                {
                    Clear(look, _ => true);
                    // 앞면이 방 쪽(로컬 −z). 문양(Glyphs, z −0.12)이 판 앞에 오도록 판을 조금 뒤로
                    var go = Place(Visual("Z5_ClueTablet"), look, look.position + look.rotation * new Vector3(0f, 0f, 0.06f), look.position.y - 0.95f, look.rotation, 1.27f, 1.9f);
                    go.name = "Tablet"; Strip(go); z5++;
                }
            if (Visual("Z5_Mural") != null)
                foreach (var look in looks.Where(t => t.parent.name == "Z5_StartRemains_Blue"))
                {
                    Clear(look, t => t.name.StartsWith("Mural"));
                    // 남쪽 벽에 등을 붙이고 북쪽(방 가운데)을 본다 (Fable 점검 2026-12-06: 방 한가운데 선 석판 → 벽화로)
                    // 세트는 회차마다 DoorMaze가 시작 방 가운데 + remainsOffset(블루는 x 반대)으로 옮긴다 → 벽까지 거리는 그 값으로 정한다
                    var dmSo = new SerializedObject(look.parent.parent.GetComponent<DoorMaze>());
                    float cell = dmSo.FindProperty("cell").floatValue, inset = dmSo.FindProperty("clueWallInset").floatValue;
                    var ro = dmSo.FindProperty("remainsOffset").vector3Value;
                    const float muralDepth = 0.55f; // 2.2m 폭일 때 두께
                    float backZ = -cell * 0.5f + inset - 0.08f - ro.z; // 남쪽 벽 겉면 (단서판과 같은 기준)
                    var go = Place(Visual("Z5_Mural"), look, look.position + new Vector3(0f, 0f, backZ + muralDepth * 1.3f * 0.5f), look.position.y, Quaternion.Euler(0f, 180f, 0f), 2.8f);
                    go.name = "Mural"; Strip(go); z5++;
                    // 벽화 양옆 벽 등불 2개 (Fable 재점검: 벽화가 어둡다)
                    Clear(look, t => t.name == "MuralLantern");
                    var wl = Stage2Dresser.Prefab("P_FW01_Lantern_Wall_01");
                    var fl = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(AssetDatabase.FindAssets("VFX_FW01_CandleFlame_01 t:Prefab").FirstOrDefault() ?? ""));
                    if (wl != null)
                        for (int s = -1; s <= 1; s += 2)
                        {
                            var lan = (GameObject)PrefabUtility.InstantiatePrefab(wl, look);
                            lan.name = "MuralLantern";
                            lan.transform.SetPositionAndRotation(look.position + new Vector3(s * 1.95f, 2.3f, backZ), Quaternion.identity); // 뒤판 = 벽, 앞(+z) = 방
                            lan.transform.localScale = Vector3.one * 1.2f;
                            foreach (var t in lan.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                            if (fl != null) ((GameObject)PrefabUtility.InstantiatePrefab(fl, lan.transform)).transform.localPosition = new Vector3(0f, 0.12f, 0.3f);
                            var lg = new GameObject("Light").AddComponent<Light>();
                            lg.transform.SetParent(lan.transform, false); lg.transform.localPosition = new Vector3(-s * 0.3f, 0f, 0.8f);
                            lg.type = LightType.Point; lg.color = new Color(1f, 0.72f, 0.42f); lg.intensity = 2.2f; lg.range = 4.5f; lg.shadows = LightShadows.None;
                            Strip(lan); z5++;
                        }
                }
            // 시작 방 유골 2세트 (2026-12-06): 기본 도형 → VARCO 유골·일기책 + 양피지 지도 그림 판
            foreach (var look in looks.Where(t => t.parent.name.StartsWith("Z5_StartRemains_")))
            {
                bool redSide = look.parent.name.EndsWith("Red");
                if (Visual("Z5_Remains") != null)
                {
                    Clear(look, t => t.name == "Skull" || t.name == "Rib" || t.name == "Remains");
                    // 방 가운데(북쪽)를 보고 앉아 있다. 높이 약 1m
                    // 24m 방에서 눈에 띄게 1.25배 (Fable 점검 2026-12-06)
                    var go = Place(Visual("Z5_Remains"), look, look.TransformPoint(new Vector3(0f, 0f, 0.55f)), look.position.y, Quaternion.Euler(0f, 180f, 0f), 1.2f);
                    go.name = "Remains"; Strip(go); z5++;
                }
                // 유골 곁 작은 등불: FW01 등불 + 촛불 효과 + 약한 따뜻한 빛 (시작 방을 찾기 쉽게)
                {
                    Clear(look, t => t.name == "RemainsLantern");
                    var lp = Stage2Dresser.Prefab("P_FW01_Lantern_A_01");
                    if (lp != null)
                    {
                        var lan = (GameObject)PrefabUtility.InstantiatePrefab(lp, look);
                        lan.name = "RemainsLantern";
                        lan.transform.position = look.TransformPoint(new Vector3(0.55f, 0f, 1.3f)); // 유골 뒤 오른쪽 (지도·일기와 안 겹침)
                        lan.transform.position = new Vector3(lan.transform.position.x, look.position.y, lan.transform.position.z);
                        lan.transform.rotation = Quaternion.Euler(0f, 25f, 0f);
                        lan.transform.localScale = Vector3.one * 0.8f; // 유골보다 작게 (Fable 재점검)
                        foreach (var t in lan.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                        var flame = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(AssetDatabase.FindAssets("VFX_FW01_CandleFlame_01 t:Prefab").FirstOrDefault() ?? ""));
                        if (flame != null) ((GameObject)PrefabUtility.InstantiatePrefab(flame, lan.transform)).transform.localPosition = new Vector3(0f, 0.3f, 0f);
                        var lg = new GameObject("Light").AddComponent<Light>();
                        lg.transform.SetParent(lan.transform, false); lg.transform.localPosition = new Vector3(0f, 0.45f, 0f);
                        lg.type = LightType.Point; lg.color = new Color(1f, 0.7f, 0.4f); lg.intensity = 1.8f; lg.range = 4.5f; lg.shadows = LightShadows.None;
                        Strip(lan); z5++;
                    }
                }
                if (redSide && Visual("Z5_Diary") != null)
                {
                    Clear(look, t => t.name.StartsWith("DiaryPage") || t.name == "Diary");
                    var go = Place(Visual("Z5_Diary"), look, look.TransformPoint(new Vector3(1.2f, 0f, 0.25f)), look.position.y, Quaternion.Euler(0f, 195f, 0f), 0.75f);
                    go.name = "Diary"; Strip(go); z5++;
                }
                var mapTex = AssetDatabase.LoadAssetAtPath<Texture2D>(MatDir + "Z5_OldMap/T_Z5_OldMap.png");
                if (mapTex != null)
                {
                    Clear(look, t => t.name == "OldMap");
                    var mapMat = MakeMat("Z5_OldMap", "M_Z5_OldMap", mapTex, null, Color.white, 0f, Color.white);
                    // 바닥에 펼친 양피지 (그림 위쪽 = 북쪽)
                    var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    Object.DestroyImmediate(q.GetComponent<Collider>());
                    q.name = "OldMap";
                    q.transform.SetParent(look, false);
                    q.transform.position = look.TransformPoint(new Vector3(-0.95f, 0f, 0.4f)) + Vector3.up * 0.025f;
                    q.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                    q.transform.localScale = new Vector3(0.95f, 0.95f, 1f);
                    q.GetComponent<MeshRenderer>().sharedMaterial = mapMat;
                    Strip(q); z5++;
                }
            }
            sb.AppendLine("Z5 열쇠·단서판·벽화·유골 " + z5);

            // 합류·시작 발판: A = 빨강, B = 파랑 (수정이 그 색으로 빛남). 바닥에 거의 붙게 높이 0.12
            if (Visual("Z8_JointPad") != null)
            {
                var mA = Variant("Z8_JointPad", "Red", Color.Lerp(Color.white, red, 0.7f), 1.2f, red);
                var mB = Variant("Z8_JointPad", "Blue", Color.Lerp(Color.white, blue, 0.7f), 1.2f, blue);
                int pads = 0;
                foreach (var t in targets.Where(t => t.name.StartsWith("JointArrival_") || t.name.StartsWith("Spawn_")))
                {
                    var bb = t.GetComponent<Renderer>().bounds;
                    var go = Place(Visual("Z8_JointPad"), parent, bb.center, bb.min.y, Quaternion.identity, bb.size.x, 0.12f);
                    go.name = "Pad_" + t.name; SetMat(go, t.name.EndsWith("_A") ? mA : mB);
                    Stage2Dresser.Hide(t); pads++;
                }
                sb.AppendLine("발판 " + pads);
            }

            // Z8 골 표시: 보라 수정 마법진 (높이 0.15, 발광)
            foreach (var t in targets.Where(t => t.name == "GoalMarker"))
            {
                if (Visual("Z8_GoalCircle") == null) break;
                var bb = t.GetComponent<Renderer>().bounds;
                Place(Visual("Z8_GoalCircle"), parent, bb.center, bb.min.y, Quaternion.identity, bb.size.x, 0.15f).name = "GoalCircle";
                Stage2Dresser.Hide(t); sb.AppendLine("골 1");
            }

            // 깃발: 천(Banner) + 막대(Banner_Rod) + 문장(Diamond_Emblem) → 깃발 모델 하나. 천 재질 이름(Blue/Red)으로 색
            if (Visual("S2_Banner") != null)
            {
                var mR = Variant("S2_Banner", "Red", new Color(0.85f, 0.3f, 0.28f), 0f, Color.black);
                var mBl = Variant("S2_Banner", "Blue", new Color(0.5f, 0.65f, 1f), 0f, Color.black);
                int banners = 0;
                foreach (var t in targets.Where(t => t.name == "Banner"))
                {
                    var bb = t.GetComponent<Renderer>().bounds;
                    var parts = t.parent.Cast<Transform>().Where(c => (c.name == "Banner_Rod" || c.name == "Diamond_Emblem") && Mathf.Abs(c.position.x - t.position.x) < 1f && Mathf.Abs(c.position.z - t.position.z) < 1f).ToList();
                    foreach (var p in parts) bb.Encapsulate(p.GetComponent<Renderer>().bounds);
                    // 천이 얇은 축 = 벽 법선. 모델 앞면 방향은 BannerYaw로 맞춘다
                    bool thinZ = t.lossyScale.z < t.lossyScale.x;
                    var rot = Quaternion.Euler(0, (thinZ ? 0 : 90) + BannerYaw, 0);
                    var go = Place(Visual("S2_Banner"), parent, bb.center, bb.min.y, rot, Mathf.Max(bb.size.x, bb.size.z), bb.size.y);
                    go.name = "Banner"; SetMat(go, t.GetComponent<MeshRenderer>().sharedMaterial.name.Contains("Red") ? mR : mBl);
                    Stage2Dresser.Hide(t); foreach (var p in parts) Stage2Dresser.Hide(p);
                    banners++;
                }
                sb.AppendLine("깃발 " + banners);
            }

            foreach (var mr in parent.GetComponentsInChildren<MeshRenderer>(true))
                GameObjectUtility.SetStaticEditorFlags(mr.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return sb.ToString();
        }

        public static float BannerYaw = 0f; // 깃발 모델 앞면 보정 (가져온 뒤 확인해 정함)

        public static void RestoreVarco(Transform root)
        {
            var old = root.Find("Stage2_Dress/" + VarcoGroup); if (old) Undo.DestroyObjectImmediate(old.gameObject);
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (!r.enabled && VarcoHandled.Contains(r.name) && r.GetComponent<MeshFilter>() && AssetDatabase.GetAssetPath(r.GetComponent<MeshFilter>().sharedMesh).Contains("unity default resources")) { Undo.RecordObject(r, "Restore"); r.enabled = true; }
        }

        // 되돌리기: 겉모습 삭제, 이 도구가 끈 도형 다시 켜기
        public static void Restore(Transform root)
        {
            var old = root.Find("Stage2_Dress/" + GroupName); if (old) Undo.DestroyObjectImmediate(old.gameObject);
            foreach (var t in root.GetComponentsInChildren<Transform>(true).ToList())
            {
                if (t == null || !Handled.Contains(BaseName(t.name))) continue;
                var d = t.Find(MoverDress); if (d) Undo.DestroyObjectImmediate(d.gameObject);
                var r = t.GetComponent<MeshRenderer>(); var mf = t.GetComponent<MeshFilter>();
                if (r && !r.enabled && mf && mf.sharedMesh && AssetDatabase.GetAssetPath(mf.sharedMesh).Contains("unity default resources")) { Undo.RecordObject(r, "Restore"); r.enabled = true; }
            }
        }
    }
}
#endif
