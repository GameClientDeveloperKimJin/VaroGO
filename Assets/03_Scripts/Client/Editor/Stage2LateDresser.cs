#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VaroGO.Shared;

namespace VaroGO.Client.EditorTools
{
    // Stage2 Z5~Z8 기믹 겉모습 (2026-12-02, 4단계). 동작 컴포넌트·충돌·이름은 그대로 두고 보이는 것만 바꾼다.
    // 구조(벽·바닥·천장·소품)는 Stage2Dresser, 이 파일은 움직이거나 역할별로 보이는 것.
    // 사용: Stage2LateDresser.DressAll() — 다시 실행해도 된다(이전 겉모습 FW_Look을 지우고 새로 만든다).
    // 주의: 역할 전용(MagicVisibility) 묶음 아래 렌더러는 끄면 다시 켜지므로 지우거나 갈아 끼운다.
    public static class Stage2LateDresser
    {
        const string ScenePath = "Assets/01_Scenes/PlayScene_Stage2.unity";
        const string FW = "Assets/04_Resources/Map/TriForge Assets/Fantasy Worlds - Forest";
        const string MatFolder = "Assets/04_Resources/Map/Stage2/Late";
        const string FxFolder = "Assets/04_Resources/Map/Stage2/FX";
        public const string BurnFxPath = FxFolder + "/FX_Stage2_PlayerBurn.prefab";
        const string Look = "FW_Look";
        const string HazardMat = "Assets/04_Resources/KIMJIN_ArtWork/VFX/Materials/M_VFX_HazardMarker.mat";
        const string GlowMat = "Assets/04_Resources/KIMJIN_ArtWork/VFX/Materials/M_VFX_HazardGlow.mat";
        const string CrystalSrc = "Assets/04_Resources/KIMJIN_ArtWork/Material/MagicPlatform/M_MagicPlatform_Common.mat";
        const string RuneMat = "Assets/04_Resources/Material/Client/Stage2Glass/M_Stage2_GuideRune.mat";
        const string GuideRuneMat = "Assets/04_Resources/Material/Client/Stage2Glass/M_Stage2_GuideRune.mat";
        const string BatFolder = "Assets/04_Resources/KIMJIN_ArtWork/Model/Z3_Bat/";

        static StringBuilder log;
        static readonly Dictionary<string, GameObject> cache = new Dictionary<string, GameObject>();

        static GameObject P(string name)
        {
            if (cache.TryGetValue(name, out var p) && p) return p;
            var guid = AssetDatabase.FindAssets(name + " t:Prefab", new[] { FW }).FirstOrDefault(g => Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(g)) == name);
            p = guid == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (p == null) throw new System.Exception("프리팹 없음: " + name);
            return cache[name] = p;
        }

        static Bounds LB(GameObject prefab)
        {
            var rs = prefab.GetComponentsInChildren<Renderer>().Where(r => !(r is ParticleSystemRenderer)).ToArray();
            var lg = prefab.GetComponent<LODGroup>();
            if (lg != null && lg.lodCount > 0) rs = lg.GetLODs()[0].renderers.Where(r => r != null).ToArray();
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
        }

        // 프리팹 모양을 월드 상자에 맞춰 parent 아래에 둔다(부모 크기가 달라도 월드 모양 유지). 충돌·광원은 끈다.
        static GameObject FitWorld(GameObject prefab, Transform parent, Vector3 center, Quaternion rot, Vector3 size)
        {
            var b = LB(prefab);
            var scale = new Vector3(size.x / b.size.x, size.y / b.size.y, size.z / b.size.z);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
            go.transform.localScale = scale; go.transform.rotation = rot;
            go.transform.position = center - rot * Vector3.Scale(b.center, scale);
            go.transform.SetParent(parent, true);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (var l in go.GetComponentsInChildren<Light>(true)) l.enabled = false;
            return go;
        }

        // 같은 비율로 키워 상자 안에 들어가게 (가장 꽉 끼는 축 기준)
        static GameObject FitUniform(GameObject prefab, Transform parent, Vector3 center, Quaternion rot, Vector3 box)
        {
            var b = LB(prefab);
            float k = Mathf.Min(box.x / b.size.x, box.y / b.size.y, box.z / b.size.z);
            return FitWorld(prefab, parent, center, rot, b.size * k);
        }

        static Transform Holder(Transform t)
        {
            var old = t.Find(Look); if (old != null) Object.DestroyImmediate(old.gameObject);
            var g = new GameObject(Look).transform;
            g.SetParent(t, false);
            return g;
        }

