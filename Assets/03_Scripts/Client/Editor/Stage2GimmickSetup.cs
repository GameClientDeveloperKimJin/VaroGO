#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fusion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client.EditorTools
{
    // Stage2 Z5~Z8 기믹을 게임 씬(PlayScene_Stage2)에 연결한다. 다시 실행하면 참조만 다시 채운다.
    // 사용: Stage2GimmickSetup.SetupZ5() → 확인 → 씬 저장(SaveScene)
    public static class Stage2GimmickSetup
    {
        const string ScenePath = "Assets/01_Scenes/PlayScene_Stage2.unity";
        const string Root = "Stage02_Rough_20261127";
        const string UiFont = "Assets/04_Resources/UI/ONE Mobile POP SDF.asset";
        const string Pill = "Assets/04_Resources/KIMJIN_ArtWork/UI/Rescue/UI_Rescue_PromptPill.png";
        const string KeyE = "Assets/04_Resources/KIMJIN_ArtWork/UI/Rescue/UI_Rescue_KeyE.png";
        const string DotRed = "Assets/04_Resources/KIMJIN_ArtWork/UI/Rescue/UI_Rescue_PlayerDot_Red.png";
        const string DotBlue = "Assets/04_Resources/KIMJIN_ArtWork/UI/Rescue/UI_Rescue_PlayerDot_Blue.png";

        static Transform Find(string path)
        {
            var root = GameObject.Find(Root);
            var t = root != null ? root.transform.Find(path) : null;
            if (t == null) throw new System.Exception("없음: " + path);
            return t;
        }

        static T Load<T>(string path) where T : Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a == null) throw new System.Exception("에셋 없음: " + path);
            return a;
        }

        static T Ensure<T>(GameObject go) where T : Component
        {
            var c = go.GetComponent<T>();
            return c != null ? c : Undo.AddComponent<T>(go);
        }

        // 씬에 놓인 NetworkObject 루트 (Z1·Z3와 같은 설정: 방장 오브젝트, 방장이 나가도 유지)
        static void EnsureNetworkRoot(GameObject go, StringBuilder log)
        {
            var no = Ensure<NetworkObject>(go);
            Undo.RecordObject(no, "Stage2 setup");
            no.Flags |= NetworkObjectFlags.MasterClientObject;
            no.Flags &= ~(NetworkObjectFlags.DestroyWhenStateAuthorityLeaves | NetworkObjectFlags.AllowStateAuthorityOverride);
            foreach (var nested in go.GetComponentsInChildren<NetworkObject>(true))
                if (nested != no) throw new System.Exception("중첩 NetworkObject: " + nested.name);
            log.AppendLine("  NetworkObject Flags=" + (int)no.Flags);
        }

        static void Set(SerializedObject so, string prop, Object value)
        {
            var p = so.FindProperty(prop);
            if (p == null) throw new System.Exception("필드 없음: " + prop);
            p.objectReferenceValue = value;
        }

        static void SetArray(SerializedObject so, string prop, IList<Object> values)
        {
            var p = so.FindProperty(prop);
            if (p == null) throw new System.Exception("필드 없음: " + prop);
            p.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        // ---- Z5 거꾸로 문 미로 (기획 v1.0, 2026-12-06) ----
        // 방 번호 = 기획서 순서 (0번 줄 = 북쪽). 문 Door_00~23은 예전 순서라 위치로 새 번호에 다시 짝짓는다.
        // 새 오브젝트(봉인 16·열쇠 6·단서판 10·시작 방 유골 2·입구 포털 2·출구 포털)는 없을 때만 만든다. 겉모습은 자식 _Look (꾸미기 도구가 바꾼다).
        static readonly Vector3 Z5Origin = new Vector3(-30f, 6f, 136f);
        const float Z5Cell = 24f;
        const string Z5Mats = "Assets/04_Resources/Map/Stage2/Z5/Glyph/";
        static Vector3 Z5Center(int room) => Z5Origin + new Vector3((room % 4 + 0.5f) * Z5Cell, 0f, (3 - room / 4 + 0.5f) * Z5Cell);

        static Material Z5Mat(string name, Color color, bool unlit)
        {
            string path = Z5Mats + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            if (!AssetDatabase.IsValidFolder(Z5Mats.TrimEnd('/'))) AssetDatabase.CreateFolder("Assets/04_Resources/Map/Stage2/Z5", "Glyph");
            m = new Material(Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", color);
            if (!unlit) m.SetFloat("_Smoothness", 0.25f);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        // 단서판 문양 그림 재질 (2026-12-06, VARCO 문양 시트에서 잘라낸 투명 그림). 그림이 없으면 null → 기본 단색 재질을 쓴다
        static Material GlyphMat(string name, string texture, Color tint)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(Z5Mats + texture + ".png");
            if (tex == null) return null;
            var ti = (TextureImporter)AssetImporter.GetAtPath(Z5Mats + texture + ".png");
            if (!ti.alphaIsTransparency || ti.wrapMode != TextureWrapMode.Clamp) { ti.alphaIsTransparency = true; ti.wrapMode = TextureWrapMode.Clamp; ti.mipmapEnabled = true; ti.SaveAndReimport(); }
            string path = Z5Mats + name + ".mat";
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(unlit); AssetDatabase.CreateAsset(m, path); }
            m.shader = unlit;
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", tint);
            // 잘라내기(알파 테스트): 정렬 문제 없이 판 앞에 겹쳐 그린다
            m.SetFloat("_AlphaClip", 1f); m.SetFloat("_Cutoff", 0.35f); m.EnableKeyword("_ALPHATEST_ON");
            m.SetFloat("_Cull", 0f);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            EditorUtility.SetDirty(m);
            return m;
        }

        // 지금 씬의 Z5 미로에 문양 그림 재질만 다시 넣는다 (SetupZ5 전체를 다시 돌리지 않을 때)
        [MenuItem("VaroGO/Stage2/Z5 단서 문양 그림 넣기")]
        public static string ApplyZ5GlyphArt()
        {
            var dm = Find("Z5_Cooperative_Maze").GetComponent<DoorMaze>();
            var so = new SerializedObject(dm);
            int n = 0;
            foreach (var (field, mat, tex, tint) in new[] {
                ("sunMat", "M_Z5_Glyph_Sun", "T_Z5_Glyph_Sun", Color.white), ("moonMat", "M_Z5_Glyph_Moon", "T_Z5_Glyph_Moon", new Color(0.82f, 0.88f, 1f)),
                ("personMat", "M_Z5_Glyph_Person", "T_Z5_Glyph_Person", Color.white), ("scratchMat", "M_Z5_Glyph_Scratch", "T_Z5_Glyph_Scratch", Color.white) })
            {
                var m = GlyphMat(mat, tex, tint);
                if (m != null) { so.FindProperty(field).objectReferenceValue = m; n++; }
            }
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(dm.gameObject.scene);
            return "문양 재질 " + n + "개";
        }

        static Transform Z5Child(Transform parent, string name)
        {
            var t = parent.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Stage2 setup");
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        // 기본 도형 겉모습 (충돌 없음, 그림자 없음)
        static Transform Z5Shape(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat, Vector3 euler = default)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localEulerAngles = euler; go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        // 자식 _Look이 없을 때만 기본 도형 겉모습을 만든다
        static bool Z5NeedsLook(Transform t, out Transform look)
        {
            look = t.Find("_Look");
            if (look != null) return false;
            look = Z5Child(t, "_Look");
            return true;
        }

        public static string SetupZ5()
        {
            var log = new StringBuilder("Z5 미로 연결 (기획 v1.0)\n");
            var maze = Find("Z5_Cooperative_Maze");
            var go = maze.gameObject;
            var dm = Ensure<DoorMaze>(go);
            EnsureNetworkRoot(go, log);
            Ensure<VaroGO.Net.NetDoorMazeState>(go);

            var sun = Z5Mat("M_Z5_Sun", new Color(1f, 0.78f, 0.25f), true);
            var moon = Z5Mat("M_Z5_Moon", new Color(0.12f, 0.12f, 0.18f), false);
            var person = Z5Mat("M_Z5_Person", new Color(0.55f, 0.8f, 1f), true);
            var scratch = Z5Mat("M_Z5_Scratch", new Color(0.92f, 0.9f, 0.85f), true);
            var paper = Z5Mat("M_Z5_Paper", new Color(0.62f, 0.52f, 0.34f), false);
            var bone = Z5Mat("M_Z5_Bone", new Color(0.86f, 0.82f, 0.7f), false);
            var gold = Load<Material>("Assets/04_Resources/Map/Stage2/Z5/Gold.mat");
            var portalRed = Z5Mat("M_Z5_PortalRed", new Color(1f, 0.3f, 0.3f), true);
            var portalBlue = Z5Mat("M_Z5_PortalBlue", new Color(0.35f, 0.6f, 1f), true);
            var portalGold = Z5Mat("M_Z5_PortalGold", new Color(1f, 0.85f, 0.4f), true);
            var stone = Load<Material>("Assets/04_Resources/Map/Stage2/Z5/Walls.mat");

            // 문: 새 번호의 두 방 사이 가운데에 가장 가까운 Door_xx
            var model = new DoorMazeModel(1);
            var oldDoors = Enumerable.Range(0, DoorMazeModel.Edges).Select(i => Find("Z5_Cooperative_Maze/Door_" + i.ToString("00"))).ToList();
            var doors = new List<Object>();
            var map = new StringBuilder();
            for (int e = 0; e < DoorMazeModel.Edges; e++)
            {
                var mid = (Z5Center(model.From[e]) + Z5Center(model.To[e])) * 0.5f;
                var best = oldDoors.OrderBy(d => new Vector2(d.position.x - mid.x, d.position.z - mid.z).sqrMagnitude).First();
                if (new Vector2(best.position.x - mid.x, best.position.z - mid.z).magnitude > 1f) throw new System.Exception("문 짝 없음 " + e);
                if (doors.Contains(best)) throw new System.Exception("문 중복 " + best.name);
                doors.Add(best);
                map.Append(e).Append('=').Append(best.name.Substring(5)).Append(model.Color[e] < 0 ? "(통로) " : " ");
            }
            log.AppendLine("  문 번호: " + map);

            var ceilings = new List<Object>();
            var rooms = maze.Cast<Transform>().Where(t => System.Text.RegularExpressions.Regex.IsMatch(t.name, @"^Room_\d\d_")).OrderBy(t => t.name).ToList();
            if (rooms.Count != DoorMazeModel.Rooms) throw new System.Exception("방 개수 " + rooms.Count);
            foreach (var r in rooms)
            {
                var c = r.Find("Ceiling_Falls_On_Trap");
                if (c == null) throw new System.Exception("천장 없음: " + r.name);
                ceilings.Add(c);
                // 예전 방 이름 부조 글자(DAWN SEED 등)는 새 규칙에서 틀린 단서가 되므로 숨김
                foreach (var tm in r.GetComponentsInChildren<TextMesh>(true))
                {
                    var mr = tm.GetComponent<MeshRenderer>();
                    if (mr != null && mr.enabled) { Undo.RecordObject(mr, "Stage2 setup"); mr.enabled = false; }
                }
                // 예전 유물(단서용)은 숨김: 충돌도 끈다 (받침대·조명은 16방이 같아 유지)
                var relic = r.Find("Relic");
                if (relic != null)
                {
                    foreach (var col in relic.GetComponents<Collider>()) { Undo.RecordObject(col, "Stage2 setup"); col.enabled = false; }
                    foreach (var ren in relic.GetComponents<Renderer>()) { Undo.RecordObject(ren, "Stage2 setup"); ren.enabled = false; }
                }
            }

            // 봉인 16 (방 가운데 바닥, 모두 같은 모양 → 출구가 겉으로 드러나지 않음)
            var sealRoot = Z5Child(maze, "Z5_Seals");
            var seals = new List<Object>();
            for (int r = 0; r < DoorMazeModel.Rooms; r++)
            {
                var t = Z5Child(sealRoot, "Z5_Seal_R" + (r + 1).ToString("00"));
                t.position = Z5Center(r);
                if (Z5NeedsLook(t, out var look))
                {
                    Z5Shape(look, "Disc", PrimitiveType.Cylinder, new Vector3(0f, 0.04f, 0f), new Vector3(1.8f, 0.04f, 1.8f), stone);
                    Z5Shape(look, "Medallion", PrimitiveType.Cylinder, new Vector3(0f, 0.09f, 0f), new Vector3(0.9f, 0.02f, 0.9f), gold);
                }
                seals.Add(t);
            }

            // 열쇠 8 (받침대 위로 옮겨진다)
            var keyRoot = Z5Child(maze, "Z5_Keys");
            var keys = new List<Object>();
            for (int k = 0; k < DoorMazeModel.MaxKeys; k++)
            {
                var t = Z5Child(keyRoot, "Z5_Key_" + k);
                if (Z5NeedsLook(t, out var look))
                {
                    Z5Shape(look, "Ring", PrimitiveType.Cylinder, new Vector3(0f, 0.25f, 0f), new Vector3(0.36f, 0.03f, 0.36f), sun, new Vector3(90f, 0f, 0f));
                    Z5Shape(look, "Stem", PrimitiveType.Cube, new Vector3(0f, -0.12f, 0f), new Vector3(0.08f, 0.55f, 0.06f), sun);
                    Z5Shape(look, "Tooth", PrimitiveType.Cube, new Vector3(0.09f, -0.33f, 0f), new Vector3(0.14f, 0.07f, 0.06f), sun);
                }
                keys.Add(t);
            }

            // 단서판 10 (열쇠 방 북쪽 벽으로 옮겨진다. 문양은 실행 중 Glyphs로 만든다)
            var clueRoot = Z5Child(maze, "Z5_Clues");
            var clues = new List<Object>();
            for (int n = 0; n < 10; n++)
            {
                var t = Z5Child(clueRoot, "Z5_Clue_" + n);
                if (Z5NeedsLook(t, out var look))
                    Z5Shape(look, "Tablet", PrimitiveType.Cube, Vector3.zero, new Vector3(1.4f, 1.6f, 0.15f), paper);
                clues.Add(t);
            }

            // 시작 방 유골 2 (해골·갈비뼈·지도 + 레드 일기장 / 블루 해독 벽화)
            var remains = new List<Object>();
            for (int a = 0; a < 2; a++)
            {
                var t = Z5Child(maze, a == 0 ? "Z5_StartRemains_Red" : "Z5_StartRemains_Blue");
                if (Z5NeedsLook(t, out var look))
                {
                    Z5Shape(look, "Skull", PrimitiveType.Sphere, new Vector3(0f, 0.22f, 0f), new Vector3(0.4f, 0.42f, 0.4f), bone);
                    for (int i = 0; i < 4; i++) Z5Shape(look, "Rib", PrimitiveType.Cube, new Vector3(0.1f, 0.07f, 0.4f + i * 0.18f), new Vector3(0.55f, 0.07f, 0.08f), bone);
                    Z5Shape(look, "OldMap", PrimitiveType.Cube, new Vector3(-0.9f, 0.04f, 0.4f), new Vector3(1.1f, 0.03f, 0.85f), paper);
                    if (a == 0)
                    {
                        Z5Shape(look, "DiaryPageL", PrimitiveType.Cube, new Vector3(0.9f, 0.08f, 0.2f), new Vector3(0.4f, 0.06f, 0.55f), paper, new Vector3(0f, 0f, -10f));
                        Z5Shape(look, "DiaryPageR", PrimitiveType.Cube, new Vector3(1.28f, 0.08f, 0.2f), new Vector3(0.4f, 0.06f, 0.55f), paper, new Vector3(0f, 0f, 10f));
                    }
                    else
                    {
                        Z5Shape(look, "Mural", PrimitiveType.Cube, new Vector3(1.1f, 0.85f, 0.9f), new Vector3(1.6f, 1.6f, 0.12f), stone);
                        for (int i = 0; i < 4; i++)
                        {
                            Z5Shape(look, "MuralSun", PrimitiveType.Sphere, new Vector3(0.6f + i * 0.33f, 1.25f, 0.83f), new Vector3(0.2f, 0.2f, 0.05f), sun);
                            Z5Shape(look, "MuralPerson", PrimitiveType.Capsule, new Vector3(0.6f + i * 0.33f, 0.6f, 0.83f), new Vector3(0.13f, 0.18f, 0.05f), person);
                        }
                    }
                }
                remains.Add(t);
            }

            // 입구 포털 2 (예전 시작 방 입구 앞, 남쪽을 봄)
            var portals = new List<Object>();
            for (int a = 0; a < 2; a++)
            {
                var t = Z5Child(maze, a == 0 ? "Z5_EntryPortal_Red" : "Z5_EntryPortal_Blue");
                t.SetPositionAndRotation(new Vector3(a == 0 ? -18f : 54f, 6f, 135.2f), Quaternion.Euler(0f, 180f, 0f));
                if (Z5NeedsLook(t, out var look))
                    Z5Shape(look, "Glow", PrimitiveType.Cube, new Vector3(0f, 1.6f, 0f), new Vector3(1.8f, 3f, 0.08f), a == 0 ? portalRed : portalBlue);
                portals.Add(t);
            }
            var exit = Z5Child(maze, "Z5_ExitPortal");
            if (Z5NeedsLook(exit, out var exitLook))
                Z5Shape(exitLook, "Glow", PrimitiveType.Cube, new Vector3(0f, 1.5f, 0f), new Vector3(2f, 2.9f, 0.08f), portalGold);
            exit.gameObject.SetActive(false);

            // 예전 연결 정리: 출구 바닥 표시(정답이 드러남)·역할별 글자 단서 끔
            foreach (var oldName in new[] { "Exit_Seal_Both_Players", "Runtime_Role_Clues" })
            {
                var t = maze.Find(oldName);
                if (t != null && t.gameObject.activeSelf) { Undo.RecordObject(t.gameObject, "Stage2 setup"); t.gameObject.SetActive(false); }
            }

            var so = new SerializedObject(dm);
            so.FindProperty("originLocal").vector3Value = maze.InverseTransformPoint(Z5Origin);
            so.FindProperty("cell").floatValue = Z5Cell;
            so.FindProperty("roomWidth").floatValue = Z5Cell;
            SetArray(so, "doors", doors);
            SetArray(so, "ceilings", ceilings);
            SetArray(so, "startSeals", new Object[] { Find("Z5_Cooperative_Maze/Start_Seal_0").gameObject, Find("Z5_Cooperative_Maze/Start_Seal_1").gameObject });
            SetArray(so, "seals", seals);
            SetArray(so, "keys", keys);
            SetArray(so, "clues", clues);
            SetArray(so, "startRemains", remains);
            SetArray(so, "entryPortals", portals);
            Set(so, "exitPortal", exit);
            // 빛 문 겉모습이 있으면 문 위 색 문양용 발광 재질 (Stage2Dresser.DressMazeLightDoors가 만든다), 없으면 예전 문 재질
            Set(so, "redDoor", Load<Material>("Assets/04_Resources/Material/Client/Z5_LightDoor/M_Z5_DoorRuneRed.mat") ?? Load<Material>("Assets/04_Resources/Map/Stage2/Z5/Red.mat"));
            Set(so, "blueDoor", Load<Material>("Assets/04_Resources/Material/Client/Z5_LightDoor/M_Z5_DoorRuneBlue.mat") ?? Load<Material>("Assets/04_Resources/Map/Stage2/Z5/Blue.mat"));
            Set(so, "sunMat", GlyphMat("M_Z5_Glyph_Sun", "T_Z5_Glyph_Sun", Color.white) ?? sun);
            Set(so, "moonMat", GlyphMat("M_Z5_Glyph_Moon", "T_Z5_Glyph_Moon", new Color(0.82f, 0.88f, 1f)) ?? moon);
            Set(so, "personMat", GlyphMat("M_Z5_Glyph_Person", "T_Z5_Glyph_Person", Color.white) ?? person);
            Set(so, "scratchMat", GlyphMat("M_Z5_Glyph_Scratch", "T_Z5_Glyph_Scratch", Color.white) ?? scratch);
            Set(so, "nextZoneSpawn", Find("Z6_Lava_IronSwings/CP_Z6_Entry/Spawn"));
            so.ApplyModifiedProperties();
            log.AppendLine($"  문 {doors.Count}, 천장 {ceilings.Count}, 봉인 {seals.Count}, 열쇠 {keys.Count}, 단서판 {clues.Count}, 유골 2, 입구 포털 2, 출구 포털 1");

            // 안내 UI (미로 루트 아래, 화면 덮개 캔버스)
            var hudT = maze.Find("UI_DoorMazeHud");
            GameObject hud;
            if (hudT == null)
            {
                hud = new GameObject("UI_DoorMazeHud", typeof(RectTransform));
                Undo.RegisterCreatedObjectUndo(hud, "Stage2 setup");
                hud.transform.SetParent(maze, false);
            }
            else hud = hudT.gameObject;
            var h = Ensure<DoorMazeHud>(hud);
            var hso = new SerializedObject(h);
            Set(hso, "maze", dm);
            Set(hso, "font", Load<TMPro.TMP_FontAsset>(UiFont));
            Set(hso, "pillSprite", Load<Sprite>(Pill));
            Set(hso, "keySprite", Load<Sprite>(KeyE));
            Set(hso, "redDot", Load<Sprite>(DotRed));
            Set(hso, "blueDot", Load<Sprite>(DotBlue));
            hso.ApplyModifiedProperties();
            log.AppendLine("  안내 UI 연결");

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(go.scene);
            return log.ToString();
        }

        // ---- Z6 용암 위 철 그네 ----
        // 시제품 값 (MapDesign_Stage2, 2026-12-02). 앵커·용암탄 끝점은 z +64
        static readonly (float amp, float period, float phase, Vector3 anchor)[] SwingValues =
        {
            (2.1f, 3.2f, 0f, new Vector3(-1, 17, 188.5f)),
            (3.4f, 3.7f, 0.65f, new Vector3(1, 17, 193.3f)),
            (2.6f, 2.35f, 1.35f, new Vector3(-1, 17, 198.1f)),
            (4.1f, 4.6f, 2.25f, new Vector3(1, 17, 202.9f)),   // 4·5·6번 주기는 2026-12-02 조정값 (발판 최고 6m/s 이하). 시제품은 4.1 / 2.15 / 2.85
            (2.8f, 3.0f, 0.35f, new Vector3(-1, 17, 207.7f)),
            (3.7f, 4.0f, 1.8f, new Vector3(1, 17, 212.5f)),
            // 2026-12-09 Z6 확장: 7~9번 (4~6번과 비슷한 범위, 간격 4.8m 유지)
            (3.0f, 3.4f, 1.0f, new Vector3(-1, 17, 217.3f)),
            (3.6f, 3.9f, 2.6f, new Vector3(1, 17, 222.1f)),
            (2.7f, 3.0f, 0.5f, new Vector3(-1, 17, 226.9f)),
        };
        static readonly (string name, MagicType type, float period, float phase)[] BatValues =
        {
            ("Bat_Common", MagicType.Common, 7f, 0f),
            ("Bat_RedOnly", MagicType.Red, 7.6f, 2.5f),
            ("Bat_BlueOnly", MagicType.Blue, 8.2f, 5f),
        };
        static readonly (Vector3 left, Vector3 right, float period, float phase, float arc)[] ArcValues =
        {
            // 2026-12-09 Z6 확장: 늘어난 구간(그네 9개)에 고르게 (시제품 z 196·204·212 → 196·208·222)
            (new Vector3(-11, 1.7f, 196), new Vector3(11, 1.7f, 197), 7f, 0f, 7.5f),
            (new Vector3(-11, 1.7f, 208), new Vector3(11, 1.7f, 209), 7.4f, 2.3f, 8.5f),
            (new Vector3(-11, 1.7f, 222), new Vector3(11, 1.7f, 223), 7.8f, 4.6f, 9.5f),
        };
        // 톱날 자리: 이 번호 그네와 다음 그네 사이 (3·4번 사이, 5·6번 사이, 7·8번 사이, 8·9번 사이 — 2026-12-11 사용자 요청으로 4번 추가)
        static readonly int[] SawAfterSwing = { 3, 5, 7, 8 };
        // 톱 시작 어긋남: 시제품은 번호 × 2. 톱 1은 3.75 (그네 3→4 점프 틈이 매번 0.6초 이상 열리게, 2026-12-02 조정값)
        static readonly float[] SawPhase = { 3.75f, 2f, 4f, 6f };
        // 톱 가운데(판정 중심) 높이 = 앞뒤 발판 윗면 평균 + 이 값 (2026-12-09 팀 테스트 "점프할 때 안 맞음": 판정이 발판 높이 근처였고
        // 보이는 톱날은 1.73m 위에 붙어 판정 중심을 축으로 원을 그리며 돌았다 → 판정을 점프 높이로 올리고 톱날은 제자리에서 돈다)
        const float SawAboveDeck = 2.0f;
        // 톱 오가는 빠르기 (2026-12-11 사용자: 0.8 → 1.0, 왕복 7.9초 → 6.3초)
        const float SawSpeed = 1.0f;
        static readonly Vector3 Late = new Vector3(0, 0, 64);

        // 그네 발판 윗면 높이 (충돌 상자 기준, 가만히 있을 때)
        static float DeckTop(IronSwing s)
        {
            float top = float.MinValue;
            foreach (var col in s.GetComponentsInChildren<Collider>(true)) if (!col.isTrigger) top = Mathf.Max(top, col.bounds.max.y);
            return top > float.MinValue ? top : s.transform.position.y;
        }
        /// <summary>2026-12-09 Z6 확장: 6번 그네 뒤(z 279.5)부터 Z6 출구·Z7·Z8 전체가 이만큼 옮겨졌다 (그네 3개 × 4.8m, 높이 3 × 0.45m)</summary>
        public static readonly Vector3 Z6Shift = new Vector3(0f, 1.35f, 14.4f);
        public const float Z6Cut = 279.5f;

        public static string SetupZ6()
        {
            var log = new StringBuilder("Z6 철 그네 연결\n");
            var root = Find("Z6_Playable_ChainChasm");
            var go = root.gameObject;
            var chasm = Ensure<ChainChasm>(go);
            EnsureNetworkRoot(go, log);
            Ensure<VaroGO.Net.NetChainChasmState>(go);

            var swings = new List<Object>();
            for (int i = 0; i < SwingValues.Length; i++)
            {
                var t = Find("Z6_Playable_ChainChasm/IronSwing_" + (i + 1));
                var s = Ensure<IronSwing>(t.gameObject);
                var so = new SerializedObject(s);
                var v = SwingValues[i];
                so.FindProperty("amplitude").floatValue = v.amp;
                so.FindProperty("period").floatValue = v.period;
                so.FindProperty("phase").floatValue = v.phase;
                SetArray(so, "chains", new Object[] { Find("Z6_Playable_ChainChasm/Central_Wire_IronSwing_" + (i + 1)) });
                so.FindProperty("carryRiders").boolValue = false; // 사용자 결정 2026-12-09: 발판이 사람을 싣고 가지 않는다
                so.FindProperty("riderForce").enumValueIndex = (int)IronSwing.RiderForce.CarryMomentum; // 사용자 결정 2026-12-11: C
                so.FindProperty("carryFraction").floatValue = 0.5f;
                so.FindProperty("leaveFraction").floatValue = 1.0f;
                var anchors = so.FindProperty("anchorOffsets"); anchors.arraySize = 1; anchors.GetArrayElementAtIndex(0).vector3Value = v.anchor + Late - t.position;
                so.ApplyModifiedProperties();
                swings.Add(s);
            }

            int sawIndex = 0;
            // 톱날은 발판과 발판 사이 정확히 가운데에 둔다 (사용자 결정 2026-12-09: 발판이 커지며 톱날과 겹쳤음). 레일도 같이 옮긴다
            var rails = root.Cast<Transform>().Where(c => c.name == "Saw_Travel_Rail").ToList();
            foreach (Transform c in root)
            {
                if (!c.name.StartsWith("Moving_Saw_")) continue;
                if (sawIndex < SawAfterSwing.Length)
                {
                    int k = SawAfterSwing[sawIndex];
                    float midZ = (((IronSwing)swings[k - 1]).transform.position.z + ((IronSwing)swings[k]).transform.position.z) * 0.5f;
                    var rail = rails.OrderBy(r => Mathf.Abs(r.position.z - c.position.z)).FirstOrDefault();
                    if (rail != null) { Undo.RecordObject(rail, "Stage2 setup"); rail.position = new Vector3(rail.position.x, rail.position.y, midZ); rails.Remove(rail); }
                    float deckTop = (DeckTop((IronSwing)swings[k - 1]) + DeckTop((IronSwing)swings[k])) * 0.5f;
                    Undo.RecordObject(c, "Stage2 setup");
                    c.position = new Vector3(c.position.x, deckTop + SawAboveDeck, midZ);
                }
                // 보이는 톱날(FW_Look 아래)은 판정 중심에 둔다. 어긋나 있으면 도는 축에서 벗어나 원을 그린다
                var look = c.Find("FW_Look");
                if (look != null)
                    foreach (Transform v in look)
                        if (v.localPosition != Vector3.zero) { Undo.RecordObject(v, "Stage2 setup"); v.localPosition = Vector3.zero; }
                var saw = Ensure<RailSaw>(c.gameObject);
                var so = new SerializedObject(saw);
                so.FindProperty("phase").floatValue = sawIndex < SawPhase.Length ? SawPhase[sawIndex] : sawIndex * 2f;
                so.FindProperty("speed").floatValue = SawSpeed;
                so.ApplyModifiedProperties();
                sawIndex++;
            }

            for (int i = 0; i < ArcValues.Length; i++)
            {
                var t = Find("Z6_Playable_ChainChasm/Crossing_Lava_Fireballs/Lava_Arc_" + (i + 1));
                var arc = Ensure<LavaArc>(t.gameObject);
                var so = new SerializedObject(arc);
                var v = ArcValues[i];
                Set(so, "projectile", t.Find("Fireball"));
                so.FindProperty("left").vector3Value = t.InverseTransformPoint(v.left + Late);
                so.FindProperty("right").vector3Value = t.InverseTransformPoint(v.right + Late);
                so.FindProperty("period").floatValue = v.period;
                so.FindProperty("phase").floatValue = v.phase;
                so.FindProperty("arcHeight").floatValue = v.arc;
                so.ApplyModifiedProperties();
            }

            var bats = new List<Object>();
            for (int i = 0; i < BatValues.Length; i++)
            {
                var v = BatValues[i];
                var t = Find("Z6_Playable_ChainChasm/" + v.name);
                // 모델을 Visual 묶음 아래로 (날지 않을 때 묶음을 끈다)
                var visual = t.Find("Visual");
                if (visual == null)
                {
                    var vg = new GameObject("Visual");
                    Undo.RegisterCreatedObjectUndo(vg, "Stage2 setup");
                    vg.transform.SetParent(t, false);
                    foreach (var k in t.Cast<Transform>().Where(k => k != vg.transform).ToList()) Undo.SetTransformParent(k, vg.transform, "Stage2 setup");
                    visual = vg.transform;
                }
                if (v.type != MagicType.Common)
                {
                    var mv = Ensure<MagicVisibility>(visual.gameObject);
                    var mso = new SerializedObject(mv);
                    mso.FindProperty("type").enumValueIndex = (int)v.type;
                    mso.ApplyModifiedProperties();
                }
                var bat = Ensure<CarrierBat>(t.gameObject);
                var so = new SerializedObject(bat);
                Set(so, "course", chasm);
                so.FindProperty("index").intValue = i;
                Set(so, "visual", visual.gameObject);
                Set(so, "leftWing", visual.Find("Left_Wing"));
                Set(so, "rightWing", visual.Find("Right_Wing"));
                so.FindProperty("period").floatValue = v.period;
                so.FindProperty("phase").floatValue = v.phase;
                so.ApplyModifiedProperties();
                bats.Add(bat);
            }

            var cso = new SerializedObject(chasm);
            SetArray(cso, "swings", swings);
            SetArray(cso, "bats", bats);
            // 그네 구간만 (입구 발판 끝 z 250, 출구 발판 시작 z 280 사이). 시제품 185~220(+64)은 출입 발판 위 사람까지 노려서
            // 동료를 기다리는 사람이 계속 잡혔다 → 사용자 결정 2026-12-02
            // 2026-12-09 Z6 확장: 그네 9개 → 출구 발판 시작 z 294.4
            cso.FindProperty("courseZ").vector2Value = new Vector2(250.5f, Z6Cut + Z6Shift.z);
            cso.ApplyModifiedProperties();
            log.AppendLine($"  그네 {swings.Count}, 톱 {sawIndex}, 용암탄 {ArcValues.Length}, 박쥐 {bats.Count}");
            EditorSceneManager.MarkSceneDirty(go.scene);
            return log.ToString();
        }

        // ---- Z7 교차 롤러 ----
        // 사다리꼴 오르막 (TrapezoidAscent.asset, z +64): 시제품 z 234 → 294에서 폭 반 12 → 4.25, 바닥 높이 9 → 21
        static float TrapHalfWidth(float designZ) => 12f - (designZ - 234f) * (12f - 4.25f) / 60f;
        static float TrapTop(float designZ) => 9f + (designZ - 234f) * 12f / 60f;

        public static string SetupZ7()
        {
            var log = new StringBuilder("Z7 교차 롤러 연결\n");
            var z7 = Find("Z7_Narrowing_Roller_Ascent");
            var courseT = Find("Z7_Narrowing_Roller_Ascent/Z7_Continuous_Debris");
            var course = Ensure<DebrisCourse>(courseT.gameObject);

            // 물건은 NetworkObject 안에 NetworkObject가 들어가지 않게 따로 묶는다
            var poolGroup = z7.Find("Z7_Debris_Pool");
            if (poolGroup == null)
            {
                var g = new GameObject("Z7_Debris_Pool");
                Undo.RegisterCreatedObjectUndo(g, "Stage2 setup");
                g.transform.SetParent(z7, false);
                poolGroup = g.transform;
            }
            foreach (var t in courseT.Cast<Transform>().Where(t => t.name.Contains("_Pool_")).ToList())
                Undo.SetTransformParent(t, poolGroup, "Stage2 setup");
            var items = poolGroup.Cast<Transform>().OrderBy(t => int.Parse(t.name.Substring(t.name.LastIndexOf('_') + 1))).ToList();
            var rolling = Load<PhysicsMaterial>("Assets/04_Resources/Map/Stage2/Z7/Debris_Rolling.physicMaterial");
            var bouncy = Load<PhysicsMaterial>("Assets/04_Resources/Map/Stage2/Z7/Debris_Bouncy.physicMaterial");
            var pool = new List<Object>();
            for (int i = 0; i < items.Count; i++)
            {
                var t = items[i];
                var go = t.gameObject;
                Undo.RecordObject(go, "Stage2 setup");
                go.SetActive(true); // 씬 NetworkObject는 켜 둔다. 안 쓸 때는 겉모습·충돌만 끈다
                EnsureNetworkRoot(go, new StringBuilder());
                var nt = Ensure<NetworkTransform>(go);
                Undo.RecordObject(nt, "Stage2 setup");
                nt.ConfigFlags |= NetworkTransform.NetworkTransformFlags.DisableSharedModeInterpolation;
                var rb = go.GetComponent<Rigidbody>();
                Undo.RecordObject(rb, "Stage2 setup");
                rb.isKinematic = true;
                foreach (var c in go.GetComponents<Collider>()) { Undo.RecordObject(c, "Stage2 setup"); c.enabled = false; }
                var visual = t.Find("Visual");
                if (visual == null) throw new System.Exception("Visual 없음: " + t.name);
                Undo.RecordObject(visual.gameObject, "Stage2 setup");
                visual.gameObject.SetActive(false);
                // 모든 롤러가 두 사람 모두에게 보인다 (사용자 결정 2026-12-09: 레드·블루 전용 롤러 삭제)
                var mv = visual.GetComponent<MagicVisibility>();
                if (mv != null) Undo.DestroyObjectImmediate(mv);
                var d = Ensure<RollingDebris>(go);
                var dso = new SerializedObject(d);
                Set(dso, "visual", visual.gameObject);
                Set(dso, "rollingMaterial", rolling);
                Set(dso, "bouncyMaterial", bouncy);
                dso.ApplyModifiedProperties();
                pool.Add(d);
            }

            EnsureNetworkRoot(courseT.gameObject, log);
            Ensure<VaroGO.Net.NetDebrisCourseState>(courseT.gameObject);
            var cso = new SerializedObject(course);
            SetArray(cso, "pool", pool);
            Set(cso, "warning", courseT.Find("Spawn_Warning"));
            cso.ApplyModifiedProperties();
            var warn = courseT.Find("Spawn_Warning").gameObject;
            Undo.RecordObject(warn, "Stage2 setup");
            warn.SetActive(false);
            log.AppendLine($"  물건 {pool.Count} (모두 공통)");

            log.Append(BuildRefuges(z7));
            EditorSceneManager.MarkSceneDirty(z7.gameObject.scene);
            return log.ToString();
        }

        // 대피 홈: 옛 배치(시제품 z 239~289, 10m 간격, 양쪽 6개)를 사다리꼴 가장자리에 맞춘다 (사용자 결정 2026-12-02)
        // 발판 3×1.2×4 (윗면 = 그 자리 오르막 높이), 뒷벽 0.8×4×5. 옛 뒷벽 장식(Masonry_Refuge_Back)도 같은 만큼 옮긴다
        static string BuildRefuges(Transform z7)
        {
            var log = new StringBuilder();
            var mat = Load<Material>("Assets/04_Resources/Map/Stage2/Z7/WeatheredStone.mat");
            var group = z7.Find("Z7_Refuges");
            if (group != null) Undo.DestroyObjectImmediate(group.gameObject);
            var g = new GameObject("Z7_Refuges");
            Undo.RegisterCreatedObjectUndo(g, "Stage2 setup");
            g.transform.SetParent(z7, false);
            group = g.transform;

            var decor = Find("Dungeon_Spatial_Pass/Wall_Masonry").Cast<Transform>().Where(t => t.name == "Masonry_Refuge_Back").ToList();
            int moved = 0;
            var gapsZ = new List<float>();
            for (int k = 0; k < 6; k++)
            {
                float zd = 239f + 10f * k, zg = zd + 64f + Z6Shift.z;
                float hw = TrapHalfWidth(zd), top = TrapTop(zd) + Z6Shift.y;
                gapsZ.Add(zg);
                for (int side = -1; side <= 1; side += 2)
                {
                    string tag = (side < 0 ? "L" : "R") + (k + 1);
                    // 난간 틈 뒤의 움푹한 공간: 발판(윗면 = 그 자리 오르막 높이) + 뒷벽 + 양옆 벽
                    Box("Refuge_" + tag, group, new Vector3(side * (hw + 1.2f), top - 0.6f, zg), new Vector3(3f, 1.2f, 4f), mat);
                    float backX = side * (hw + 3.1f);
                    Box("Refuge_Back_" + tag, group, new Vector3(backX, top + 2f, zg), new Vector3(0.8f, 4f, 5f), mat);
                    for (int s2 = -1; s2 <= 1; s2 += 2)
                        Box("Refuge_Side_" + tag + (s2 < 0 ? "a" : "b"), group, new Vector3(side * (hw + 1.5f), top + 1.2f, zg + s2 * 2.2f), new Vector3(2.4f, 2.4f, 0.4f), mat);
                    // 같은 자리 옛 뒷벽 장식 → 새 뒷벽 자리로 x만 옮김 (현재 위치 기준이라 다시 실행해도 같다)
                    foreach (var dGroup in decor)
                    {
                        var stones = dGroup.Cast<Transform>().ToList();
                        if (stones.Count == 0) continue;
                        var c = stones.Aggregate(Vector3.zero, (a, s) => a + s.position) / stones.Count;
                        if (Mathf.Abs(c.z - zg) > 1.5f || Mathf.Sign(c.x) != side) continue;
                        float dx = backX - c.x;
                        foreach (var s in stones) { Undo.RecordObject(s, "Stage2 setup"); s.position += new Vector3(dx, 0f, 0f); }
                        moved++;
                    }
                }
            }
            log.AppendLine($"  대피 홈 12 (발판+뒷벽+양옆 벽), 옛 뒷벽 장식 {moved}/12 옮김");
            log.Append(SplitBoundaries(gapsZ, 4f));
            return log.ToString();
        }

        // 기획자 사다리꼴 양쪽 난간(Trapezoid_Left/Right_Boundary)을 대피 홈 자리마다 gap(m)씩 끊는다.
        // 원래 난간은 꺼 두고(지우지 않음), 조각을 같은 부모 아래 Boundary_Segments에 만든다
        static string SplitBoundaries(List<float> gapZ, float gap)
        {
            var trap = Find("Z7_Narrowing_Roller_Ascent/Trapezoid_Ascent");
            var old = trap.Find("Boundary_Segments");
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var segRoot = new GameObject("Boundary_Segments");
            Undo.RegisterCreatedObjectUndo(segRoot, "Stage2 setup");
            segRoot.transform.SetParent(trap, false);
            int count = 0;
            foreach (var n in new[] { "Trapezoid_Left_Boundary", "Trapezoid_Right_Boundary" })
            {
                var b = trap.Find(n);
                float len = b.lossyScale.z;
                Vector3 axis = b.forward; // 길이 방향 (경사·안쪽으로 기움 포함)
                Vector3 start = b.position - axis * (len * 0.5f);
                // 틈 위치: 각 대피 홈 z에서 난간 축 위의 길이 좌표
                var cuts = gapZ.Select(z => (z - start.z) / Mathf.Max(0.0001f, axis.z)).OrderBy(t => t).ToList();
                float from = 0f;
                var pieces = new List<(float a, float b)>();
                foreach (var t in cuts) { pieces.Add((from, t - gap * 0.5f)); from = t + gap * 0.5f; }
                pieces.Add((from, len));
                int i = 0;
                foreach (var (a, e) in pieces)
                {
                    if (e - a < 0.2f) continue;
                    var go = Object.Instantiate(b.gameObject, segRoot.transform);
                    Undo.RegisterCreatedObjectUndo(go, "Stage2 setup");
                    go.name = n + "_Seg" + (++i);
                    go.transform.SetPositionAndRotation(start + axis * ((a + e) * 0.5f), b.rotation);
                    go.transform.localScale = new Vector3(b.lossyScale.x, b.lossyScale.y, e - a);
                    go.SetActive(true);
                    count++;
                }
                Undo.RecordObject(b.gameObject, "Stage2 setup");
                b.gameObject.SetActive(false);
            }
            return $"  사다리꼴 난간을 대피 홈 자리마다 {gap}m 끊음 → 조각 {count}개 (원래 난간은 꺼 둠)\n";
        }

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Undo.RegisterCreatedObjectUndo(go, "Stage2 setup");
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            return go;
        }

        // ---- Z8 마법의 돌 ----
        public static string SetupZ8()
        {
            var log = new StringBuilder("Z8 마법의 돌 연결\n");
            var z8 = Find("Z8_Reunion_CrystalHall");
            var goalT = z8.Find("Z8_Goal");
            GameObject goal;
            if (goalT == null)
            {
                var prefab = Load<GameObject>("Assets/02_Prefabs/Net/Level/Progress/Goal_Net.prefab");
                goal = (GameObject)PrefabUtility.InstantiatePrefab(prefab, z8);
                Undo.RegisterCreatedObjectUndo(goal, "Stage2 setup");
                goal.name = "Z8_Goal";
            }
            else goal = goalT.gameObject;
            // 2026-12-09: 큰 골 구역(12×3×12)은 끄고, 색 발판마다 자기 색만 인정하는 구역을 둔다 (레드 = JointArrival_A, 블루 = _B)
            goal.transform.position = new Vector3(0f, 21f, 382f) + Z6Shift;
            var box = goal.GetComponent<BoxCollider>();
            Undo.RecordObject(box, "Stage2 setup");
            box.size = new Vector3(12f, 3f, 12f);
            box.center = new Vector3(0f, 1.5f, 0f);
            box.enabled = false;
            void PadZone(string name, string marker, PlayerRole role)
            {
                var m = z8.Find(marker);
                if (m == null) throw new System.Exception("없음: " + marker);
                var t = Child(goal.transform, name);
                t.position = new Vector3(m.position.x, 21f + Z6Shift.y, m.position.z);
                t.rotation = Quaternion.identity;
                var pb = Ensure<BoxCollider>(t.gameObject);
                Undo.RecordObject(pb, "Stage2 setup");
                pb.isTrigger = true;
                pb.size = PadZoneSize;
                pb.center = new Vector3(0f, PadZoneSize.y * 0.5f, 0f);
                var zso = new SerializedObject(Ensure<GoalZone>(t.gameObject));
                Set(zso, "stateObject", goal);
                zso.FindProperty("requiredRole").intValue = (int)role;
                // 발판(1.5m) 가운데까지 와야 인정. 모서리만 밟고 끝나던 문제 (2026-12-09 온라인 테스트, 사용자 결정)
                zso.FindProperty("centerRadius").floatValue = PadZoneCenterRadius;
                zso.ApplyModifiedProperties();
                log.AppendLine($"  {name} {t.position} {PadZoneSize} ({role})");
            }
            PadZone(PadZoneRed, "JointArrival_A", PlayerRole.A_Red);
            PadZone(PadZoneBlue, "JointArrival_B", PlayerRole.B_Blue);
            var clear = goal.GetComponent<ClearUI>();
            Undo.RecordObject(clear, "Stage2 setup");
            clear.enabled = false; // 마법의 돌 연출이 끝나면 켠다

            var fin = Ensure<MagicStoneFinale>(z8.gameObject);
            var so = new SerializedObject(fin);
            Set(so, "goalObject", goal);
            Set(so, "stone", Find("Z8_Reunion_CrystalHall/Magic_Stone_Proxy"));
            Set(so, "stoneLight", Find("Dungeon_Spatial_Pass/Z8_Crystal_Sanctum/Local_Light").GetComponent<Light>());
            Set(so, "clearUI", clear);
            var stonesT = z8.Find(StonesName);
            Set(so, "stones", stonesT != null ? stonesT.GetComponent<SanctumStones>() : null);
            so.ApplyModifiedProperties();
            foreach (var nested in z8.GetComponentsInChildren<NetworkObject>(true))
                if (nested.gameObject != goal && nested.name != GateName) throw new System.Exception("예상 밖 NetworkObject: " + nested.name);
            log.AppendLine("  큰 골 구역 끔, 마법의 돌·빛·CLEAR 연결, 선돌 " + (stonesT != null ? "연결" : "없음(Z8 선돌 만들기 먼저)"));
            EditorSceneManager.MarkSceneDirty(z8.gameObject.scene);
            return log.ToString();
        }

        // ---- Z8 둘레 선돌 (2026-12-09) ----
        // 홀 벽 기둥 자리(22.5° 간격) 가운데 좌우 45°·90°·135° 여섯 곳에 선돌을 세운다. 기둥은 모두 뺀다(사용자 결정).
        // 켜지는 순서: 입구 쪽(남)에서 안쪽(북)으로, 왼쪽·오른쪽 번갈아. 클리어 전에는 SanctumStones가 꺼 둔다.
        const string StonesName = "Z8_SanctumStones";
        const string SanctumBeamMat = "Assets/04_Resources/Map/Stage2/Materials/M_SanctumBeam.mat";   // VAROGO/Beam
        const string SanctumFlareMat = "Assets/04_Resources/Map/Stage2/Materials/M_SanctumFlare.mat"; // VAROGO/Beam, _Radial 1
        const string PadZoneRed = "PadZone_Red", PadZoneBlue = "PadZone_Blue";
        static readonly Vector3 PadZoneSize = new Vector3(1.5f, 2f, 1.5f);
        const float PadZoneCenterRadius = 0.45f;
        const string StoneDir = "Assets/04_Resources/Map/TriForge Assets/Fantasy Worlds - Forest/Prefabs/Doodads/";
        // (북쪽 기준 각도, 프리팹 번호) — 입구 쪽은 작은 돌, 마법의 돌 뒤쪽은 큰 돌
        static readonly (float angle, int prefab)[] StoneSpots = { (-135f, 2), (135f, 4), (-90f, 5), (90f, 6), (-45f, 1), (45f, 3) };
        const float StoneScale = 1.25f;
        const float StoneBackRadius = 13.3f; // 돌 뒷면이 닿는 반지름 (벽 안쪽 면 13.5 바로 앞)
        const float StoneLightRange = 7f, StoneLightIntensity = 4f; // 프리팹 값(범위 2, 세기 0.35)은 홀에서 거의 안 보인다

        [MenuItem("VaroGO/Stage2/Z8 선돌 만들기")]
        static void SetupZ8StonesMenu() { Debug.Log(SetupZ8Stones()); Debug.Log(SetupZ8()); }

        public static string SetupZ8Stones()
        {
            var log = new StringBuilder("Z8 선돌\n");
            var z8 = Find("Z8_Reunion_CrystalHall");
            var floor = z8.Find("Safe_Round_Floor");
            var gem = z8.Find("Magic_Stone_Proxy");
            var center = floor.position;
            float top = floor.GetComponent<Renderer>().bounds.max.y;

            // 기둥 빼기: 겉모습(HallPillar)은 지우고 원래 도형(Pillar)은 오브젝트째 끈다
            int pillars = 0;
            foreach (var t in GameObject.Find(Root).GetComponentsInChildren<Transform>(true).Where(t => t.name == "HallPillar").ToList())
            { Undo.DestroyObjectImmediate(t.gameObject); pillars++; }
            foreach (var t in z8.Cast<Transform>().Where(t => t.name == "Pillar"))
                if (t.gameObject.activeSelf) { Undo.RecordObject(t.gameObject, "Stage2 setup"); t.gameObject.SetActive(false); }
            log.AppendLine("  기둥 겉모습 삭제 " + pillars);

            var old = z8.Find(StonesName);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var group = Child(z8, StonesName);
            group.position = new Vector3(center.x, top, center.z);
            var list = new List<Object>();
            for (int i = 0; i < StoneSpots.Length; i++)
            {
                var (angle, n) = StoneSpots[i];
                float a = angle * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                var go = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(StoneDir + "P_fwOF_Standing_Stone_0" + n + ".prefab"), group);
                Undo.RegisterCreatedObjectUndo(go, "Stage2 setup");
                go.name = "SanctumStone_" + (i + 1);
                go.transform.localScale = Vector3.one * StoneScale;
                var pos = new Vector3(center.x, top, center.z) + dir * (StoneBackRadius - 1.5f);
                // 문양 면(+z)이 마법의 돌을 보게
                var look = gem.position - pos; look.y = 0f;
                go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look.normalized, Vector3.up));
                // 뒷면을 벽 바로 앞에, 밑면을 바닥에 맞춘다
                var rs = go.GetComponentsInChildren<MeshRenderer>(true);
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                // 뒷면 = 메시 상자 모서리 가운데 홀 중심에서 가장 먼 곳 (돌이 돌아가 있어 월드 상자로 재면 대각선 자리에서 크게 나온다)
                float far = 0f;
                var mf = go.GetComponentInChildren<MeshFilter>(true);
                var mb = mf.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = mf.transform.TransformPoint(mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1)));
                    far = Mathf.Max(far, Vector3.Dot(new Vector3(corner.x - center.x, 0f, corner.z - center.z), dir));
                }
                go.transform.position += dir * (StoneBackRadius - far) + Vector3.up * (top - b.min.y - 0.05f);
                foreach (var l in go.GetComponentsInChildren<Light>(true))
                {
                    l.range = StoneLightRange; l.intensity = StoneLightIntensity; l.shadows = LightShadows.None;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(l);
                }
                list.Add(go.transform);
                log.AppendLine($"  {go.name} (0{n}) {angle:+0;-0}° {go.transform.position}");
            }
            var sso = new SerializedObject(Ensure<SanctumStones>(group.gameObject));
            SetArray(sso, "stones", list);
            Set(sso, "target", gem);
            // 2026-12-10 빛 연출: 재질 에셋을 직렬화로 연결 (Shader.Find로 만들면 빌드에서 셰이더가 빠진다)
            Set(sso, "beamMaterial", AssetDatabase.LoadAssetAtPath<Material>(SanctumBeamMat));
            Set(sso, "flareMaterial", AssetDatabase.LoadAssetAtPath<Material>(SanctumFlareMat));
            sso.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(z8.gameObject.scene);
            return log.ToString();
        }

        // ---- Z7→Z8 문 (2026-12-09) ----
        // 문틀(Z8_Entry_L/R/Lintel) 안쪽: 폭 5.0, 높이 4.6, 바닥 y 21, z 366. 문틀 상자는 건드리지 않는다(Stage2Dresser가 겉모습을 입히는 대상).
        // 닫힘 → 둘 다 꼭대기 → 돌판이 바닥으로 내려감 → 둘 다 Z8 안 → 다시 올라와 닫힘. 구역은 문 기준 위치라 문을 옮기면 같이 간다.
        const string GateName = "Z8_Gate";
        const int GateZone = 801; // 리셋 장치가 쓰지 않는 번호
        static readonly Vector3 GatePos = new Vector3(0f, 21f, 366f) + Z6Shift;
        static readonly Vector3 GateSlabSize = new Vector3(5f, 4.6f, 0.5f);
        const string GateVisual = "Assets/04_Resources/Model/Z8_GateSlab/Z8_GateSlab_Visual.prefab";

        [MenuItem("VaroGO/Stage2/Z8 입구 문 만들기")]
        static void SetupZ8GateMenu() => Debug.Log(SetupZ8Gate());

        public static string SetupZ8Gate()
        {
            var log = new StringBuilder("Z7→Z8 문 연결\n");
            var z8 = Find("Z8_Reunion_CrystalHall");
            var root = Child(z8, GateName);
            root.position = GatePos;
            EnsureNetworkRoot(root.gameObject, log);

            GameObject State(string name)
            {
                var t = Child(root, name);
                var so = new SerializedObject(Ensure<LocalSwitchState>(t.gameObject));
                so.FindProperty("allowedRole").intValue = (int)PlayerRole.None;
                so.FindProperty("autoOffSeconds").floatValue = 0f;
                so.FindProperty("startOn").boolValue = false;
                so.FindProperty("zone").intValue = GateZone;
                so.ApplyModifiedProperties();
                Ensure<VaroGO.Net.NetSwitchState>(t.gameObject);
                return t.gameObject;
            }
            var opened = State("State_Opened");
            var sealedGo = State("State_Sealed");

            var logic = Child(root, "Logic");
            var gso = new SerializedObject(Ensure<SummitGate>(logic.gameObject));
            Set(gso, "openedObject", opened);
            Set(gso, "sealedObject", sealedGo);
            gso.ApplyModifiedProperties();

            // 돌판: 충돌은 여기, 겉모습은 자식 Visual (VARCO 모델로 바꿔도 충돌·움직임은 그대로)
            var slab = Child(root, "Gate_Slab");
            slab.localPosition = Vector3.zero;
            slab.gameObject.layer = Find("Z7_Narrowing_Roller_Ascent/Z8_Entry_Lintel").gameObject.layer;
            var box = Ensure<BoxCollider>(slab.gameObject);
            Undo.RecordObject(box, "Stage2 setup");
            box.size = GateSlabSize;
            box.center = new Vector3(0f, GateSlabSize.y * 0.5f, 0f);
            var dso = new SerializedObject(Ensure<Door>(slab.gameObject));
            Set(dso, "stateObject", logic.gameObject);
            dso.FindProperty("openOffset").vector3Value = new Vector3(0f, -(GateSlabSize.y + 0.05f), 0f);
            dso.FindProperty("moveTime").floatValue = 2f;
            dso.FindProperty("invert").boolValue = false;
            dso.ApplyModifiedProperties();

            // 겉모습: VARCO 돌문(바닥 기준점, 얇은 쪽이 z)을 돌판 크기에 맞춰 늘린다. 매번 다시 만든다
            var old = slab.Find("Visual");
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var visPrefab = Load<GameObject>(GateVisual);
            var vis = (GameObject)PrefabUtility.InstantiatePrefab(visPrefab, slab);
            Undo.RegisterCreatedObjectUndo(vis, "Stage2 setup");
            vis.name = "Visual";
            var rs = visPrefab.GetComponentsInChildren<Renderer>();
            var vb = rs[0].bounds; foreach (var r in rs) vb.Encapsulate(r.bounds);
            var vs = new Vector3(GateSlabSize.x / vb.size.x, GateSlabSize.y / vb.size.y, GateSlabSize.z / vb.size.z);
            vis.transform.localRotation = Quaternion.identity;
            vis.transform.localScale = vs;
            vis.transform.localPosition = -Vector3.Scale(new Vector3(vb.center.x, vb.min.y, vb.center.z), vs);
            log.AppendLine($"  겉모습 {GateVisual} 배율 {vs}");
            log.AppendLine($"  {GateName} {GatePos}, 돌판 {GateSlabSize}, 열림 {dso.FindProperty("openOffset").vector3Value}");
            EditorSceneManager.MarkSceneDirty(z8.gameObject.scene);
            return log.ToString();
        }

        static Transform Child(Transform parent, string name)
        {
            var t = parent.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Stage2 setup");
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        // 문 프리팹 2개만 (다른 프리팹을 건드리지 않는다)
        public static string MakeGatePrefabs() { var log = new StringBuilder("Z8 문 프리팹 만들기\n"); MakeGatePrefabs(log); return log.ToString(); }

        static void MakeGatePrefabs(StringBuilder log)
        {
            var gate = Find("Z8_Reunion_CrystalHall/" + GateName);
            Save(Clone(gate), NetLevel + "Switches/Set_SummitGate_Net.prefab", log);
            var gc = Clone(gate); StripNet(gc);
            Save(gc, ClientLevel + "Switches/Set_SummitGate.prefab", log);
        }

        // ---- 프리팹 (CLAUDE.md: 씬 오브젝트를 복제해 저장, 참조 깨짐 점검) ----
        const string ClientLevel = "Assets/02_Prefabs/Client/Level/";
        const string NetLevel = "Assets/02_Prefabs/Net/Level/";

        static GameObject Clone(Transform src)
        {
            var go = Object.Instantiate(src.gameObject);
            go.name = src.name;
            go.transform.SetPositionAndRotation(src.position, src.rotation);
            return go;
        }

        // 온라인 부품을 떼어 Client판으로 만든다
        static void StripNet(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<NetworkBehaviour>(true)) Object.DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<NetworkObject>(true)) Object.DestroyImmediate(c);
        }

        static string Save(GameObject go, string path, StringBuilder log)
        {
            go.name = System.IO.Path.GetFileNameWithoutExtension(path);
            PrefabUtility.SaveAsPrefabAsset(go, path, out bool ok);
            Object.DestroyImmediate(go);
            if (!ok) throw new System.Exception("저장 실패: " + path);
            log.AppendLine("  저장: " + path + "  " + CheckRefs(path));
            return path;
        }

        // 깨진 참조(missing)와 비어 있는 참조를 센다
        static string CheckRefs(string path)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            int missingScripts = 0, broken = 0;
            var empty = new List<string>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                foreach (var c in t.GetComponents<Component>())
                {
                    if (c == null || !(c is MonoBehaviour)) continue;
                    var so = new SerializedObject(c);
                    var it = so.GetIterator();
                    while (it.Next(true))
                    {
                        if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                        if (it.objectReferenceValue == null && it.objectReferenceInstanceIDValue != 0) broken++;
                        else if (it.objectReferenceValue == null && it.depth == 0 && it.name != "m_Script") empty.Add(c.GetType().Name + "." + it.name);
                    }
                }
            }
            return $"[스크립트 없음 {missingScripts}, 깨짐 {broken}, 비어 있음: {(empty.Count == 0 ? "없음" : string.Join(", ", empty.Distinct()))}]";
        }

        // Z5 미로 프리팹 2개만 (다른 구역 프리팹을 건드리지 않는다, 2026-12-06)
        public static string MakeZ5Prefabs() { var log = new StringBuilder("Z5 프리팹 만들기\n"); MakeZ5Prefabs(log); return log.ToString(); }

        static void MakeZ5Prefabs(StringBuilder log)
        {
            var maze = Find("Z5_Cooperative_Maze");
            // 벽·천장·문틀 겉모습(_Dress, 4단계 Stage2Dresser)은 맵 쪽이라 프리팹에 넣지 않는다 — 넣으면 FW01 조각 수백 개가 풀려 2천만 바이트가 넘는다
            GameObject CloneMaze() { var g = Clone(maze); foreach (var t in g.GetComponentsInChildren<Transform>(true).Where(t => t.name == "_Dress").ToList()) Object.DestroyImmediate(t.gameObject); return g; }
            Save(CloneMaze(), NetLevel + "Switches/Set_DoorMaze_4x4_Net.prefab", log);
            var mc = CloneMaze(); StripNet(mc);
            Save(mc, ClientLevel + "Switches/Set_DoorMaze_4x4.prefab", log);
        }

        public static string MakePrefabs() => MakePrefabs(true);

        // includeZ5 = false: Z5 미로 프리팹은 건드리지 않는다 (Z6 확장처럼 뒤쪽만 바뀐 경우)
        public static string MakePrefabs(bool includeZ5)
        {
            var log = new StringBuilder("프리팹 만들기\n");
            // Z5 미로
            if (includeZ5) MakeZ5Prefabs(log);

            // Z6 철 그네 구역 전체
            var chasm = Find("Z6_Playable_ChainChasm");
            Save(Clone(chasm), NetLevel + "Obstacles/Set_ChainChasm_Net.prefab", log);
            var cc = Clone(chasm); StripNet(cc);
            Save(cc, ClientLevel + "Obstacles/Set_ChainChasm.prefab", log);

            // 그네 하나 (발판 + 줄)
            var swing = Find("Z6_Playable_ChainChasm/IronSwing_1");
            var sr = new GameObject("IronSwing");
            sr.transform.position = swing.position;
            var sd = Clone(swing); sd.transform.SetParent(sr.transform, true);
            var sw = Clone(Find("Z6_Playable_ChainChasm/Central_Wire_IronSwing_1")); sw.transform.SetParent(sr.transform, true);
            var sso = new SerializedObject(sd.GetComponent<IronSwing>());
            SetArray(sso, "chains", new Object[] { sw.transform });
            // 사슬 고리 겉모습(4단계 Stage2LateDresser) — 있으면 같이 넣는다
            var links = chasm.Find("ChainLinks_Central_Wire_IronSwing_1");
            if (links != null) { var lk = Clone(links); lk.transform.SetParent(sr.transform, true); SetArray(sso, "chainVisuals", new Object[] { lk.transform }); }
            sso.ApplyModifiedPropertiesWithoutUndo();
            Save(sr, ClientLevel + "Obstacles/IronSwing.prefab", log);

            // 레일 톱 (톱 + 레일)
            var saw = Find("Z6_Playable_ChainChasm/Moving_Saw_1");
            var rr = new GameObject("RailSaw");
            rr.transform.position = saw.position;
            Clone(saw).transform.SetParent(rr.transform, true);
            var rail = chasm.Cast<Transform>().Where(t => t.name == "Saw_Travel_Rail").OrderBy(t => Vector3.Distance(t.position, saw.position)).First();
            Clone(rail).transform.SetParent(rr.transform, true);
            Save(rr, ClientLevel + "Obstacles/RailSaw.prefab", log);

            // 용암탄
            Save(Clone(Find("Z6_Playable_ChainChasm/Crossing_Lava_Fireballs/Lava_Arc_1")), ClientLevel + "Obstacles/LavaArc.prefab", log);

            // Z7 굴러오는 물건 (Client판만: 온라인은 물건마다 NetworkObject가 있어 한 프리팹에 담지 않는다)
            var dr = new GameObject("Set_DebrisCourse");
            var courseT = Find("Z7_Narrowing_Roller_Ascent/Z7_Continuous_Debris");
            dr.transform.position = courseT.position;
            var course = Clone(courseT); course.transform.SetParent(dr.transform, true);
            var pool = Clone(Find("Z7_Narrowing_Roller_Ascent/Z7_Debris_Pool")); pool.transform.SetParent(dr.transform, true);
            StripNet(dr);
            foreach (var nt in dr.GetComponentsInChildren<NetworkTransform>(true)) Object.DestroyImmediate(nt);
            var items = pool.transform.Cast<Transform>().OrderBy(t => int.Parse(t.name.Substring(t.name.LastIndexOf('_') + 1))).Select(t => (Object)t.GetComponent<RollingDebris>()).ToList();
            var dso = new SerializedObject(course.GetComponent<DebrisCourse>());
            SetArray(dso, "pool", items);
            dso.ApplyModifiedPropertiesWithoutUndo();
            Save(dr, ClientLevel + "Obstacles/Set_DebrisCourse.prefab", log);

            // Z7→Z8 문
            MakeGatePrefabs(log);

            // Z8 마법의 돌 골 (Goal / Goal_Net 프리팹 + 색 발판 구역 + 선돌 + 돌 + 빛 + 연출)
            MakeGoalPrefabs(log);
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        // 골 프리팹 2개만 (다른 프리팹을 건드리지 않는다)
        public static string MakeGoalPrefabs() { var log = new StringBuilder("Z8 골 프리팹 만들기\n"); MakeGoalPrefabs(log); AssetDatabase.SaveAssets(); return log.ToString(); }

        static void MakeGoalPrefabs(StringBuilder log)
        {
            log.Append(MakeGoal("Assets/02_Prefabs/Client/Level/Progress/Goal.prefab", ClientLevel + "Progress/Goal_MagicStone.prefab"));
            log.Append(MakeGoal("Assets/02_Prefabs/Net/Level/Progress/Goal_Net.prefab", NetLevel + "Progress/Goal_MagicStone_Net.prefab"));
        }

        static string MakeGoal(string basePath, string path)
        {
            var log = new StringBuilder();
            var goalScene = Find("Z8_Reunion_CrystalHall/Z8_Goal");
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(basePath));
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            inst.transform.position = goalScene.position;
            var box = inst.GetComponent<BoxCollider>(); var sbox = goalScene.GetComponent<BoxCollider>();
            box.size = sbox.size; box.center = sbox.center; box.enabled = sbox.enabled;
            // 색 발판 구역 (자기 색만 인정)
            foreach (var zn in new[] { PadZoneRed, PadZoneBlue })
            {
                var pz = Clone(goalScene.Find(zn)); pz.transform.SetParent(inst.transform, true);
                var pso = new SerializedObject(pz.GetComponent<GoalZone>());
                pso.FindProperty("stateObject").objectReferenceValue = inst;
                pso.ApplyModifiedPropertiesWithoutUndo();
            }
            var stone = Clone(Find("Z8_Reunion_CrystalHall/Magic_Stone_Proxy")); stone.transform.SetParent(inst.transform, true); stone.name = "Magic_Stone";
            stone.SetActive(true);
            var light = Clone(Find("Dungeon_Spatial_Pass/Z8_Crystal_Sanctum/Local_Light")); light.transform.SetParent(inst.transform, true); light.name = "Stone_Light";
            var clear = inst.GetComponent<ClearUI>(); clear.enabled = false;
            var fin = inst.AddComponent<MagicStoneFinale>();
            var src = new SerializedObject(Find("Z8_Reunion_CrystalHall").GetComponent<MagicStoneFinale>());
            var so = new SerializedObject(fin);
            foreach (var n in new[] { "riseHeight", "riseSeconds", "holdSeconds", "lightBoost", "idleSpin", "finaleSpin" })
                so.FindProperty(n).floatValue = src.FindProperty(n).floatValue;
            so.FindProperty("goalObject").objectReferenceValue = inst;
            so.FindProperty("stone").objectReferenceValue = stone.transform;
            so.FindProperty("stoneLight").objectReferenceValue = light.GetComponent<Light>();
            so.FindProperty("clearUI").objectReferenceValue = clear;
            // 둘레 선돌 6개
            var ring = Clone(Find("Z8_Reunion_CrystalHall/" + StonesName)); ring.transform.SetParent(inst.transform, true);
            var rso = new SerializedObject(ring.GetComponent<SanctumStones>());
            rso.FindProperty("target").objectReferenceValue = stone.transform;
            rso.ApplyModifiedPropertiesWithoutUndo();
            so.FindProperty("stones").objectReferenceValue = ring.GetComponent<SanctumStones>();
            so.ApplyModifiedPropertiesWithoutUndo();
            Save(inst, path, log);
            return log.ToString();
        }

        public static string SaveScene()
        {
            var s = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (s.path != ScenePath) throw new System.Exception("게임 씬이 아님: " + s.path);
            EditorSceneManager.SaveScene(s);
            return "저장: " + s.path;
        }
    }
}
#endif
