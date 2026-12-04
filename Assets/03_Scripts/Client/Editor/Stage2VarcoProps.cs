#if UNITY_EDITOR
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // Stage2 VARCO 소품 3종(관측대·밧줄 뭉치·윈치) 가져오기와 맵 적용.
    // 모델: Assets/04_Resources/Model/<이름>/<이름>.fbx + base_color.png + normal.png
    // 재질: Assets/04_Resources/Material/Client/<이름>/M_<이름>.mat (URP Lit)
    // 겉모습 프리팹: Assets/04_Resources/Model/<이름>/<이름>_Visual.prefab
    public static class Stage2VarcoProps
    {
        public static readonly string[] Names = { "ObservationConsole", "RopeCoil", "RopeWinch" };
        static string ModelDir(string n) => "Assets/04_Resources/Model/" + n;
        static string MatDir(string n) => "Assets/04_Resources/Material/Client/" + n;

        // 1) 임포트 설정·재질·겉모습 프리팹 만들기
        public static string Setup(string n)
        {
            string fbx = ModelDir(n) + "/" + n + ".fbx";
            var mi = (ModelImporter)AssetImporter.GetAtPath(fbx);
            if (mi == null) return "FBX 없음: " + fbx;
            mi.bakeAxisConversion = true;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.importAnimation = false;
            mi.SaveAndReimport();

            var bc = ModelDir(n) + "/base_color.png"; var nm = ModelDir(n) + "/normal.png";
            if (File.Exists(nm)) { var ti = (TextureImporter)AssetImporter.GetAtPath(nm); if (ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); } }
            if (File.Exists(bc)) { var ti = (TextureImporter)AssetImporter.GetAtPath(bc); ti.maxTextureSize = 2048; ti.SaveAndReimport(); }

            if (!AssetDatabase.IsValidFolder(MatDir(n))) AssetDatabase.CreateFolder("Assets/04_Resources/Material/Client", n);
            string matPath = MatDir(n) + "/M_" + n + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, matPath); }
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(bc));
            var nt = AssetDatabase.LoadAssetAtPath<Texture2D>(nm);
            if (nt != null) { mat.SetTexture("_BumpMap", nt); mat.EnableKeyword("_NORMALMAP"); }
            mat.SetFloat("_Smoothness", 0.15f);
            EditorUtility.SetDirty(mat);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = mat;
            if (n == "ObservationConsole") AddGlowOrb(go);
            string prefabPath = ModelDir(n) + "/" + n + "_Visual.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            Object.DestroyImmediate(go);
            AssetDatabase.SaveAssets();
            var b = Bounds(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
            int tri = model.GetComponentsInChildren<MeshFilter>().Sum(f => f.sharedMesh ? f.sharedMesh.triangles.Length / 3 : 0);
            return n + ": 크기 " + b.size.ToString("F2") + " 중심 " + b.center.ToString("F2") + " 삼각형 " + tri;
        }

        // 관측대 수정구: VARCO 텍스처에서 수정구가 파랗게 안 나와(재메시 때 다시 구운 텍스처) 빛나는 구를 겹친다.
        // 모델 윤곽으로 잰 값: 모델 높이 1 기준 중심 0.817, 반지름 0.199 (맵 높이 1.7m에서 중심 1.38m, 반지름 0.33m)
        const string OrbMatPath = "Assets/04_Resources/Material/Client/ObservationConsole/M_ObservationOrb.mat";
        static void AddGlowOrb(GameObject root)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(OrbMatPath);
            // 스스로 빛나 보이게 Unlit (Lit + 스크립트로 켠 _EMISSION은 화면에 반영되지 않았다)
            if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")); AssetDatabase.CreateAsset(mat, OrbMatPath); }
            mat.shader = Shader.Find("Universal Render Pipeline/Unlit");
            mat.SetColor("_BaseColor", new Color(0.45f, 0.8f, 1f));
            EditorUtility.SetDirty(mat);
            var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.DestroyImmediate(orb.GetComponent<Collider>());
            orb.name = "GlowOrb";
            orb.transform.SetParent(root.transform, false);
            orb.transform.localPosition = new Vector3(0, 0.817f, 0);
            orb.transform.localScale = Vector3.one * 0.405f;
            var mr = orb.GetComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static Bounds Bounds(GameObject g)
        {
            var rs = g.GetComponentsInChildren<Renderer>(); var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
        }

        // 겉모습을 바닥 위 한 점에 균일 배율로 세운다 (높이 h 기준, yaw는 모델 앞면 보정)
        static GameObject Place(string n, Transform parent, Vector3 floorPoint, float height, float yaw, string name)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir(n) + "/" + n + "_Visual.prefab");
            var b = Bounds(prefab);
            float s = height / b.size.y;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
            go.name = name;
            go.transform.localScale = Vector3.one * s;
            go.transform.rotation = Quaternion.Euler(0, yaw, 0);
            var c = go.transform.rotation * new Vector3(b.center.x, b.min.y, b.center.z) * s;
            go.transform.position = floorPoint - c;
            go.transform.SetParent(parent, true);
            return go;
        }

        static void Off(Transform t) { if (t == null) return; var r = t.GetComponent<MeshRenderer>(); if (r) r.enabled = false; }

        // 2) 맵 적용 (다시 실행하면 이전 것을 지우고 새로 만든다)
        public static string Apply(float consoleYaw, float coilYaw, float winchYaw)
        {
            var sb = new StringBuilder();
            var root = GameObject.Find("Stage02_Rough_20261127").transform;
            var dress = root.Find("Stage2_Dress");
            var old = dress.Find("Props_VARCO"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var g = new GameObject("Props_VARCO").transform; g.SetParent(dress, false);

            // 관측대: 충돌 상자는 그대로, 겉모습만. 기획자 렌즈·눈동자 장식은 끈다.
            var console = root.Find("Z1_GlassMemory_5x6/Observation_Console");
            Off(console);
            var cb = console.position - Vector3.up * console.lossyScale.y * 0.5f;
            Place("ObservationConsole", g, new Vector3(console.position.x, cb.y, console.position.z), 1.7f, consoleYaw, "ObservationConsole");
            foreach (var t in root.Find("Dungeon_Spatial_Pass").GetComponentsInChildren<Transform>(true).Where(x => x.name == "Observation_Lens" || x.name == "Eye_Pupil")) Off(t);
            sb.AppendLine("관측대 적용");

            // 밧줄 뭉치: 줍기 전까지 RopeRescue가 Rope_Pickup을 켜고 끄므로 그 자식으로 둔다
            var pick = root.Find("Z3_Warehouse_Puzzle/Rope_Pickup");
            var oldc = pick.Find("RopeCoil"); if (oldc != null) Object.DestroyImmediate(oldc.gameObject);
            Off(pick);
            var pb = pick.position - Vector3.up * pick.lossyScale.y * 0.5f;
            var coil = Place("RopeCoil", g, pb, 0.75f, coilYaw, "RopeCoil");
            coil.transform.SetParent(pick, true);
            sb.AppendLine("밧줄 뭉치 적용 (Rope_Pickup 자식)");

            // 윈치: 고리 옆 장식
            var winch = root.Find("Z3_Warehouse_Puzzle/Rope_Winch");
            Off(winch);
            var wb = winch.position - Vector3.up * winch.lossyScale.y * 0.5f;
            Place("RopeWinch", g, wb, 1.5f, winchYaw, "RopeWinch");
            sb.AppendLine("윈치 적용");

            // 내려간 밧줄: 네모 막대 → 원기둥 모양
            var line = root.Find("Z3_Warehouse_Puzzle/Deployed_Rope");
            if (line != null && line.GetComponent<MeshFilter>().sharedMesh.name == "Cube") // 두 번 실행해도 길이가 다시 줄지 않게
            {
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                var mesh = tmp.GetComponent<MeshFilter>().sharedMesh; Object.DestroyImmediate(tmp);
                var mf = line.GetComponent<MeshFilter>(); mf.sharedMesh = mesh;
                var s = line.localScale; line.localScale = new Vector3(s.x, s.y * 0.5f, s.z); // 원기둥 메시는 높이 2
                sb.AppendLine("내려간 밧줄을 원기둥으로");
            }

            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return sb.ToString();
        }

        // 3) 세트 프리팹(혼자용·온라인용)에도 같은 겉모습을 넣는다
        public static string ApplyToSetPrefabs()
        {
            var sb = new StringBuilder();
            string[] paths =
            {
                "Assets/02_Prefabs/Client/Level/Switches/Set_RopeRescue.prefab", "Assets/02_Prefabs/Net/Level/Switches/Set_RopeRescue_Net.prefab",
                "Assets/02_Prefabs/Client/Level/Magic/Set_GlassBridge_5x5.prefab", "Assets/02_Prefabs/Net/Level/Magic/Set_GlassBridge_5x5_Net.prefab",
            };
            var trim = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/04_Resources/Map/TriForge Assets/Fantasy Worlds - Forest/Prefabs/Ruins/Interior/P_FW01_Ruins_Int_Floor_Trim_4m_01.prefab");
            foreach (var path in paths)
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    foreach (var t in root.GetComponentsInChildren<Transform>(true).ToList())
                    {
                        if (t == null) continue;
                        if (t.name == "Rope_Pickup") Attach(t, "RopeCoil", 0.75f, 0);
                        else if (t.name == "Rope_Winch") Attach(t, "RopeWinch", 1.5f, 0); // 카툰 윈치(11-29)는 긴 축이 x
                        else if (t.name == "Observation_Console") Attach(t, "ObservationConsole", 1.7f, 180);
                        else if (t.name == "Deployed_Rope")
                        {
                            var mf = t.GetComponent<MeshFilter>();
                            if (mf && mf.sharedMesh && mf.sharedMesh.name == "Cube")
                            {
                                var tmp = GameObject.CreatePrimitive(PrimitiveType.Cylinder); mf.sharedMesh = tmp.GetComponent<MeshFilter>().sharedMesh; Object.DestroyImmediate(tmp);
                                var ls = t.localScale; t.localScale = new Vector3(ls.x, ls.y * 0.5f, ls.z);
                            }
                        }
                        else if (false && t.name == "Frame" && t.GetComponent<MeshRenderer>() != null) // 유리 테두리는 넣지 않음 (Stage2GimmickDresser.RemoveGlassFrames)
                        {
                            var old = t.Find("FW_Frame"); if (old) Object.DestroyImmediate(old.gameObject);
                            var s = t.lossyScale; bool alongZ = s.z > s.x; float len = alongZ ? s.z : s.x;
                            var b = Bounds(trim);
                            var size = new Vector3(len + 0.22f, 0.12f, 0.24f);
                            var go = (GameObject)PrefabUtility.InstantiatePrefab(trim, root.scene);
                            var rot = alongZ ? Quaternion.Euler(0, 90, 0) : Quaternion.identity;
                            var sc = new Vector3(size.x / b.size.x, size.y / b.size.y, size.z / b.size.z);
                            go.transform.localScale = sc; go.transform.rotation = rot;
                            go.transform.position = t.position + Vector3.up * 0.02f - rot * Vector3.Scale(b.center, sc);
                            go.transform.SetParent(t, true); go.name = "FW_Frame";
                            foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                            t.GetComponent<MeshRenderer>().enabled = false;
                        }
                    }
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    sb.AppendLine("세트 프리팹 갱신: " + path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            return sb.ToString();
        }

        // 회색 상자 렌더러를 끄고 그 바닥 가운데에 VARCO 겉모습을 자식으로 붙인다
        static void Attach(Transform t, string n, float height, float yaw)
        {
            var old = t.Find(n); if (old) Object.DestroyImmediate(old.gameObject);
            Off(t);
            var floor = t.position - Vector3.up * t.lossyScale.y * 0.5f;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir(n) + "/" + n + "_Visual.prefab");
            var b = Bounds(prefab); float s = height / b.size.y;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, t.gameObject.scene);
            go.name = n; go.transform.localScale = Vector3.one * s; go.transform.rotation = Quaternion.Euler(0, yaw, 0);
            go.transform.position = floor - go.transform.rotation * new Vector3(b.center.x, b.min.y, b.center.z) * s;
            go.transform.SetParent(t, true);
        }
    }
}
#endif