        static Material MatCopy(string name, Material src)
        {
            if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder("Assets/04_Resources/Map/Stage2", "Late");
            string path = MatFolder + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(src); AssetDatabase.CreateAsset(m, path); }
            m.shader = src.shader; m.CopyPropertiesFromMaterial(src);
            return m;
        }

        static IEnumerable<Transform> All(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).Where(t => t.name == name);

        public static string DressAll()
        {
            if (Application.isPlaying) return "Play 중에는 안 됨";
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) return "PlayScene_Stage2를 열어야 함";
            log = new StringBuilder(); cache.Clear();
            var root = GameObject.Find("Stage02_Rough_20261127").transform;
            DressMazeDoors();
            DressChains(root);
            DressFireballs(root);
            DressWarnings(root);
            DressBats(root);
            DressBurnFx(root);
            DressDebris(root);
            DressMagicStone(root);
            DressLava(root);
            DressVarco(root);
            DressLighting(root);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return log.ToString();
        }

        // ── Z5 문 색 판: 돌 문양(FW01 출입구 결 + 노멀) 위에 빨강/파랑, 은은한 발광. 문 판 재질(Z5/Red·Blue)을 직접 고친다(문·봉인·색 룬이 같이 쓴다)
        static void DressMazeDoors()
        {
            var src = AssetDatabase.LoadAssetAtPath<Material>(FW + "/Materials/Ruins/M_fwOF_Ruins_Doorways_01.mat");
            Texture albedo = null, normal = null;
            if (src != null)
                for (int i = 0; i < src.shader.GetPropertyCount(); i++)
                {
                    if (src.shader.GetPropertyType(i) != UnityEngine.Rendering.ShaderPropertyType.Texture) continue;
                    var n = src.shader.GetPropertyName(i); var tx = src.GetTexture(n); if (tx == null) continue;
                    var lower = (n + tx.name).ToLowerInvariant();
                    if (normal == null && (lower.Contains("normal") || lower.Contains("bump") || lower.EndsWith("_n"))) normal = tx;
                    else if (albedo == null && (lower.Contains("albedo") || lower.Contains("base") || lower.Contains("main") || lower.Contains("diffuse"))) albedo = tx;
                }
            foreach (var (file, col) in new[] { ("Red", new Color(0.95f, 0.12f, 0.12f)), ("Blue", new Color(0.12f, 0.42f, 1f)) })
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>("Assets/04_Resources/Map/Stage2/Z5/" + file + ".mat");
                if (m == null) { log.AppendLine("문 재질 없음: " + file); continue; }
                m.SetColor("_BaseColor", Color.Lerp(col, Color.white, 0.15f));
                if (albedo != null) { m.SetTexture("_BaseMap", albedo); m.SetTextureScale("_BaseMap", new Vector2(0.5f, 0.5f)); }
                if (normal != null) { m.SetTexture("_BumpMap", normal); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); m.SetTextureScale("_BumpMap", new Vector2(0.5f, 0.5f)); }
                m.SetFloat("_Smoothness", 0.35f);
                m.EnableKeyword("_EMISSION"); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive; // None이면 URP가 저장 때 발광을 끈다
                m.SetColor("_EmissionColor", col * 0.55f); // 어두운 방에서도 색이 읽히게 (평가 2회차: 0.9는 돌 결이 묻혀 무지 판처럼 보여 낮춤)
                m.EnableKeyword("_EMISSION"); // 위 설정 중 빠지는 경우가 있어 마지막에 다시 켠다
                EditorUtility.SetDirty(m);
            }
            log.AppendLine("미로 문 색 판: 결 " + (albedo ? albedo.name : "없음") + ", 노멀 " + (normal ? normal.name : "없음"));
        }

        // ── Z6 사슬: 줄마다 FW01 사슬 고리를 길이만큼 이어 붙인 묶음 → IronSwing.chainVisuals (줄 막대는 겉모습만 끔)
        static void DressChains(Transform root)
        {
            var z6 = root.Find("Z6_Playable_ChainChasm");
            var link = P("P_FW01_Chainlink_01");
            var lb = LB(link);
            const float k = 2.2f; // 고리 크기 배율 (원본 0.19×0.27m → 약 0.42×0.6m, 멀리서도 사슬로 읽힌다)
            float pitch = lb.size.y * k * 0.72f; // 고리끼리 겹침
            int links = 0, swings = 0;
            foreach (var sw in Object.FindObjectsByType<IronSwing>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var so = new SerializedObject(sw);
                var chains = so.FindProperty("chains"); var vis = so.FindProperty("chainVisuals");
                vis.arraySize = chains.arraySize;
                for (int i = 0; i < chains.arraySize; i++)
                {
                    var ch = chains.GetArrayElementAtIndex(i).objectReferenceValue as Transform;
                    if (ch == null) continue;
                    string gname = "ChainLinks_" + ch.name;
                    var old = z6.Find(gname); if (old != null) Object.DestroyImmediate(old.gameObject);
                    var g = new GameObject(gname).transform; g.SetParent(z6, false);
                    g.SetPositionAndRotation(ch.position, ch.rotation);
                    float len = ch.localScale.y * 2f; // 원기둥 높이 2 × 늘림
                    int n = Mathf.CeilToInt(len / pitch);
                    for (int j = 0; j < n; j++)
                    {
                        var l = (GameObject)PrefabUtility.InstantiatePrefab(link, g);
                        l.transform.localScale = Vector3.one * k;
                        l.transform.localRotation = Quaternion.Euler(0, j % 2 == 0 ? 0 : 90, 0);
                        l.transform.localPosition = new Vector3(0, -len * 0.5f + pitch * (j + 0.5f), 0) - l.transform.localRotation * (lb.center * k);
                        foreach (var r in l.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        links++;
                    }
                    vis.GetArrayElementAtIndex(i).objectReferenceValue = g;
                    var mr = ch.GetComponent<MeshRenderer>(); if (mr) mr.enabled = false;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                swings++;
            }
            log.AppendLine("Z6 사슬: 그네 " + swings + ", 고리 " + links);
        }

        // ── Z6 용암탄: FW01 불꽃 + 주황 꼬리
        static void DressFireballs(Transform root)
        {
            var flame = AssetDatabase.LoadAssetAtPath<GameObject>(FW + "/Particles/VFX_FW01_Flame_01.prefab");
            var glow = AssetDatabase.LoadAssetAtPath<Material>(GlowMat);
            int n = 0;
            foreach (var fb in All(root.Find("Z6_Playable_ChainChasm"), "Fireball").ToList())
            {
                var h = Holder(fb);
                var f = (GameObject)PrefabUtility.InstantiatePrefab(flame, h);
                f.transform.localPosition = Vector3.zero; f.transform.localRotation = Quaternion.identity; f.transform.localScale = Vector3.one * 2.2f;
                var tr = fb.GetComponent<TrailRenderer>();
                if (tr != null)
                {
                    if (glow != null) tr.sharedMaterial = glow;
                    tr.widthMultiplier = 0.9f; tr.time = 0.45f;
                    var g = new Gradient();
                    g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.85f, 0.35f), 0), new GradientColorKey(new Color(1f, 0.3f, 0.05f), 0.5f), new GradientColorKey(new Color(0.4f, 0.05f, 0.02f), 1) },
                              new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0.6f, 0.5f), new GradientAlphaKey(0, 1) });
                    tr.colorGradient = g;
                }
                n++;
            }
            log.AppendLine("Z6 용암탄 불꽃 " + n);
        }

        // ── 경고 원판(용암탄 낙하·Z7 출발 예고): 맥동하는 위험 표시 재질
        static void DressWarnings(Transform root)
        {
            var hz = AssetDatabase.LoadAssetAtPath<Material>(HazardMat);
            int n = 0;
            foreach (var name in new[] { "Eruption_Warning_Ring", "Spawn_Warning" })
                foreach (var t in All(root, name))
                {
                    var r = t.GetComponent<MeshRenderer>(); if (r == null || hz == null) continue;
                    r.sharedMaterial = hz; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; n++;
                }
            log.AppendLine("경고 원판 " + n);
        }

        // ── Z6 박쥐: KIMJIN Z3 박쥐 몸통·날개 메시로 갈아 끼운다(날갯짓 Transform·역할 색 재질 그대로). 귀·눈 도형은 지운다(몸통 모델에 있음)
        static void DressBats(Transform root)
        {
            Mesh MeshOf(string file) => AssetDatabase.LoadAllAssetsAtPath(BatFolder + file + ".obj").OfType<Mesh>().FirstOrDefault();
            var body = MeshOf("Bat_Body"); var wingL = MeshOf("Bat_Wing_L"); var wingR = MeshOf("Bat_Wing_R");
            if (body == null || wingL == null || wingR == null) { log.AppendLine("박쥐 메시 없음"); return; }
            // 아티스트 텍스처 재질(Stage1 CaveBat과 같은 원본)을 역할별로 복사해 입힌다 (2026-12-09: 전에는 텍스처 없는 단색 Z6/*Bat.mat이었다)
            var srcBody = AssetDatabase.LoadAssetAtPath<Material>(BatMatFolder + "M_CaveBat_Body.mat");
            var srcWing = AssetDatabase.LoadAssetAtPath<Material>(BatMatFolder + "M_CaveBat_Wing.mat");
            if (srcBody == null || srcWing == null) { log.AppendLine("박쥐 재질 원본 없음"); return; }
            const float k = 3.2f; // 몸통 0.3×0.4m → 약 1×1.3m, 날개 폭 약 2m (평가 1회차: 2.4는 작아서 안 보임)
            int n = 0;
            foreach (var bat in Object.FindObjectsByType<CarrierBat>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var v = bat.transform.Find("Visual"); if (v == null) continue;
                var mv = v.GetComponent<MagicVisibility>();
                var type = mv != null ? mv.Type : MagicType.Common;
                var (bodyMat, wingMat) = BatMats(type, srcBody, srcWing);
                foreach (var t in v.Cast<Transform>().Where(t => t.name == "Ear" || t.name == "Eye").ToList()) Object.DestroyImmediate(t.gameObject);
                var b = v.Find("Bat_Body");
                if (b != null) { b.GetComponent<MeshFilter>().sharedMesh = body; b.localPosition = Vector3.zero; b.localRotation = Quaternion.Euler(0, 180, 0); b.localScale = Vector3.one * k; }
                // 모델 기준: Wing_R 메시는 −x 쪽, Wing_L은 +x 쪽. Left_Wing은 −x 쪽(로컬)
                var lw = v.Find("Left_Wing"); var rw = v.Find("Right_Wing");
                if (lw != null) { lw.GetComponent<MeshFilter>().sharedMesh = wingL; lw.localPosition = new Vector3(-0.08f, 0.1f, 0); lw.localRotation = Quaternion.Euler(0, 180, 0); lw.localScale = Vector3.one * k; }
                if (rw != null) { rw.GetComponent<MeshFilter>().sharedMesh = wingR; rw.localPosition = new Vector3(0.08f, 0.1f, 0); rw.localRotation = Quaternion.Euler(0, 180, 0); rw.localScale = Vector3.one * k; }
                if (b != null) b.GetComponent<MeshRenderer>().sharedMaterial = bodyMat;
                if (lw != null) lw.GetComponent<MeshRenderer>().sharedMaterial = wingMat;
                if (rw != null) rw.GetComponent<MeshRenderer>().sharedMaterial = wingMat;
                foreach (var r in v.GetComponentsInChildren<MeshRenderer>(true))
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                n++;
            }
            log.AppendLine("Z6 박쥐 " + n + " (텍스처 재질 " + MatFolder + "/Bat_*)");
        }

        const string BatMatFolder = "Assets/04_Resources/KIMJIN_ArtWork/Material/Z3_Bat/";

        // 역할별 박쥐 재질: 공통 = 원본, 레드/블루 = 역할색으로 살짝 물들임.
        // 발광은 텍스처 자체를 발광 맵으로 써서 어두운 협곡에서도 밝되 털·눈 결이 남게 한다
        // (평가 1회차: 박쥐 구분 어려움 / 2026-12-09: 단색 발광은 텍스처를 씻어 흐릿해 보여 바꿈)
        static (Material body, Material wing) BatMats(MagicType type, Material srcBody, Material srcWing)
        {
            string tag = type == MagicType.Red ? "Red" : type == MagicType.Blue ? "Blue" : "Common";
            Color role = type == MagicType.Red ? new Color(1f, 0.2f, 0.2f) : type == MagicType.Blue ? new Color(0.25f, 0.5f, 1f) : Color.white;
            // 블루는 갈색 털에 묻혀 공통과 헷갈려 더 진하게 (2026-12-09 사용자 확인)
            Color tint = Color.Lerp(Color.white, role, type == MagicType.Blue ? 1f : 0.45f);
            Material Make(string part, Material src, float glow)
            {
                var m = MatCopy("Bat_" + tag + "_" + part, src);
                m.SetColor("_BaseColor", tint);
                m.SetTexture("_EmissionMap", src.GetTexture("_BaseMap"));
                m.SetColor("_EmissionColor", tint * glow * (type == MagicType.Blue ? 2.2f : 1f));
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                m.EnableKeyword("_EMISSION");
                EditorUtility.SetDirty(m);
                return m;
            }
            return (Make("Body", srcBody, 0.5f), Make("Wing", srcWing, 0.4f));
        }

        // ── Z6 화상 FX 프리팹(몸에 붙는 작은 불꽃 둘) → 용암탄 LavaArc.burnFx
        static void DressBurnFx(Transform root)
        {
            var flame = AssetDatabase.LoadAssetAtPath<GameObject>(FW + "/Particles/VFX_FW01_Flame_01.prefab");
            if (!AssetDatabase.IsValidFolder(FxFolder)) AssetDatabase.CreateFolder("Assets/04_Resources/Map/Stage2", "FX");
            var g = new GameObject("FX_Stage2_PlayerBurn");
            try
            {
                var a = (GameObject)PrefabUtility.InstantiatePrefab(flame, g.transform); a.transform.localPosition = new Vector3(0, 0, 0); a.transform.localScale = Vector3.one * 0.9f;
                var b = (GameObject)PrefabUtility.InstantiatePrefab(flame, g.transform); b.transform.localPosition = new Vector3(0.18f, 0.45f, -0.05f); b.transform.localScale = Vector3.one * 0.6f;
                foreach (var l in g.GetComponentsInChildren<Light>(true)) l.enabled = false;
                PrefabUtility.SaveAsPrefabAsset(g, BurnFxPath);
            }
            finally { Object.DestroyImmediate(g); }
            var fx = AssetDatabase.LoadAssetAtPath<GameObject>(BurnFxPath);
            int n = 0;
            foreach (var arc in Object.FindObjectsByType<LavaArc>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var so = new SerializedObject(arc); so.FindProperty("burnFx").objectReferenceValue = fx; so.ApplyModifiedPropertiesWithoutUndo(); n++;
            }
            log.AppendLine("화상 FX 연결 " + n + " (" + BurnFxPath + ")");
        }

        // ── Z7 굴러오는 물건 6종: Visual 아래 도형을 지우고 FW01 모양을 충돌체 크기에 맞춘다(사용자 결정 2026-12-02)
        // 평가 2회차 (사용자 결정 2026-12-02): 물건 충돌을 겉모습 모양대로(볼록 메시) + 종류별 물리 재질.
        // 원래 구·캡슐 충돌체는 겉모습 크기 기준으로만 남기고 꺼 둔다. RollingDebris.shapeColliders에 새 충돌체를 넣는다.
        static readonly Dictionary<string, (float friction, float bounce)> DebrisPhysics = new Dictionary<string, (float, float)>
        {
            { "Boulder", (0.6f, 0.15f) }, { "AncientJar", (0.4f, 0.35f) }, { "OakBarrel", (0.5f, 0.2f) },
            { "BrokenColumn", (0.5f, 0.1f) }, { "StatueFragment", (0.3f, 0.25f) }, { "IronRelic", (0.15f, 0.05f) },
        };
        const string DebrisColliderFolder = "Assets/04_Resources/Map/Stage2/Late/DebrisColliders";
        const string DebrisPhysicsFolder = "Assets/04_Resources/Map/Stage2/Late/Physics";

        static void BuildDebrisShape(Transform item, GameObject look, string kind)
        {
            foreach (var f in new[] { DebrisColliderFolder, DebrisPhysicsFolder })
                if (!AssetDatabase.IsValidFolder(f)) AssetDatabase.CreateFolder(Path.GetDirectoryName(f).Replace('\\', '/'), Path.GetFileName(f));
            // LOD0(또는 LOD 없는) 메시만 모아 물건 기준 좌표로 합친다
            var parts = new List<CombineInstance>();
            foreach (var mf in look.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.name.Contains("LOD1") || mf.name.Contains("LOD2") || mf.name.Contains("LOD3")) continue;
                for (int sub = 0; sub < mf.sharedMesh.subMeshCount; sub++)
                    parts.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = sub, transform = item.worldToLocalMatrix * mf.transform.localToWorldMatrix });
            }
            if (parts.Count == 0) { log.AppendLine("충돌 메시 없음: " + item.name); return; }
            var mesh = new Mesh { name = "DebrisShape_" + item.name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.CombineMeshes(parts.ToArray(), true, true);
            string path = DebrisColliderFolder + "/" + item.name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null) { EditorUtility.CopySerialized(mesh, existing); mesh = existing; EditorUtility.SetDirty(existing); }
            else AssetDatabase.CreateAsset(mesh, path);

            var (fr, bo) = DebrisPhysics.TryGetValue(kind, out var v) ? v : (0.5f, 0.15f);
            string pmPath = DebrisPhysicsFolder + "/PM_Z7_" + kind + ".asset";
            var pm = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(pmPath);
            if (pm == null) { pm = new PhysicsMaterial("PM_Z7_" + kind); AssetDatabase.CreateAsset(pm, pmPath); }
            pm.dynamicFriction = fr; pm.staticFriction = fr; pm.bounciness = bo;
            pm.frictionCombine = PhysicsMaterialCombine.Average; pm.bounceCombine = PhysicsMaterialCombine.Maximum;
            EditorUtility.SetDirty(pm);

            foreach (var c in item.GetComponents<Collider>()) if (!(c is MeshCollider)) c.enabled = false;
            var mc = item.GetComponent<MeshCollider>();
            if (mc == null) mc = item.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh; mc.convex = true; mc.sharedMaterial = pm; mc.enabled = false; // 켜고 끄기는 RollingDebris가 한다
            var rd = item.GetComponent<RollingDebris>();
            if (rd != null)
            {
                var so = new SerializedObject(rd);
                var arr = so.FindProperty("shapeColliders"); arr.arraySize = 1; arr.GetArrayElementAtIndex(0).objectReferenceValue = mc;
                so.FindProperty("rollingMaterial").objectReferenceValue = pm;
                so.ApplyModifiedProperties();
            }
        }

        static void DressDebris(Transform root)
        {
            var pool = root.Find("Z7_Narrowing_Roller_Ascent/Z7_Debris_Pool");
            var chestSrc = AssetDatabase.LoadAssetAtPath<Material>(FW + "/Materials/M_FW01_Chest_B_01.mat");
            Material iron = null;
            if (chestSrc != null) { iron = MatCopy("M_Stage2_IronRelic", chestSrc); if (iron.HasProperty("_Color")) iron.SetColor("_Color", new Color(0.42f, 0.45f, 0.5f)); EditorUtility.SetDirty(iron); }
            int n = 0;
            foreach (Transform item in pool)
            {
                var v = item.Find("Visual"); if (v == null) continue;
                foreach (var c in v.Cast<Transform>().ToList()) Object.DestroyImmediate(c.gameObject);
                // 충돌체 크기(월드)
                Vector3 size; Quaternion axis = item.rotation;
                var sc = item.GetComponent<SphereCollider>(); var cc = item.GetComponent<CapsuleCollider>();
                float s = item.lossyScale.x;
                if (sc != null) size = Vector3.one * sc.radius * 2f * s;
                else if (cc != null)
                {
                    size = new Vector3(cc.radius * 2f, cc.height, cc.radius * 2f) * s;
                    if (cc.direction == 0) axis = item.rotation * Quaternion.Euler(0, 0, 90); else if (cc.direction == 2) axis = item.rotation * Quaternion.Euler(90, 0, 0);
                }
                else size = Vector3.one * 1.6f;
                var center = sc != null ? item.TransformPoint(sc.center) : cc != null ? item.TransformPoint(cc.center) : item.position;
                string kind = item.name.Substring(0, item.name.IndexOf("_Pool_"));
                GameObject go = null;
                switch (kind)
                {
                    case "Boulder": go = FitWorld(P("P_fwOF_Rock_01"), v, center, axis, size * 1.05f); break;
                    case "AncientJar": go = FitWorld(P("P_FW01_CampProp_Pot_C_01"), v, center, axis, new Vector3(size.x, size.y * 0.95f, size.z)); break;
                    case "OakBarrel": go = FitWorld(P("P_FW01_Barrel_A_01"), v, center, axis, size); break;
                    case "BrokenColumn": go = FitWorld(P("P_FW01_Ruins_Decor_Column_3m_01"), v, center, axis, size); break;
                    case "StatueFragment": go = FitUniform(P("P_fwOF_Statue_02"), v, center, axis, size * 1.1f); break;
                    case "IronRelic":
                        go = FitUniform(P("P_FW01_Chest_B_01"), v, center, axis * Quaternion.Euler(0, 45, 0), size * 1.05f);
                        if (iron != null) foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { var arr = r.sharedMaterials; for (int i = 0; i < arr.Length; i++) arr[i] = iron; r.sharedMaterials = arr; }
                        break;
                }
                if (go == null) { log.AppendLine("물건 종류 모름: " + item.name); continue; }
                go.name = kind + "_Look";
                // 굴러다니는 물건이다: Ruins 프리팹은 원래 전부 Static이라, 그대로 두면 빌드에서 겉모습만 제자리에 남는다 (2026-12-09 BrokenColumn 2개에서 발견)
                foreach (var st in go.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(st.gameObject, 0);
                BuildDebrisShape(item, go, kind);
                n++;
            }
            log.AppendLine("Z7 물건 " + n);
        }


        // ── Z6 용암: 새 용암 셰이더(VAROGO/Lava) 재질을 용암 바닥·용암탄·분출 기둥에 (Z6/Lava.mat 쓰던 곳)
        public const string LavaMatPath = "Assets/04_Resources/Map/Stage2/Shaders/M_Stage2_Lava.mat";
        static void DressLava(Transform root)
        {
            var sh = Shader.Find("VAROGO/Lava");
            if (sh == null) { log.AppendLine("용암 셰이더 없음"); return; }
            var m = AssetDatabase.LoadAssetAtPath<Material>(LavaMatPath);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, LavaMatPath); }
            m.shader = sh; EditorUtility.SetDirty(m);
            int n = 0;
            foreach (var r in root.Find("Z6_Playable_ChainChasm").GetComponentsInChildren<MeshRenderer>(true))
                if (r.sharedMaterial != null && (r.sharedMaterial.name == "Lava" || r.sharedMaterial == m)) { r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; n++; }
            log.AppendLine("용암 재질 " + n);

            // 2026-12-04: 끓는 모습 — 용암 면 위로 튀는 방울·불똥 (용암 면 가운데 위, 면 크기에 맞춘 상자에서 나온다)
            var chasm = root.Find("Z6_Playable_ChainChasm");
            var surf = chasm.Find("Lava_Death_Surface");
            var fxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/04_Resources/Map/Stage2/FX/FX_Stage2_LavaBubble.prefab");
            if (surf != null && fxPrefab != null && surf.GetComponent<Renderer>() != null)
            {
                var old = chasm.Find("FX_Stage2_LavaBubble");
                if (old != null) Object.DestroyImmediate(old.gameObject);
                var b = surf.GetComponent<Renderer>().bounds;
                var fx = (GameObject)PrefabUtility.InstantiatePrefab(fxPrefab, chasm);
                fx.transform.position = new Vector3(b.center.x, b.max.y + 0.02f, b.center.z);
                log.AppendLine("용암 거품 FX " + fx.transform.position);
            }
        }


        // ── Z6 VARCO 모델 (2026-12-02, 사용자 승인 컨셉): 회전 톱날, 그네 철판 발판
        // 톱: 원판이 XY 평면·중심 피벗(블록아웃 톱과 같은 방향), 지름 2.4m(이빨 끝)로 — 판정 반경 1.5m는 그대로
        // 발판: 바닥 피벗, 높이의 약 65%가 몸통이고 위는 사슬 고리. 몸통 윗면 = 충돌 상자 윗면이 되게 맞춘다
        const string SawVisual = "Assets/04_Resources/Model/Z6_SawBlade/Z6_SawBlade_Visual.prefab";
        const string PlateVisual = "Assets/04_Resources/Model/Z6_SwingPlate/Z6_SwingPlate_Visual.prefab";
        const float PlateBodyRatio = 0.65f;
        static void DressVarco(Transform root)
        {
            var saw = AssetDatabase.LoadAssetAtPath<GameObject>(SawVisual);
            var plate = AssetDatabase.LoadAssetAtPath<GameObject>(PlateVisual);
            int saws = 0, plates = 0;
            if (saw != null)
                foreach (var rs in Object.FindObjectsByType<RailSaw>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    var t = rs.transform;
                    foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true)) if (r.transform.parent == t) r.enabled = false; // 원판·이빨 도형
                    var h = Holder(t);
                    var go = FitUniform(saw, h, t.position, t.rotation, new Vector3(2.4f, 2.4f, 2.4f));
                    go.name = "SawBlade";
                    saws++;
                }
            if (plate != null)
                foreach (var sw in Object.FindObjectsByType<IronSwing>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    var t = sw.transform; var s = t.lossyScale;
                    var h = Holder(t); h.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z); // 늘린 발판 아래 → 월드 크기
                    var b = LB(plate);
                    float height = s.y / PlateBodyRatio; // 몸통이 충돌 두께와 같게
                    var center = t.position + t.up * (-s.y * 0.5f + height * 0.5f);
                    var go = FitWorld(plate, h, center, t.rotation, new Vector3(s.x, height, s.z));
                    go.name = "SwingPlate";
                    var mr = t.GetComponent<MeshRenderer>(); if (mr) mr.enabled = false;
                    plates++;
                }
            log.AppendLine("VARCO: 톱 " + saws + ", 그네 발판 " + plates + (saw == null || plate == null ? " (모델 없음 있음)" : ""));
        }

        // ── 조명: 구역 분위기 색(점광원 세기·색) + 구역별 후처리(ZoneVolume). 새로 두는 것은 Stage2_Dress/Lighting_Z5Z8 아래(다시 만들 때 지움)
        static readonly (string zone, Vector3 min, Vector3 max, Color filter, float sat, float exposure, float bloom)[] Moods =
        {
            // 5단계 평가 1회차 뒤 (2026-12-02): Z5 채도 낮춤, Z6 붉은 주황, Z7 따뜻하고 밝게, Z8 밝게
            ("Z5", new Vector3(-31, 0, 128), new Vector3(67, 30, 233), new Color(0.97f, 0.98f, 1.0f), -45f, 0.35f, -1f),   // 차갑고 낮은 채도 기록 보관실
            ("Z6", new Vector3(-16, -5, 233), new Vector3(16, 35, 311.9f), new Color(1.12f, 0.88f, 0.78f), 10f, 0.35f, 1.4f), // 붉은 용암 (블루 캐릭터가 보라로 보이지 않게 조금 약하게)
            ("Z7", new Vector3(-16, -5, 311.9f), new Vector3(16, 41.35f, 380f), new Color(1.16f, 1.04f, 0.76f), 6f, 0.7f, 0.6f), // 따뜻한 횃불 오르막
            ("Z8", new Vector3(-16, 16.35f, 380f), new Vector3(16, 46.35f, 414.4f), new Color(0.9f, 0.8f, 1.18f), 10f, 0.55f, 1.3f), // 보라 수정
        };

        // 평가 2회차 (사용자 결정): 기획자 동선 표시(Route 재질 주황 띠)를 금색 룬 바닥 재질로 — Z3→Z5 연결·Z5~Z8
        static void DressRouteMarks(Transform root)
        {
            var rune = AssetDatabase.LoadAssetAtPath<Material>(GuideRuneMat);
            if (rune == null) { log.AppendLine("금색 룬 재질 없음"); return; }
            int n = 0;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.bounds.center.z < 108f) continue;
                var arr = r.sharedMaterials; bool hit = false;
                for (int i = 0; i < arr.Length; i++) if (arr[i] != null && arr[i].name == "Route") { arr[i] = rune; hit = true; }
                if (hit) { r.sharedMaterials = arr; n++; }
            }
            log.AppendLine("동선 표시 → 금색 룬 " + n);
        }

        // 평가 2회차: 단색으로 드러난 블록아웃 → FW01 재질 복사본(결 크기를 블록에 맞춤)
        static void DressFlatBlocks(Transform root)
        {
            Material Tiled(string name, string src, Vector2 tiling)
            {
                var m0 = AssetDatabase.LoadAssetAtPath<Material>(FW + "/Materials/Ruins/" + src + ".mat");
                if (m0 == null) { log.AppendLine("재질 없음 " + src); return null; }
                var m = MatCopy(name, m0);
                foreach (var prop in new[] { "_BaseMap", "_MainTex", "_BumpMap" }) if (m.HasProperty(prop)) m.SetTextureScale(prop, tiling);
                EditorUtility.SetDirty(m); return m;
            }
            int n = 0;
            var floor = Tiled("M_Stage2_Z8_RoundFloor", "M_FW01_Ruins_Floor_01", new Vector2(7f, 7f)); // 28m 블록, 4m 결
            var safe = root.Find("Z8_Reunion_CrystalHall/Safe_Round_Floor")?.GetComponent<MeshRenderer>();
            if (safe && floor) { safe.sharedMaterial = floor; n++; }
            var wall = Tiled("M_Stage2_Z8_SanctumWall", "M_fwOF_Ruins_Wall_01", new Vector2(1.2f, 1.1f));
            if (wall) foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (r.name == "UpperSanctum_Wall") { r.sharedMaterial = wall; n++; }
            log.AppendLine("단색 블록 재질 " + n);
        }

        static void DressLighting(Transform root)
        {
            var dress = root.Find("Stage2_Dress") ?? new GameObject("Stage2_Dress").transform;
            if (dress.parent != root) dress.SetParent(root, false);
            var old = dress.Find("Lighting_Z5Z8"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var g = new GameObject("Lighting_Z5Z8").transform; g.SetParent(dress, false);

            // Z5: 방 가운데 채움 빛을 차가운 청백색으로 밝게, 유물 빛은 따뜻한 강조로 남긴다
            var maze = root.Find("Z5_Cooperative_Maze");
            foreach (var l in maze.GetComponentsInChildren<Light>(true))
            {
                if (l.name == "Room_Central_Fill")
                {
                    l.color = new Color(0.86f, 0.9f, 1f); l.intensity = 18f; l.range = 24f;
                    // 궁륭 안(높이 10)에 있으면 천장 돌에 흰 반사가 들쭉날쭉 맺힌다 → 바닥 위 약 2.3m로 (평가 1회차)
                    var p = l.transform.position; if (p.y > 8.4f) l.transform.position = new Vector3(p.x, 8.3f, p.z);
                }
                else if (l.name == "Warm_Relic_Light") { l.intensity = 4.5f; l.range = 8f; }
                l.shadows = LightShadows.None;
            }
            foreach (var x in new[] { -18f, 18f, 54f }) AddLight(g, "Z5_Forecourt_Light", new Vector3(x, 10f, 131f), new Color(0.72f, 0.84f, 1f), 12f, 16f);
            // Z6: 용암 빛 강하게
            foreach (var l in root.Find("Z6_Playable_ChainChasm").GetComponentsInChildren<Light>(true))
                if (l.name == "Lava_Glow") { l.intensity = 12f; l.range = 18f; l.shadows = LightShadows.None; }
            // Z6: 그네 아래 용암 주황 채움 빛 (평가 1회차: 자주색으로 보임 → 붉은 주황으로)
            foreach (var z in new[] { 252f, 263f, 274f, 285f, 296f }) AddLight(g, "Z6_Lava_Fill", new Vector3(0f, 4f, z), new Color(1f, 0.45f, 0.15f), 14f, 18f);
            // Z7: 대피 홈마다 FW01 횃불 + 따뜻한 점광원
            var torch = P("P_FW01_StandingTorch_Lit_01");
            var tb = LB(torch);
            int torches = 0;
            // 2026-12-02 재설계 통로가 있으면 새 대피 홈 6개(Z7_Corridor/Markers/Refuge_*), 없으면 기존 홈 발판
            var corridor = root.Find("Z7_Narrowing_Roller_Ascent/Z7_Corridor/Markers");
            // 2026-12-10 대피 홈 배치(A·B): 횃불은 Stage2Z7Corridor.BuildRefuges가 홈 묶음 안에 직접 만든다 (닫힌 홈 횃불이 같이 꺼지게)
            bool refugeLayout = root.Find("Z7_Narrowing_Roller_Ascent/Z7_Corridor/Refuges") != null;
            if (!refugeLayout)
            foreach (Transform t in corridor != null ? corridor : root.Find("Z7_Narrowing_Roller_Ascent/Z7_Refuges"))
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(t.name, @"^Refuge_[LR]\d+$")) continue; // 홈 바닥 발판 / 홈 위치 표시
                float side = Mathf.Sign(t.position.x);
                float floorY = corridor != null ? t.position.y : t.GetComponent<Renderer>().bounds.max.y;
                var foot = corridor != null ? new Vector3(t.position.x + side * 0.7f, floorY + 0.2f * 1.3f, t.position.z + 1.3f)
                                            : new Vector3(t.position.x + side * 0.6f, floorY, t.position.z + 1.3f);
                var go = FitWorld(torch, g, foot + Vector3.up * tb.size.y * 0.5f, Quaternion.identity, tb.size);
                go.name = "Z7_Torch";
                AddLight(g, "Z7_Torch_Light", foot + Vector3.up * (tb.size.y + 0.15f), new Color(1f, 0.62f, 0.3f), 7f, 11f);
                torches++;
            }
            // Z7: 통로 가운데 따뜻한 채움 빛 (홈 횃불 반대쪽이 어두움), Z8: 홀 채움 빛
            for (float z = 314.4f; z <= 370.4f; z += 8f) AddLight(g, "Z7_Corridor_Fill", new Vector3(0f, 10.35f + (z - 312.4f) * 0.2f + 4.5f, z), new Color(1f, 0.74f, 0.45f), 9f, 13f);
            foreach (var z in new[] { 300.4f, 307.4f }) AddLight(g, "Z7_Link_Light", new Vector3(0f, 14.35f, z), new Color(1f, 0.72f, 0.45f), 12f, 14f); // 평가 3회차: Z6 출구·Z7 아래가 기준선보다 조금 어두움
            foreach (var p in new[] { new Vector3(-6f, 27.35f, 394.4f), new Vector3(6f, 27.35f, 394.4f), new Vector3(0f, 26.35f, 386.4f) }) AddLight(g, "Z8_Hall_Fill", p, new Color(0.72f, 0.5f, 1f), 12f, 18f);
            // 평가 2회차: 앞마당에서 본 미로 바깥벽(가운데가 어두움), Z6 출구에서 돌아본 그네 쪽
            for (float x = -24f; x <= 60f; x += 12f) AddLight(g, "Z5_OuterWall_Wash", new Vector3(x, 9f, 133f), new Color(0.8f, 0.88f, 1f), 8f, 10f);
            foreach (var z in new[] { 256f, 264f, 272f, 280f, 288f }) AddLight(g, "Z6_Swing_Fill", new Vector3(0f, 12f, z), new Color(1f, 0.6f, 0.35f), 18f, 16f);
            // 미로 입구 표시: 레드 시작 방(서쪽, x -18) / 블루 시작 방(동쪽, x 54) 입구 양옆 횃불 + 색 빛
            foreach (var (x, c) in new[] { (-18f, new Color(1f, 0.35f, 0.3f)), (54f, new Color(0.35f, 0.6f, 1f)) })
            {
                foreach (var dx in new[] { -2.4f, 2.4f })
                {
                    var foot = new Vector3(x + dx, 6.02f, 134.6f);
                    var tg = FitWorld(torch, g, foot + Vector3.up * tb.size.y * 0.5f, Quaternion.identity, tb.size); tg.name = "Z5_Entrance_Torch";
                }
                AddLight(g, "Z5_Entrance_Light", new Vector3(x, 9.5f, 134f), c, 10f, 9f);
            }
            DressRouteMarks(root);
            DressFlatBlocks(root);
            // 구역별 후처리
            foreach (var mood in Moods)
            {
                var vp = Profile(mood.zone, mood.filter, mood.sat, mood.exposure, mood.bloom);
                var vg = new GameObject("Volume_" + mood.zone); vg.transform.SetParent(g, false);
                var vol = vg.AddComponent<Volume>(); vol.isGlobal = true; vol.priority = 2; vol.weight = 0f; vol.sharedProfile = vp;
                var zv = vg.AddComponent<ZoneVolume>(); var b = new Bounds(); b.SetMinMax(mood.min, mood.max); zv.Configure(b, 4f);
            }
            log.AppendLine("조명: Z7 횃불 " + torches + ", 구역 후처리 " + Moods.Length);
        }

        static void AddLight(Transform parent, string name, Vector3 pos, Color c, float intensity, float range)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false); go.transform.position = pos;
            var l = go.AddComponent<Light>(); l.type = LightType.Point; l.color = c; l.intensity = intensity; l.range = range; l.shadows = LightShadows.None;
        }

        static VolumeProfile Profile(string zone, Color filter, float sat, float exposure, float bloom)
        {
            string path = "Assets/04_Resources/Map/Stage2/VP_Stage2_" + zone + ".asset";
            var vp = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (vp == null) { vp = ScriptableObject.CreateInstance<VolumeProfile>(); AssetDatabase.CreateAsset(vp, path); }
            foreach (var c in vp.components.ToList()) { vp.Remove(c.GetType()); Object.DestroyImmediate(c, true); }
            var ca = vp.Add<ColorAdjustments>(true);
            ca.colorFilter.value = filter; ca.saturation.value = sat; ca.postExposure.value = exposure;
            ca.hueShift.overrideState = false; ca.contrast.overrideState = false;
            if (bloom >= 0) { var bl = vp.Add<Bloom>(false); bl.intensity.overrideState = true; bl.intensity.value = bloom; bl.threshold.overrideState = true; bl.threshold.value = 0.85f; }
            foreach (var c in vp.components) { c.name = c.GetType().Name; if (!AssetDatabase.IsSubAsset(c)) AssetDatabase.AddObjectToAsset(c, vp); }
            EditorUtility.SetDirty(vp);
            return vp;
        }

        // ── Z8 마법의 돌: 바위 모양에 마법 수정 셰이더(보라) + 반짝이. 떠 있는 수정 장식도 같은 재질, 의식 무늬는 금색 룬
        static void DressMagicStone(Transform root)
        {
            var src = AssetDatabase.LoadAssetAtPath<Material>(CrystalSrc);
            var mat = MatCopy("M_Stage2_MagicStone", src);
            mat.SetColor("_Tint", new Color(0.72f, 0.45f, 1f)); mat.SetColor("_GlowColor", new Color(0.85f, 0.55f, 1f));
            mat.SetFloat("_Alpha", 1f); mat.SetFloat("_Emission", 0.6f); mat.SetFloat("_Brightness", 1.05f);
            EditorUtility.SetDirty(mat);
            var z8 = root.Find("Z8_Reunion_CrystalHall");
            var stone = z8.Find("Magic_Stone_Proxy");
            if (stone != null)
            {
                var h = Holder(stone);
                // 부모(2×3×2로 늘림·기울임) 늘림을 되돌린 묶음 아래 → 월드 크기로 맞춘다
                var s = stone.lossyScale; h.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
                // 선돌(세로로 긴 돌) 모양 — 기획자 자리표시(2×3×2, 기울임)와 같은 방향·크기 안에
                var go = FitUniform(P("P_fwOF_Standing_Stone_02"), h, stone.position, stone.rotation, new Vector3(2.2f, 3.2f, 2.2f));
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { var arr = r.sharedMaterials; for (int i = 0; i < arr.Length; i++) arr[i] = mat; r.sharedMaterials = arr; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
                var sp = AssetDatabase.LoadAssetAtPath<GameObject>(FW + "/Particles/VFX_FW01_LootSparkle_01.prefab");
                if (sp != null) { var p = (GameObject)PrefabUtility.InstantiatePrefab(sp, h); p.transform.position = stone.position; p.transform.localScale = Vector3.one * 2f; }
                var mr = stone.GetComponent<MeshRenderer>(); if (mr) mr.enabled = false;
            }
            int crystals = 0, inlays = 0;
            var rune = AssetDatabase.LoadAssetAtPath<Material>(RuneMat);
            var sanctum = root.Find("Dungeon_Spatial_Pass/Z8_Crystal_Sanctum");
            if (sanctum != null)
                foreach (var r in sanctum.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var t = r.transform;
                    if (t.name == "Floating_Crystal" || (t.parent != null && t.parent.name == "Floating_Crystal") || (r.sharedMaterial != null && r.sharedMaterial.name == "Look_Crystal")) { r.sharedMaterial = mat; crystals++; }
                    else if ((t.name == "Ritual_Inlay" || (t.parent != null && t.parent.name == "Ritual_Inlay")) && rune != null) { r.sharedMaterial = rune; inlays++; }
                }
            // 떠 있는 수정 조각(꽃잎 3개): 마법의 돌이 떠오를 때 아래에 남아 몸통이 뚫고 지나가 보였다 → 끈다 (2026-12-10 사용자 결정 "꽃잎 삭제")
            int petals = 0;
            if (sanctum != null)
                foreach (Transform t in sanctum.GetComponentsInChildren<Transform>(true))
                    if (t.name == "Floating_Crystal" && t.gameObject.activeSelf) { Undo.RecordObject(t.gameObject, "Z8 petals"); t.gameObject.SetActive(false); petals++; }
            log.AppendLine("Z8 마법의 돌, 수정 " + crystals + " (꽃잎 끔 " + petals + "), 금색 무늬 " + inlays);
        }
    }
}
#endif
