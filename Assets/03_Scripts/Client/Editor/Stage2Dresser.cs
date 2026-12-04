#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace VaroGO.Client.EditorTools
{
    // Stage2 회색 도형 위에 FW01 Ruins 겉모습을 씌운다 (구역 단위, 다시 실행 가능).
    // 규칙: 회색 도형의 충돌·이름·위치는 그대로 두고 MeshRenderer만 끈다. 겉모습은 Stage02_Rough_20261127/Stage2_Dress/<구역>/ 아래에 둔다(충돌 없음).
    // 기획자 장식 레이어(Dungeon_Spatial_Pass)는 바꾼 부분만 끈다. 횃불 점광원은 그대로 쓴다.
    // 사용: Stage2Dresser.Dress("Z0") → 확인 → Stage2Dresser.Capture(...)
    public static class Stage2Dresser
    {
        const string ScenePath = "Assets/01_Scenes/PlayScene_Stage2.unity";
        const string FW = "Assets/04_Resources/Map/TriForge Assets/Fantasy Worlds - Forest/Prefabs";
        const string RootName = "Stage02_Rough_20261127";
        const string DressName = "Stage2_Dress";

        // 모듈 (채택: 바닥·벽·기둥·출입구·천장·횃불)
        const string Floor = "P_FW01_Ruins_Int_Floor_4x4_01";
        const string WallTall = "P_FW01_Ruins_Int_Wall_B_4x6_01";
        const string WallShort = "P_FW01_Ruins_Int_Wall_B_4x4_01";
        const string WallPlain = "P_FW01_Ruins_Int_Wall_A_4x6_01"; // 구덩이 아래 등 잘 안 보이는 줄용 (삼각형 464)
        const string Pillar = "P_FW01_Ruins_Int_Pillar_A_2x6_01";
        const string PillarHalf = "P_FW01_Ruins_Int_Pillar_A_2x6_Half_01"; // 벽에 붙는 반쪽 기둥 (평평한 등 = 로컬 +z)
        const string Door = "P_FW01_Ruins_Int_Doorway_A_4x6_01";
        const string Ceiling = "P_FW01_Ruins_Int_Ceiling_B_6x6_Corridor_01"; // 6m 칸 → 4m 칸보다 개수가 절반 이하
        const string Torch = "P_FW01_StandingTorch_Lit_01";
        const string WallLow = "P_FW01_Ruins_Wall_Low_01"; // 난간·턱 같은 낮은 벽 (4x2x1)

        class Zone
        {
            public string name; public string[] roots; public Bounds area; public Bounds[] extra;
            // Z5~Z8 (2026-12-02): 기획자 재질 이름을 기존 분류(Stone/Walls/Trim)로 읽기, 건너뛸 이름, 붕괴 때 움직이는 도형(겉모습을 자식으로), 바닥 모듈, 낮은 벽 규칙 끄기
            public Dictionary<string, string> alias; public string[] skip; public string[] moving; public string floor = Floor; public bool noLowWall; public string ceiling = Ceiling; public string[] extraHidden;
            public bool In(Vector3 p) { if (area.Contains(p)) return true; if (extra != null) foreach (var b in extra) if (b.Contains(p)) return true; return false; }
            public string Canon(string m) => alias != null && alias.TryGetValue(m, out var c) ? c : m;
            public bool Skips(string n) => skip != null && skip.Any(s => n.StartsWith(s));
            public bool Moves(string n) => moving != null && moving.Any(s => n.StartsWith(s));
        }
        // Z5 미로 소품(같은 자리 FW01로 바꿈)·문·함정 천장 등은 구조 규칙에서 빼고 따로 처리한다
        static readonly string[] Z5Skip = { "Door_", "Start_Seal_", "Exit_Seal_", "Collapse_Wall", "Reinforced_Wall", "Ceiling_Falls_On_Trap", "Ceiling_Rib",
            "Archive_Shelf_", "Low_Research_Table_", "Relic_Plaque_", "Sealed_Chest_", "Exploration_Screen_", "Exploration_Table_", "Broken_Column", "Relic_Pedestal", "Relic", "Storage_Chest" };
        static readonly string[] Z6Skip = { "Lava_", "IronSwing_", "Central_Wire_", "Chain_", "Overhead_Anchor_Beam", "Moving_Saw_", "Saw_Travel_Rail", "Timed_Lava_Jet", "Eruption_Warning_Ring", "Bat_" };
        static readonly Zone[] Zones =
        {
            // 2026-12-04: Z1 유리 다리 줄 간격을 넓히며 Z0·관측 발판을 z −3.5 옮김 → 경계 14.6 → 11.1
            new Zone { name = "Z0", roots = new[] { "Z0_Entrance" }, area = MinMax(new Vector3(-11, -3, -8.5f), new Vector3(11, 12, 11.1f)) },
            new Zone { name = "Z1", roots = new[] { "Z1_GlassMemory_5x6" }, area = MinMax(new Vector3(-14, -10, 11.1f), new Vector3(14, 15, 60)) },
            new Zone { name = "Z3", roots = new[] { "Z3_Warehouse_Puzzle", "Z3_RequiredRoute", "Z3_Optional_StackAndRescue", "Z3_Z5_Link/Rest_Connector" }, area = MinMax(new Vector3(-86, 0, 70), new Vector3(-30.9f, 30, 135)), extra = new[] { MinMax(new Vector3(-31, 3, 108), new Vector3(10, 25, 127)) } },
            new Zone { name = "Z2", roots = new[] { "Z2_PartnerControlledPlatforms", "Z2_CooperativeCrossing/A_Red_Lane", "Z2_CooperativeCrossing/B_Blue_Lane" }, area = MinMax(new Vector3(-32, -10, 60.01f), new Vector3(19, 22, 102.6f)) },
            // Z5 미로: 벽(SquareRoom_ReinforcedWall)은 붕괴 때 내려앉으므로 겉모습을 벽의 자식으로 단다. 방 바닥은 6m 모듈(개수 절반 이하).
            new Zone { name = "Z5", roots = new[] { "Z3_Z5_Link/Split_Link", "Z3_Z5_Link/A_Approach", "Z3_Z5_Link/B_Approach", "Z5_Cooperative_Maze", "Z5_Cooperative_Maze/Room_*" }, area = MinMax(new Vector3(-31, 0, 128), new Vector3(67, 30, 233)),
                alias = new Dictionary<string, string> { { "Floor", "Stone" } }, skip = Z5Skip, moving = new[] { "SquareRoom_ReinforcedWall" }, floor = "P_FW01_Ruins_Int_Floor_6x6_01", noLowWall = true },
            new Zone { name = "Z6", roots = new[] { "Z6_Lava_IronSwings", "Z6_Playable_ChainChasm" }, area = MinMax(new Vector3(-16, -5, 233), new Vector3(16, 35, 297.5f)), skip = Z6Skip, extraHidden = new[] { "Overhead_Anchor_Beam", "Saw_Travel_Rail" } },
            new Zone { name = "Z7", roots = new[] { "Z7_Narrowing_Roller_Ascent", "Z7_Narrowing_Roller_Ascent/Z7_Refuges", "Z7_Narrowing_Roller_Ascent/Trapezoid_Ascent/Boundary_Segments", "Z7_Narrowing_Roller_Ascent/Z7_Corridor" }, area = MinMax(new Vector3(-16, -5, 297.5f), new Vector3(16, 40, 365.6f)),
                alias = new Dictionary<string, string> { { "WeatheredStone", "Stone" } }, extraHidden = new[] { "Stored_Rubble", "Trapezoid_Ascent" } },
            // Z8 수정 홀: 원형 홀이라 천장은 교차 궁륭(4m 그대로, 홀 높이 약 11m)
            new Zone { name = "Z8", roots = new[] { "Z8_Reunion_CrystalHall" }, area = MinMax(new Vector3(-16, 15, 365.6f), new Vector3(16, 45, 400)),
                ceiling = "P_FW01_Ruins_Int_Ceiling_A_6x6_01", extraHidden = new[] { "Pillar", "Dais" } },
        };

        static Bounds MinMax(Vector3 a, Vector3 b) { var x = new Bounds(); x.SetMinMax(a, b); return x; }

        static readonly Dictionary<string, GameObject> prefabCache = new Dictionary<string, GameObject>();
        static readonly Dictionary<string, Bounds> boundsCache = new Dictionary<string, Bounds>();
        static StringBuilder log;
        static readonly List<Vector3> doorCenters = new List<Vector3>();
        static List<Transform> zoneCeilings = new List<Transform>();

        internal static GameObject Prefab(string name)
        {
            if (prefabCache.TryGetValue(name, out var p) && p) return p;
            var guid = AssetDatabase.FindAssets(name + " t:Prefab", new[] { FW }).FirstOrDefault(g => Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(g)) == name);
            p = guid == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (p == null) throw new System.Exception("프리팹 없음: " + name);
            prefabCache[name] = p;
            return p;
        }

        // LOD0 기준 모양 크기 (프리팹 원점 기준)
        internal static Bounds LocalBounds(string name)
        {
            if (boundsCache.TryGetValue(name, out var b)) return b;
            var go = Prefab(name);
            IEnumerable<Renderer> rs = go.GetComponentsInChildren<Renderer>().Where(r => !(r is ParticleSystemRenderer));
            var lg = go.GetComponent<LODGroup>();
            if (lg != null && lg.lodCount > 0) rs = lg.GetLODs()[0].renderers.Where(r => r != null);
            bool first = true;
            foreach (var r in rs) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            boundsCache[name] = b;
            return b;
        }

        // 프리팹 모양(LOD0 경계)의 중심을 center에, 크기를 size에 맞춘다. keepY면 높이는 늘리지 않는다.
        internal static GameObject Fit(string prefab, Transform parent, Vector3 center, Quaternion rot, Vector3 size, bool keepY = false)
        {
            var b = LocalBounds(prefab);
            var scale = new Vector3(size.x / b.size.x, keepY ? 1 : size.y / b.size.y, size.z / b.size.z);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(Prefab(prefab), parent);
            go.transform.localScale = scale;
            go.transform.rotation = rot;
            go.transform.position = center - rot * Vector3.Scale(b.center, scale);
            // 프리팹 연결을 유지한다(씬 파일이 커지지 않게). 충돌은 지우지 않고 끈다 → 회색 도형 충돌만 쓴다.
            foreach (var col in go.GetComponentsInChildren<Collider>(true)) col.enabled = false;
            // Ruins 프리팹은 이미 전부 Static이라 따로 설정하지 않는다(설정하면 자식마다 덮어쓰기 기록이 생김)
            return go;
        }

        static bool IsCube(Transform t) { var mf = t.GetComponent<MeshFilter>(); return mf && mf.sharedMesh && mf.sharedMesh.name == "Cube"; }
        static string MatName(Transform t) { var r = t.GetComponent<MeshRenderer>(); return r && r.sharedMaterial ? r.sharedMaterial.name : ""; }

        // 기믹 스크립트가 붙은 것은 건드리지 않는다 (MeshFilter/MeshRenderer/Collider 말고 다른 컴포넌트가 있으면 기믹)
        static bool IsPlainBlock(Transform t)
        {
            foreach (var c in t.GetComponents<Component>())
                if (!(c is Transform || c is MeshFilter || c is MeshRenderer || c is Collider)) return false;
            return t.childCount == 0 || (t.childCount == 1 && t.GetChild(0).name == MoverDress);
        }

        internal static void Hide(Transform t) { var r = t.GetComponent<MeshRenderer>(); if (r && r.enabled) { Undo.RecordObject(r, "Dress"); r.enabled = false; } }

        public static string Dress(string zoneName)
        {
            if (Application.isPlaying) return "Play 중에는 안 됨";
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) return "PlayScene_Stage2를 열어야 함";
            var zone = Zones.FirstOrDefault(z => z.name == zoneName);
            if (zone == null) return "구역 없음";
            log = new StringBuilder();
            doorCenters.Clear();
            prefabCache.Clear(); boundsCache.Clear();

            var root = GameObject.Find(RootName).transform;
            Restore(zoneName, false);
            var dressRoot = root.Find(DressName) ?? NewChild(root, DressName);
            var parent = NewChild(dressRoot, zoneName);
            var ceilGroup = root.Find("Dungeon_Spatial_Pass/Ceilings_HideForTopView");
            zoneCeilings = ceilGroup == null ? new List<Transform>() : ceilGroup.Cast<Transform>().Where(c => zone.In(c.position)).ToList();

            curFloor = zone.floor;
            int floors = 0, walls = 0, pillars = 0, doors = 0;
            var doorGroups = new Dictionary<string, List<Transform>>();
            foreach (var zr in RootsOf(zone, root))
            {
                foreach (Transform t in Members(zr))
                {
                    if (!t.gameObject.activeInHierarchy || !IsCube(t) || !IsPlainBlock(t) || !t.GetComponent<Collider>()) continue;
                    if (zone.Skips(t.name)) continue;
                    string m = zone.Canon(MatName(t));
                    var size = t.lossyScale; var rot = t.rotation; var center = t.position;
                    string n = t.name;
                    string doorKey = DoorKey(n);
                    if (doorKey != null) { if (!doorGroups.TryGetValue(doorKey, out var l)) doorGroups[doorKey] = l = new List<Transform>(); l.Add(t); continue; }
                    bool thin = Mathf.Min(size.x, size.z) < 1.5f;
                    // 붕괴 때 움직이는 벽: 겉모습을 그 벽의 자식(_Dress)으로 달아 함께 움직이게 한다
                    if (zone.Moves(n) && (m == "Walls" || m == "Stone")) { DressWall(MoverHolder(t), t); Hide(t); walls++; continue; }
                    if (zone.noLowWall && m == "Walls" && thin) { DressWall(parent, t); Hide(t); walls++; continue; }
                    if ((m == "Stone" || m == "Walls") && size.y <= 2.5f && thin) { DressLowWall(parent, t); Hide(t); walls++; }
                    else if ((m == "Stone" || m == "Walls") && size.y <= 2.5f) { DressFloor(parent, t); Hide(t); floors++; }
                    else if (m == "Stone" && size.y > 2.5f && Mathf.Min(size.x, size.z) > 2.5f) { DressBlock(parent, t); Hide(t); walls++; } // 두꺼운 돌덩이(받침대)
                    else if (m == "Stone" && size.y > 2.5f && Mathf.Max(size.x, size.z) < 3f) { Fit(Pillar, parent, center, rot, size).name = "StonePillar_" + n; Hide(t); pillars++; } // 대기석 같은 돌기둥
                    else if (m == "Walls" || (m == "Stone" && size.y > 2.5f)) { DressWall(parent, t); Hide(t); walls++; }
                    else if (m == "Trim") { DressPillar(parent, t, zr); Hide(t); pillars++; }
                }
            }
            foreach (var kv in doorGroups)
            {
                var parts = kv.Value;
                var lintel = parts.FirstOrDefault(p => p.name.EndsWith("_Lintel")) ?? parts[0];
                // 기둥+상인방을 합친 상자에 문틀 하나를 맞춘다
                var rot = lintel.rotation; var inv = Quaternion.Inverse(rot);
                Vector3 mn = Vector3.one * 1e9f, mx = -Vector3.one * 1e9f;
                foreach (var p in parts)
                    foreach (var corner in Corners(p))
                    { var l = inv * corner; mn = Vector3.Min(mn, l); mx = Vector3.Max(mx, l); }
                var center = rot * ((mn + mx) * 0.5f); var size = mx - mn;
                Fit(Door, parent, center, rot, size).name = "Doorway_" + kv.Key;
                doorCenters.Add(center);
                foreach (var p in parts) Hide(p);
                doors++;
            }

            int torches = DressPass(zone, parent, root);
            DressDecorStones(zone, parent, root);
            torches += DressBrackets(zone, parent, root);
            int ceilings = DressCeilings(zone, parent, root);
            if (zoneName == "Z5") { doors += DressMazeDoors(root); ceilings += DressMazeCeilings(root); DressMazeProps(root, NewChild(parent, "Props")); log.AppendLine("미로 안 그림자 끔: " + MazeShadowsOff()); }
            if (zoneName == "Z6") DressZ6Extras(root, parent);
            if (zoneName == "Z7") DressZ7Extras(root, parent);
            if (zoneName == "Z8") DressZ8Extras(root, parent);

            curFloor = Floor;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Stage2CeilingView.Apply();
            return zoneName + ": 바닥 " + floors + ", 벽 " + walls + ", 기둥 " + pillars + ", 출입구 " + doors + ", 횃불 " + torches + ", 천장 " + ceilings + "\n" + log;
        }

        // 미로는 천장으로 덮여 햇빛 그림자가 안 보인다 → 안쪽 렌더러는 그림자를 드리우지 않게 해 그림자 지도 비용을 줄인다.
        // 천장과 바깥 둘레(1m 안쪽)는 바깥 앞마당에 그림자를 드리우므로 그대로 둔다. (5단계 평가, Z5 59.7fps)
        static readonly Bounds MazeInner = new Bounds(new Vector3(18f, 15f, 184f), new Vector3(94f, 40f, 94f)); // x -29~65, z 137~231
        [MenuItem("VaroGO/Stage2/Z5 미로 안 그림자 끄기")]
        public static int MazeShadowsOff()
        {
            int n = 0;
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off || !MazeInner.Contains(r.bounds.center)) continue;
                var bb = r.bounds;
                if (bb.min.x < MazeInner.min.x || bb.max.x > MazeInner.max.x || bb.min.z < MazeInner.min.z || bb.max.z > MazeInner.max.z) continue;
                bool ceiling = false;
                for (var t = r.transform; t; t = t.parent) if (t.name.Contains("Ceiling")) { ceiling = true; break; }
                if (ceiling) continue;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; n++;
            }
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return n;
        }

        // Z3→Z5 연결·앞마당 사이 빈 공간(갈라진 통로 사이 구멍, 착지 발판 양옆)을 바닥으로 메운다 (5단계 평가 1회차, 사용자 결정 2026-12-02).
        // 기존 블록(Rest_Connector·A/B_Approach·앞마당)과 겹치지 않는 사각형만 깐다. 바깥 가장자리는 낮은 돌담. 다시 실행하면 지우고 새로 만든다.
        [MenuItem("VaroGO/Stage2/앞마당 구멍 메우기")]
        public static string FillForecourt()
        {
            var root = GameObject.Find("Stage02_Rough_20261127")?.transform;
            var link = root?.Find("Z3_Z5_Link"); var src = link?.Find("Rest_Connector");
            if (link == null || src == null) return "Z3_Z5_Link/Rest_Connector 없음";
            var mat = src.GetComponent<MeshRenderer>().sharedMaterial;
            var old = link.Find("Fill_Plaza"); if (old) Undo.DestroyObjectImmediate(old.gameObject);
            var dressRoot = root.Find("Stage2_Dress/Z5"); var oldDress = dressRoot?.Find("FillPlaza"); if (oldDress) Undo.DestroyObjectImmediate(oldDress.gameObject);
            if (dressRoot == null) return "Stage2_Dress/Z5 없음";
            var holder = NewChild(link, "Fill_Plaza");
            var dress = NewChild(dressRoot, "FillPlaza");
            // (x0, x1, z0, z1): 바닥 윗면 y 6.0, 두께 1.2
            var floors = new[] {
                new Vector4(-30f, -11.5f, 121f, 131.9f), new Vector4(-11.5f, -9f, 121f, 124f),
                new Vector4(-30f, -9f, 110f, 114.9f), new Vector4(-6.5f, 6.5f, 126f, 131.9f),
                new Vector4(11.5f, 66f, 110f, 131.9f), new Vector4(9f, 11.5f, 110f, 124f) };
            // 낮은 돌담 (x0, x1, z0, z1), 높이 1.0
            var walls = new[] {
                new Vector4(-30f, -9f, 109.7f, 110.3f), new Vector4(9f, 66f, 109.7f, 110.3f), new Vector4(65.7f, 66.3f, 110f, 131.9f),
                new Vector4(-30f, -9f, 114.6f, 115.2f), new Vector4(-30f, -11.5f, 120.8f, 121.4f) };
            int n = 0;
            foreach (var r in floors) { var t = Block(holder, "Fill_Floor_" + n++, r, 5.4f, 1.2f, mat); DressFloor(dress, t); Hide(t); }
            n = 0;
            foreach (var r in walls) { var t = Block(holder, "Fill_Wall_" + n++, r, 6.5f, 1.0f, mat); DressLowWall(dress, t); Hide(t); }
            foreach (var mr in dress.GetComponentsInChildren<MeshRenderer>(true)) GameObjectUtility.SetStaticEditorFlags(mr.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return "바닥 " + floors.Length + ", 돌담 " + walls.Length;
        }

        // 맵 전체 천장 덮기 (2026-12-04 사용자 요청: 던전이라 하늘이 보이지 않게).
        // 천장이 없던 구역마다 어두운 천장 판(Ceilings_HideForTopView/Ceiling_Fill_*)을 벽 꼭대기 높이에 깔고, 6m 칸마다 FW01 천장 모듈로 꾸민다.
        // 이미 천장이 있는 칸(기존 천장·Z5 함정 천장)은 모듈을 건너뛴다. 천장이 벽보다 높은 곳은 채움 벽(Fill_Enclosure)으로 막는다.
        // 판·모듈은 그림자를 드리우지 않는다(밝기 유지·그림자 비용). 다시 실행하면 지우고 새로 만든다.
        // (이름, x0, x1, z0, z1, 천장 밑면 높이)
        static readonly (string name, float x0, float x1, float z0, float z1, float h)[] CeilingFills =
        {
            ("Z1_Rise", -6f, 6f, 51.5f, 60f, 9.5f),
            ("Z2_Main", -18.6f, 18.6f, 60f, 96f, 16f), // 2026-12-04: 13→16 (후반 발판 위 카메라가 천장 위로 빠지던 문제)
            ("Z2_North", -31f, 18.6f, 96f, 103.5f, 16f),
            ("Z3_South", -84f, -30.5f, 70f, 86f, 21.5f),
            ("Z3_West", -84f, -63.5f, 86f, 122f, 21.5f),
            ("Z3_North", -84f, -30.5f, 122f, 134f, 21.5f),
            ("Plaza", -31f, 67.3f, 103.5f, 132.5f, 17f),
            ("Z5_Over", -31f, 67.3f, 132.5f, 232.5f, 11.45f), // 함정 천장(11.04~11.39) 바로 위: 무너졌을 때 하늘이 보이지 않게
            ("Z6", -15f, 15f, 232.5f, 298f, 18.2f),
            ("Z7_298", -12.5f, 12.5f, 298f, 306f, 16f),
            ("Z7_306", -12.5f, 12.5f, 306f, 314f, 17.5f),
            ("Z7_314", -12.5f, 12.5f, 314f, 322f, 19.5f),
            ("Z7_322", -12.5f, 12.5f, 322f, 330f, 21f),
            ("Z7_330", -12.5f, 12.5f, 330f, 338f, 22.2f),
            ("Z7_338", -12.5f, 12.5f, 338f, 346f, 23.9f),
            ("Z7_346", -12.5f, 12.5f, 346f, 354f, 25.5f),
            ("Z7_354", -12.5f, 12.5f, 354f, 369.5f, 26.4f),
        };
        // 채움 벽 (이름, x0, x1, z0, z1, 아래, 위): 천장이 기존 벽보다 높은 곳·바깥으로 열린 곳
        static readonly (string name, float x0, float x1, float z0, float z1, float y0, float y1)[] EnclosureFills =
        {
            ("Z2_West_Top", -19.2f, -18f, 60f, 96f, 10f, 16.5f),
            ("Z2_East_Top", 18f, 19.2f, 60f, 96f, 10f, 16.5f),
            ("Z2_Sealed_Top", -17.6f, 17.6f, 101.9f, 103.4f, 15.8f, 17.2f),
            ("Z3Link_North_Top", -31f, -17.6f, 100.4f, 101.9f, 14.8f, 17.2f),
            ("Plaza_North", 17.6f, 67.3f, 102.9f, 104.1f, -2f, 17.2f),
            ("Plaza_East", 66.3f, 67.5f, 103.5f, 132.5f, -2f, 17.2f),
            ("Z5_Front_Top", -31f, 67.3f, 131.5f, 132.7f, 11f, 17.2f),
            // 2차 (2026-12-04): 옆으로 나갈 수 있던 곳 막기 (충돌 있음)
            ("Z0Z1_Header", -12.5f, 12.5f, 10f, 10.5f, 6f, 10.6f),     // Z0(폭 18) → Z1(폭 24) 넓어지는 자리 윗부분
            ("Z0Z1_West", -12.5f, -9f, 10f, 10.5f, -8f, 6f),          // 관측 발판 옆 모서리 → Z0 벽 바깥
            ("Z0Z1_East", 9f, 12.5f, 10f, 10.5f, -8f, 6f),
            ("Z1Rise_West", -4.2f, -3f, 52f, 60f, -2f, 9.6f),         // Z1 출구 경사로 양옆
            ("Z1Rise_East", 3f, 4.2f, 52f, 60f, -2f, 9.6f),
            ("Z2_South_West", -18.6f, -3f, 59f, 60f, -2f, 16.3f),     // Z2 시작 바닥 남쪽 가장자리
            ("Z2_South_East", 3f, 18.6f, 59f, 60f, -2f, 16.3f),
            ("Z2_South_Header", -3f, 3f, 58.7f, 59.9f, 9.5f, 16.3f),  // Z1 경사로 → Z2 입구 위 (Z2 천장을 16으로 올리며 생긴 틈)
            ("Z5Fore_West", -31.2f, -30f, 131.5f, 136.5f, 5.4f, 11.5f), // Z5 앞마당 양 끝
            ("Z5Fore_East", 66f, 67.5f, 131.5f, 136.5f, 5.4f, 11.5f),
            ("Z6_North_West", -14.2f, -3.3f, 292f, 293.2f, -2f, 18.2f), // Z6 출구 발판 → Z7 통로 바깥 비탈
            ("Z6_North_East", 3.3f, 14.2f, 292f, 293.2f, -2f, 18.2f),
            ("Z6_North_Top", -3.3f, 3.3f, 292f, 293.2f, 14.4f, 18.2f),
            ("Summit_West", -5.7f, -4.5f, 358f, 366f, 19.8f, 26.5f),   // Z7 꼭대기 양옆
            ("Summit_East", 4.5f, 5.7f, 358f, 366f, 19.8f, 26.5f),
            ("Z8Entry_West", -4.7f, -3.3f, 366f, 370f, 19.8f, 27.5f), // 꼭대기 → Z8 입구 통로 양옆
            ("Z8Entry_East", 3.3f, 4.7f, 366f, 370f, 19.8f, 27.5f),
            ("Z2Reunion_East", 17f, 18.6f, 96f, 103f, -5f, 16.2f),   // Z2 재회 발판 동쪽 끝 (Z2 벽이 z 96에서 끝남)
            ("Plaza_West", -31f, -30f, 110f, 131.6f, 4.8f, 13f),      // 광장 서쪽 끝 → Z3 위층 회랑 아래 빈 곳 (Z3 출구 문은 y 13.2 위라 그대로)
        };

        [MenuItem("VaroGO/Stage2/천장 채우기 (맵 전체 덮기)")]
        static void FillCeilingsMenu() => Debug.Log("[Stage2Dresser] " + FillCeilings());

        public static string FillCeilings()
        {
            if (Application.isPlaying) return "Play 중에는 안 됨";
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) return "PlayScene_Stage2를 열어야 함";
            var root = GameObject.Find(RootName).transform;
            var group = root.Find("Dungeon_Spatial_Pass/Ceilings_HideForTopView");
            var dressRoot = root.Find(DressName);
            if (group == null || dressRoot == null) return "천장 묶음 또는 Stage2_Dress 없음";
            log = new StringBuilder();
            prefabCache.Clear(); boundsCache.Clear();

            // 다시 실행: 지난번 것 지우기
            foreach (Transform c in group.Cast<Transform>().Where(c => c.name.StartsWith("Ceiling_Fill_")).ToList()) Undo.DestroyObjectImmediate(c.gameObject);
            var oldDress = dressRoot.Find("CeilingFill"); if (oldDress) Undo.DestroyObjectImmediate(oldDress.gameObject);
            var pass = root.Find("Dungeon_Spatial_Pass");
            var oldEnc = pass.Find("Fill_Enclosure"); if (oldEnc) Undo.DestroyObjectImmediate(oldEnc.gameObject);

            // 이미 있는 천장 (꺼진 Z5 함정 천장 포함)
            var existing = new List<Bounds>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!(t.name.StartsWith("Ceiling_Vault") || t.name.StartsWith("Ceiling_Ceiling") || t.name == "Ceiling_Falls_On_Trap")) continue;
                var s = t.lossyScale;
                if (t.GetComponent<MeshFilter>() != null) existing.Add(new Bounds(t.position, s));
                else foreach (var r in t.GetComponentsInChildren<Renderer>(true)) existing.Add(r.bounds);
            }
            bool Covered(Vector3 p) => existing.Any(b => p.x > b.min.x && p.x < b.max.x && p.z > b.min.z && p.z < b.max.z);

            var plateMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Stage2_Rough/Materials/Look_Mortar.mat");
            var wallMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Stage2_Rough/Materials/Walls.mat");
            var dress = NewChild(dressRoot, "CeilingFill");
            var cb = LocalBounds(Ceiling);
            int plates = 0, modules = 0, skipped = 0;
            foreach (var f in CeilingFills)
            {
                var plate = Block(group, "Ceiling_Fill_" + f.name, new Vector4(f.x0, f.x1, f.z0, f.z1), f.h + 0.5f, 1f, plateMat);
                Object.DestroyImmediate(plate.GetComponent<Collider>());
                var pr = plate.GetComponent<MeshRenderer>();
                pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                plates++;
                var g = NewChild(dress, "Ceiling_" + f.name);
                float w = f.x1 - f.x0, d = f.z1 - f.z0;
                int nx = Mathf.Max(1, Mathf.RoundToInt(w / 6f)), nz = Mathf.Max(1, Mathf.RoundToInt(d / 6f));
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < nz; j++)
                    {
                        var cpos = new Vector3(f.x0 + (i + 0.5f) * w / nx, f.h, f.z0 + (j + 0.5f) * d / nz);
                        if (Covered(cpos)) { skipped++; continue; }
                        var go = Fit(Ceiling, g, cpos - Vector3.up * (cb.size.y * 0.5f - 0.05f), Quaternion.identity, new Vector3(w / nx, cb.size.y, d / nz), true);
                        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        modules++;
                    }
            }

            // 채움 벽: 회색 도형(충돌 있음)을 만들고 FW01 벽으로 꾸민다
            zoneCeilings = new List<Transform>();
            var enc = NewChild(pass, "Fill_Enclosure");
            var encDress = NewChild(dress, "Enclosure");
            foreach (var e in EnclosureFills)
            {
                var t = Block(enc, "Fill_Wall_" + e.name, new Vector4(e.x0, e.x1, e.z0, e.z1), (e.y0 + e.y1) * 0.5f, e.y1 - e.y0, wallMat);
                DressWall(encDress, t);
                Hide(t);
                foreach (var r in encDress.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Stage2CeilingView.Apply();
            return $"천장 판 {plates}, 천장 모듈 {modules} (이미 덮인 칸 {skipped} 건너뜀), 채움 벽 {EnclosureFills.Length}\n" + log;
        }

        static Transform Block(Transform parent, string name, Vector4 r, float cy, float h, Material mat)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube); Undo.RegisterCreatedObjectUndo(g, "Fill");
            g.name = name; g.transform.SetParent(parent, true);
            g.transform.position = new Vector3((r.x + r.y) * 0.5f, cy, (r.z + r.w) * 0.5f);
            g.transform.localScale = new Vector3(r.y - r.x, h, r.w - r.z);
            g.GetComponent<MeshRenderer>().sharedMaterial = mat;
            g.isStatic = true;
            return g.transform;
        }

        static string curFloor = Floor;
        const string MoverDress = "_Dress";

        // 구역 루트 목록 ("부모/접두사*"는 그 이름으로 시작하는 자식들)
        static IEnumerable<Transform> RootsOf(Zone zone, Transform root)
        {
            foreach (var rn in zone.roots)
            {
                if (!rn.EndsWith("*")) { var t = root.Find(rn); if (t != null) yield return t; continue; }
                int slash = rn.LastIndexOf('/');
                var parent = root.Find(rn.Substring(0, slash)); if (parent == null) continue;
                string prefix = rn.Substring(slash + 1, rn.Length - slash - 2);
                foreach (Transform c in parent) if (c.name.StartsWith(prefix) && c.childCount > 0) yield return c;
            }
        }

        // 움직이는 도형 아래 겉모습 묶음: 부모의 늘림을 되돌려(1/크기) 월드 크기 1로 둔다 → Fit을 월드 기준으로 그대로 쓸 수 있다
        internal static Transform MoverHolder(Transform t)
        {
            var h = t.Find(MoverDress);
            if (h == null) { h = NewChild(t, MoverDress); }
            var s = t.lossyScale;
            h.localPosition = Vector3.zero; h.localRotation = Quaternion.identity;
            h.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);
            return h;
        }


        // ── Z6~Z8 구조 덧붙임 (2026-12-02) ─────────────────────────
        // 긴 축을 맞춰 상자(월드)에 넣는다: 프리팹의 가장 긴 축 → 대상의 가장 긴 축
        static GameObject FitAlong(string prefab, Transform parent, Transform target, float thickScale = 1f)
        {
            var b = LocalBounds(prefab);
            var s = target.lossyScale;
            int pa = b.size.x >= b.size.y && b.size.x >= b.size.z ? 0 : b.size.y >= b.size.z ? 1 : 2;
            int ta = s.x >= s.y && s.x >= s.z ? 0 : s.y >= s.z ? 1 : 2;
            var axes = new[] { Vector3.right, Vector3.up, Vector3.forward };
            var align = Quaternion.FromToRotation(axes[pa], axes[ta]);
            var rot = target.rotation * align;
            // 프리팹 로컬 기준 크기: 긴 축 = 대상 긴 축 길이, 나머지 = 대상의 나머지 두 축(두께 배율)
            var size = Vector3.zero; float thick = Mathf.Max(0.05f, (s.x + s.y + s.z - s[ta]) * 0.5f) * thickScale;
            for (int i = 0; i < 3; i++) size[i] = i == pa ? s[ta] : thick;
            return Fit(prefab, parent, target.position, rot, size);
        }

        static IEnumerable<Transform> Named(Transform under, string name) => under.GetComponentsInChildren<Transform>(true).Where(t => t.name == name);

        // Z6: 그네 앵커 들보·톱 레일 → FW01 감옥 들보(철). 충돌·위치는 그대로, 원래 막대는 겉모습만 끈다
        static void DressZ6Extras(Transform root, Transform parent)
        {
            var z6 = root.Find("Z6_Playable_ChainChasm");
            int n = 0;
            foreach (var t in Named(z6, "Overhead_Anchor_Beam").Concat(Named(z6, "Saw_Travel_Rail")).ToList())
            {
                if (!t.gameObject.activeInHierarchy) continue;
                FitAlong("P_FW01_Prison_Beam_01", parent, t, t.name == "Saw_Travel_Rail" ? 1.6f : 1.4f).name = "Beam_" + t.name;
                Hide(t); n++;
            }
            log.AppendLine("Z6 들보·레일 " + n);
        }

        // Z7: 사다리꼴 오르막 윗면에 FW01 바닥 타일을 비탈 따라 깐다(원래 오르막은 충돌만), 위쪽 잡동사니 → 바위·상자
        static void DressZ7Extras(Transform root, Transform parent)
        {
            var z7 = root.Find("Z7_Narrowing_Roller_Ascent");
            var ramp = z7.Find("Trapezoid_Ascent");
            var mf = ramp.GetComponent<MeshFilter>();
            var vs = mf.sharedMesh.vertices.Select(v => ramp.TransformPoint(v)).Distinct().ToList();
            float zMin = vs.Min(v => v.z), zMax = vs.Max(v => v.z);
            var low = vs.Where(v => Mathf.Abs(v.z - zMin) < 0.1f).OrderByDescending(v => v.y).Take(2).OrderBy(v => v.x).ToList();
            var high = vs.Where(v => Mathf.Abs(v.z - zMax) < 0.1f).OrderByDescending(v => v.y).Take(2).OrderBy(v => v.x).ToList();
            var g = NewChild(parent, "Ramp_Tiles");
            var midLow = (low[0] + low[1]) * 0.5f; var midHigh = (high[0] + high[1]) * 0.5f;
            var dir = (midHigh - midLow); float len = dir.magnitude; dir /= len;
            var rot = Quaternion.LookRotation(dir, Vector3.Cross(dir, Vector3.right)); // 앞 = 오르막 방향, 위 = 비탈면 법선
            var fb = LocalBounds(Floor);
            int rows = Mathf.Max(1, Mathf.RoundToInt(len / 4f));
            int tiles = 0;
            for (int r = 0; r < rows; r++)
            {
                float t = (r + 0.5f) / rows;
                float width = Mathf.Lerp(low[1].x - low[0].x, high[1].x - high[0].x, t);
                var c = Vector3.Lerp(midLow, midHigh, t);
                int cols = Mathf.Max(1, Mathf.RoundToInt(width / 4f));
                for (int k = 0; k < cols; k++)
                {
                    var pos = c + Vector3.right * (((k + 0.5f) / cols - 0.5f) * width) + (rot * Vector3.up) * (0.03f - fb.size.y * 0.5f);
                    Fit(Floor, g, pos, rot, new Vector3(width / cols, fb.size.y, len / rows * 1.01f), true);
                    tiles++;
                }
            }
            Hide(ramp); // 오르막은 충돌만 남긴다 (윗면이 타일과 겹쳐 깜빡임)
            // 기획자 비탈 바닥돌(장식)은 타일과 겹치므로 끈다 (Restore가 Flagstones_를 다시 켠다)
            var pass = root.Find("Dungeon_Spatial_Pass/Floor_Masonry");
            if (pass != null) foreach (Transform f in pass) if (f.name.StartsWith("Flagstones_Ascent_Ramp")) { Undo.RecordObject(f.gameObject, "Dress"); f.gameObject.SetActive(false); }
            int rubble = 0;
            foreach (var t in Named(z7, "Stored_Rubble").ToList())
            {
                var mr = t.GetComponent<MeshRenderer>(); if (mr == null || !mr.enabled) continue;
                bool rock = t.GetComponent<MeshFilter>().sharedMesh.name == "Sphere";
                var go = Fit(rock ? "P_fwOF_Rock_01" : "P_FW01_Crate_A_01", parent, t.position, t.rotation, t.lossyScale);
                go.name = "Rubble"; Hide(t); rubble++;
            }
            log.AppendLine("Z7 비탈 타일 " + tiles + " (" + rows + "줄), 잡동사니 " + rubble);
        }

        // Z8: 둥근 바닥에 6m 타일(홀 안쪽만), 벽 사이 원기둥 → FW01 기둥, 제단 받침 → 받침대
        static void DressZ8Extras(Transform root, Transform parent)
        {
            var z8 = root.Find("Z8_Reunion_CrystalHall");
            var floor = z8.Find("Safe_Round_Floor");
            var fb = LocalBounds("P_FW01_Ruins_Int_Floor_6x6_01");
            float radius = floor.lossyScale.x * 0.5f, top = floor.GetComponent<Renderer>().bounds.max.y;
            var g = NewChild(parent, "Hall_Floor");
            int n = Mathf.CeilToInt(radius * 2f / 6f), tiles = 0; float cell = radius * 2f / n;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    var c = new Vector3(floor.position.x - radius + (i + 0.5f) * cell, top + 0.06f - fb.size.y * 0.5f, floor.position.z - radius + (j + 0.5f) * cell);
                    // 칸 중심이 홀 안쪽(벽 반지름 안)인 것만. 둘레 남는 부분은 원래 돌바닥이 보인다
                    if (new Vector2(c.x - floor.position.x, c.z - floor.position.z).magnitude > radius - 1.5f) continue;
                    Fit("P_FW01_Ruins_Int_Floor_6x6_01", g, c, Quaternion.identity, new Vector3(cell, fb.size.y, cell), true); tiles++;
                }
            int pillars = 0;
            foreach (var t in z8.Cast<Transform>().Where(t => t.name == "Pillar").ToList())
            {
                var b = t.GetComponent<Renderer>().bounds;
                Fit("P_FW01_Ruins_Int_Pillar_C_1x6_01", parent, b.center, Quaternion.LookRotation(Flat(floor.position - t.position).normalized), new Vector3(b.size.x * 1.15f, b.size.y, b.size.z * 1.15f)).name = "HallPillar";
                Hide(t); pillars++;
            }
            var dais = z8.Find("Dais");
            if (dais != null) { var b = dais.GetComponent<Renderer>().bounds; Fit("P_fwOF_Pedestal_01", parent, b.center, Quaternion.identity, new Vector3(b.size.x, Mathf.Max(0.5f, b.size.y), b.size.z)).name = "Dais"; Hide(dais); }
            log.AppendLine("Z8 홀 바닥 " + tiles + ", 기둥 " + pillars);
        }

        // ── Z5 문 미로 ──────────────────────────────────────────────
        const string MazeDoorway = "P_FW01_Ruins_Int_Doorway_A_4x4_01"; // 통로 2.39×2.99m (프리팹 x 0.81~3.20) → 문 틈 2.0×3.2m에 맞춘다
        const float MazeDoorwayOpenW = 2.39f, MazeDoorwayOpenH = 2.99f;

        // 문 24개: 문 틈을 FW01 아치 문틀로 감싼다. 문 위 상인방 벽(붕괴 때 내려앉음)의 자식으로 달아 같이 움직인다.
        // 문 본체(Door_xx, 색 판)는 건드리지 않는다 — DoorMaze가 재질·보임·충돌을 바꾼다.
        static int DressMazeDoors(Transform root)
        {
            var maze = root.Find("Z5_Cooperative_Maze");
            var lintels = maze.Cast<Transform>().Where(t => t.name == "SquareRoom_ReinforcedWall").ToList();
            var b = LocalBounds(MazeDoorway);
            int n = 0;
            foreach (Transform d in maze)
            {
                if (!d.name.StartsWith("Door_")) continue;
                var s = d.lossyScale;
                bool thinX = s.x < s.z; // 문 판이 얇은 축 = 벽 두께 방향
                var rot = thinX ? Quaternion.Euler(0, 90, 0) : Quaternion.identity; // 문틀 평면(XY)을 문 판 평면에 맞춘다
                float bottom = d.position.y - s.y * 0.5f;
                float sx = 2.0f / MazeDoorwayOpenW, sy = 3.2f / MazeDoorwayOpenH;
                var size = new Vector3(b.size.x * sx, b.size.y * sy, 0.75f);
                var center = new Vector3(d.position.x, bottom + (b.center.y - b.min.y) * sy - 0.02f, d.position.z);
                var above = d.position + Vector3.up * 2.4f;
                var lintel = lintels.FirstOrDefault(l => l.GetComponent<Renderer>().bounds.Contains(above));
                var parent = lintel != null ? MoverHolder(lintel) : null;
                if (parent == null) { log.AppendLine("상인방 없음(문틀을 고정 위치에 둠): " + d.name); parent = root.Find(DressName + "/Z5"); }
                Fit(MazeDoorway, parent, center, rot, size).name = "Doorway_" + d.name;
                n++;
            }
            return n;
        }

        // 방 16개 천장(Ceiling_Falls_On_Trap): 편집 중엔 꺼져 있고 Play 때 켜지며, 함정 붕괴 때 떨어진다 → 겉모습을 자식으로 단다
        static int DressMazeCeilings(Transform root)
        {
            // 함정 천장 본체(벽 재질 24×24m 판)는 궁륭 위에서 미로 벽 너머로 보인다 → 렌더러만 끈다 (5단계 평가 1회차)
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == "Ceiling_Falls_On_Trap") Hide(t);
            int n = 0;
            // 교차 궁륭(6m 칸). 원래 4m 깊이라 방(벽 5m) 안으로 너무 내려와 2m로 얕게 눌러 쓴다 → 다리 끝이 바닥 위 3m
            const string vault = "P_FW01_Ruins_Int_Ceiling_A_6x6_01"; const float depth = 2f;
            foreach (var c in root.Find("Z5_Cooperative_Maze").GetComponentsInChildren<Transform>(true).Where(t => t.name == "Ceiling_Falls_On_Trap").ToList())
            {
                var h = MoverHolder(c);
                var s = c.lossyScale; var rot = c.rotation;
                int nx = Mathf.Max(1, Mathf.RoundToInt(s.x / 6f)), nz = Mathf.Max(1, Mathf.RoundToInt(s.z / 6f));
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < nz; j++)
                    {
                        var cpos = c.TransformPoint(new Vector3((i + 0.5f) / nx - 0.5f, -0.5f, (j + 0.5f) / nz - 0.5f));
                        var go = Fit(vault, h, cpos - rot * Vector3.up * (depth * 0.5f - 0.05f), rot, new Vector3(s.x / nx * 1.04f, depth, s.z / nz * 1.04f));
                        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }
                n++;
            }
            // 철 갈빗대(Ceiling_Rib)는 FW01 천장 갈빗대와 겹치므로 겉모습만 끈다
            foreach (var t in root.Find("Z5_Cooperative_Maze").GetComponentsInChildren<Transform>(true).Where(t => t.name == "Ceiling_Rib")) Hide(t);
            return n;
        }

        // 미로 소품: 같은 자리·같은 크기에 FW01 소품 (충돌은 원래 상자 그대로) — 사용자 결정 2026-12-02
        static void DressMazeProps(Transform root, Transform parent)
        {
            var maze = root.Find("Z5_Cooperative_Maze");
            var rune = AssetDatabase.LoadAssetAtPath<Material>(GuideRuneMat);
            var counts = new Dictionary<string, int>();
            foreach (var t in maze.GetComponentsInChildren<Transform>(false).ToList())
            {
                var r = t.GetComponent<MeshRenderer>(); if (r == null || !r.enabled) continue;
                string kind = null;
                var bb = r.bounds;
                if (t.name.StartsWith("Archive_Shelf_")) { kind = "Shelf"; DressGrilleCabinet(parent, t, bb); }
                else if (t.name.StartsWith("Low_Research_Table_") || t.name.StartsWith("Exploration_Table_")) { kind = "Table"; FitBox("P_fwOF_Camp_Table_02", parent, bb); }
                else if (t.name.StartsWith("Sealed_Chest_")) { kind = "Chest"; FitBox("P_FW01_Chest_A_01", parent, bb); }
                else if (t.name == "Storage_Chest") { kind = "Chest"; FitBox("P_FW01_Chest_B_01", parent, bb); }
                else if (t.name.StartsWith("Exploration_Screen_")) { kind = "Screen"; FitBox("P_FW01_Ruins_Wall_Half_Low_Broken_01", parent, bb); }
                else if (t.name == "Broken_Column") { kind = "Column"; FitBox("P_FW01_Ruins_Decor_Column_3m_01", parent, bb); }
                else if (t.name == "Relic_Pedestal") { kind = "Pedestal"; FitBox("P_fwOF_Pedestal_01", parent, bb); }
                else if (t.name.StartsWith("Relic_Plaque_"))
                {
                    // 모양은 그대로, 금색 룬 재질(은은한 발광)로 — 원래 재질 이름은 Restore가 되돌린다
                    if (rune != null) { Undo.RecordObject(r, "Dress"); r.sharedMaterial = rune; }
                    counts["Plaque"] = counts.TryGetValue("Plaque", out var pc) ? pc + 1 : 1;
                    continue;
                }
                if (kind == null) continue;
                Hide(t);
                counts[kind] = counts.TryGetValue(kind, out var c) ? c + 1 : 1;
            }
            log.AppendLine("미로 소품: " + string.Join(", ", counts.Select(kv => kv.Key + " " + kv.Value)));
        }

        const string GuideRuneMat = "Assets/04_Resources/Material/Client/Stage2Glass/M_Stage2_GuideRune.mat";

        // 상자 크기에 맞춘다. 프리팹의 긴 수평축을 상자의 긴 수평축에 맞춰 돌린다(높이는 상자 바닥에 붙인다).
        internal static GameObject FitBox(string prefab, Transform parent, Bounds box)
        {
            var b = LocalBounds(prefab);
            bool prefabLongX = b.size.x >= b.size.z, boxLongX = box.size.x >= box.size.z;
            var rot = prefabLongX == boxLongX ? Quaternion.identity : Quaternion.Euler(0, 90, 0);
            var size = prefabLongX == boxLongX ? box.size : new Vector3(box.size.z, box.size.y, box.size.x);
            var go = Fit(prefab, parent, box.center, rot, size);
            go.name = prefab.Replace("P_FW01_", "").Replace("P_fwOF_", "");
            return go;
        }

        // 기록 책장 → 철창살 보관함: 앞면(방 안쪽)에 FW01 철창살 판, 뒤에 작은 상자·동전 더미
        static void DressGrilleCabinet(Transform parent, Transform t, Bounds box)
        {
            var g = NewChild(parent, "GrilleCabinet_" + t.name);
            bool thinZ = box.size.z < box.size.x;
            // 방 중심(24m 칸) 쪽이 앞
            var roomCenter = RoomCenterOf(box.center);
            var toRoom = roomCenter - box.center; toRoom.y = 0;
            var front = thinZ ? new Vector3(0, 0, Mathf.Sign(toRoom.z)) : new Vector3(Mathf.Sign(toRoom.x), 0, 0);
            float depth = thinZ ? box.size.z : box.size.x, width = thinZ ? box.size.x : box.size.z;
            // 철창살 판(프리팹은 얇은 축 x) → 앞면에 0.22m 두께로
            var grilleRot = Quaternion.LookRotation(front, Vector3.up) * Quaternion.Euler(0, 90, 0);
            Fit("P_FW01_Prison_Wall_2x2_01", g, box.center + front * (depth * 0.5f - 0.11f), grilleRot, new Vector3(0.22f, box.size.y, width)).name = "Grille";
            // 뒤칸 내용물 (깊이 0.4m 안)
            var back = box.center - front * 0.12f; float floorY = box.min.y;
            var side = Vector3.Cross(Vector3.up, front);
            Fit("P_FW01_Crate_A_01", g, new Vector3(0, floorY + 0.2f, 0) + Flat(back + side * (width * 0.25f)), Quaternion.LookRotation(front), new Vector3(0.4f, 0.4f, 0.38f)).name = "Crate";
            Fit("P_FW01_Crate_A_01", g, new Vector3(0, floorY + 0.6f, 0) + Flat(back + side * (width * 0.25f)), Quaternion.LookRotation(front) * Quaternion.Euler(0, 12, 0), new Vector3(0.36f, 0.36f, 0.34f)).name = "Crate";
            Fit("P_FW01_CoinPile_A_01", g, new Vector3(0, floorY + 0.1f, 0) + Flat(back - side * (width * 0.2f)), Quaternion.LookRotation(front), new Vector3(0.6f, 0.2f, 0.36f)).name = "Coins";
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        // Z5 미로 방 중심 (DoorMaze: 원점 (−30,·,136), 칸 24m)
        static Vector3 RoomCenterOf(Vector3 p)
        {
            float x0 = -30f, z0 = 136f;
            int cx = Mathf.Clamp(Mathf.FloorToInt((p.x - x0) / 24f), 0, 3), cz = Mathf.Clamp(Mathf.FloorToInt((p.z - z0) / 24f), 0, 3);
            return new Vector3(x0 + cx * 24f + 12f, p.y, z0 + cz * 24f + 12f);
        }

        // 기둥: 가까운 벽이 있으면 반쪽 기둥을 벽에 등지게 세운다. 없으면 통기둥.
        static void DressPillar(Transform parent, Transform t, Transform zoneRoot)
        {
            var s = t.lossyScale; var c = t.position;
            Transform best = null; float bestD = 2.5f; Vector3 bestDir = Vector3.zero;
            foreach (Transform w in zoneRoot)
            {
                if (w == t || !IsCube(w) || MatName(w) != "Walls") continue;
                // 벽의 얇은 축 방향으로 기둥 → 벽 중심선 거리 (기둥이 벽에 겹쳐 있어도 방향을 구한다)
                var ws = w.lossyScale; bool thinX = ws.x < ws.z;
                var axis = thinX ? w.right : w.forward;
                var along = thinX ? w.forward : w.right; float halfLen = (thinX ? ws.z : ws.x) * 0.5f;
                var rel = w.position - c; rel.y = 0;
                if (Mathf.Abs(Vector3.Dot(rel, along)) > halfLen + 1f) continue;
                float dist = Vector3.Dot(rel, axis);
                if (Mathf.Abs(dist) < 0.1f) continue; // 벽 한가운데 박힌 모서리 기둥은 그 벽 기준으로 방향을 못 정함
                if (Mathf.Abs(dist) < bestD) { bestD = Mathf.Abs(dist); best = w; bestDir = axis * Mathf.Sign(dist); }
            }
            if (best == null || bestDir.sqrMagnitude < 1e-4f) { Fit(Pillar, parent, c, t.rotation, s).name = "Pillar_" + t.name; return; }
            var rot = Quaternion.LookRotation(bestDir.normalized, Vector3.up); // 로컬 +z(등)가 벽 쪽
            var sz = Quaternion.Inverse(rot) * s; sz = new Vector3(Mathf.Abs(sz.x), Mathf.Abs(sz.y), Mathf.Abs(sz.z));
            Fit(PillarHalf, parent, c, rot, sz).name = "Pillar_" + t.name;
        }

        static IEnumerable<Transform> Members(Transform zr) { if (zr.childCount == 0) { yield return zr; yield break; } foreach (Transform t in zr) yield return t; }

        // 낮은 벽: 긴 쪽으로 4m 단위 낮은 돌담
        static void DressLowWall(Transform parent, Transform t)
        {
            var g = NewChild(parent, "LowWall_" + t.name);
            var s = t.lossyScale; bool alongZ = s.z > s.x;
            float length = alongZ ? s.z : s.x, thick = alongZ ? s.x : s.z;
            var rot = t.rotation * (alongZ ? Quaternion.Euler(0, 90, 0) : Quaternion.identity);
            int n = Mathf.Max(1, Mathf.RoundToInt(length / 4f));
            for (int i = 0; i < n; i++)
            {
                var local = Vector3.zero; if (alongZ) local.z = (i + 0.5f) / n - 0.5f; else local.x = (i + 0.5f) / n - 0.5f;
                Fit(WallLow, g, t.TransformPoint(local), rot, new Vector3(length / n * 1.02f, s.y, thick + 0.06f));
            }
        }

        // 두꺼운 돌덩이: 윗면 바닥 + 네 옆면 벽돌(얇게)
        static void DressBlock(Transform parent, Transform t)
        {
            DressFloor(parent, t);
            var g = NewChild(parent, "Block_" + t.name);
            var s = t.lossyScale;
            for (int side = 0; side < 4; side++)
            {
                bool xFace = side < 2; float sign = side % 2 == 0 ? 1 : -1;
                var normal = t.rotation * (xFace ? Vector3.right : Vector3.forward) * sign;
                float half = (xFace ? s.x : s.z) * 0.5f, len = xFace ? s.z : s.x;
                var rot = Quaternion.LookRotation(-normal, Vector3.up);
                var along = t.rotation * (xFace ? Vector3.forward : Vector3.right);
                int n = Mathf.Max(1, Mathf.RoundToInt(len / 4f));
                for (int i = 0; i < n; i++)
                {
                    var c = t.position + normal * (half - 0.2f) + along * ((i + 0.5f) / n - 0.5f) * len;
                    Fit(s.y <= 4.5f ? WallShort : WallTall, g, c, rot, new Vector3(len / n * 1.02f, s.y, 0.5f));
                }
            }
        }

        static string DoorKey(string n)
        {
            foreach (var s in new[] { "_L", "_R", "_Lintel" })
                if (n.EndsWith(s) && (n.Contains("Entry") || n.Contains("Exit") || n.Contains("Route"))) return n.Substring(0, n.Length - s.Length);
            return null;
        }

        static IEnumerable<Vector3> Corners(Transform t)
        {
            for (int i = 0; i < 8; i++)
                yield return t.TransformPoint(new Vector3((i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? -0.5f : 0.5f, (i & 4) == 0 ? -0.5f : 0.5f));
        }

        internal static Transform NewChild(Transform p, string n)
        {
            var g = new GameObject(n);
            Undo.RegisterCreatedObjectUndo(g, "Dress");
            g.transform.SetParent(p, false);
            return g.transform;
        }

        // 바닥: 4m 격자에 가깝게 나누고 윗면을 회색 도형 윗면에 맞춘다
        static void DressFloor(Transform parent, Transform t)
        {
            var g = NewChild(parent, "Floor_" + t.name);
            var s = t.lossyScale; var rot = t.rotation;
            float mod = curFloor == Floor ? 4f : 6f; // 바닥 모듈 크기 (기본 4m, Z5는 6m)
            int nx = Mathf.Max(1, Mathf.RoundToInt(s.x / mod)), nz = Mathf.Max(1, Mathf.RoundToInt(s.z / mod));
            var fb = LocalBounds(curFloor);
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    // 바닥 모양 윗면이 회색 도형 윗면보다 1cm 위에 오게
                    var top = t.TransformPoint(new Vector3((i + 0.5f) / nx - 0.5f, 0.5f, (j + 0.5f) / nz - 0.5f)) + rot * Vector3.up * 0.01f;
                    Fit(curFloor, g, top - rot * Vector3.up * (fb.size.y * 0.5f), rot, new Vector3(s.x / nx, fb.size.y, s.z / nz), true);
                }
        }

        // 벽: 긴 쪽으로 4m 단위, 높이는 6m 넘으면 층으로 쌓는다. 두께는 회색 도형에 맞춘다(Wall_B는 두께 1.2m).
        static void DressWall(Transform parent, Transform t)
        {
            var g = NewChild(parent, "Wall_" + t.name);
            var s = t.lossyScale;
            bool alongZ = s.z > s.x;
            float length = alongZ ? s.z : s.x, thick = alongZ ? s.x : s.z, h = s.y;
            var rot = t.rotation * (alongZ ? Quaternion.Euler(0, 90, 0) : Quaternion.identity);
            // 위에 천장이 있으면 겉모습만 천장 밑면까지 올린다 (벽과 천장 사이 틈 없애기, 충돌은 그대로)
            float top = t.position.y + h * 0.5f, bottom = t.position.y - h * 0.5f;
            foreach (var c in zoneCeilings)
            {
                var cs = c.lossyScale; float cb = c.position.y - cs.y * 0.5f;
                if (cb <= top || cb - top > 6f) continue;
                if (Mathf.Abs(t.position.x - c.position.x) > cs.x * 0.5f + 1.5f || Mathf.Abs(t.position.z - c.position.z) > cs.z * 0.5f + 1.5f) continue;
                top = Mathf.Max(top, cb + 0.2f);
            }
            float extra = top - (t.position.y + h * 0.5f);
            h = top - bottom;
            int n = Mathf.Max(1, Mathf.RoundToInt(length / 4f));
            int rows = Mathf.Max(1, Mathf.CeilToInt(h / 6.2f));
            if (extra > 0) log.AppendLine(t.name + " 겉모습 " + extra.ToString("F1") + "m 올림(천장까지)");
            string prefab = h / rows <= 4.5f ? WallShort : WallTall;
            int groundRow = 0; // 바닥 아래가 아닌 가장 낮은 줄
            while (groundRow < rows - 1 && bottom + (groundRow + 1) * h / rows < -0.5f) groundRow++;
            for (int i = 0; i < n; i++)
                for (int r = 0; r < rows; r++)
                {
                    var local = new Vector3(0, 0, 0);
                    if (alongZ) local.z = (i + 0.5f) / n - 0.5f; else local.x = (i + 0.5f) / n - 0.5f;
                    var p = t.TransformPoint(local);
                    p.y = bottom + (r + 0.5f) * h / rows;
                    bool belowFloor = bottom + (r + 1) * h / rows < -0.5f; // 줄 전체가 바닥 아래(구덩이 속)
                    // 아치 벽돌(Wall_B)은 사람 눈높이 줄 하나만. 위로 쌓으면 원형 경기장처럼 보이고 무거워서 위 줄은 단순한 벽(Wall_A)
                    bool upper = r > groundRow;
                    Fit(belowFloor || upper ? WallPlain : prefab, g, p, rot, new Vector3(length / n * 1.03f, h / rows * 1.02f, thick + 0.1f)); // 이음매 빛줄 방지로 살짝 겹침
                }
        }

        // 기획자 장식 레이어: 바꾼 회색 도형의 벽돌·바닥돌을 끄고, 화로는 FW01 횃불로 바꾼다(점광원은 유지)
        static int DressPass(Zone zone, Transform parent, Transform root)
        {
            var pass = root.Find("Dungeon_Spatial_Pass");
            if (pass == null) return 0;
            var hidden = new HashSet<string>(RootsOf(zone, root).SelectMany(Members).Where(t => { var r = t.GetComponent<MeshRenderer>(); return r && !r.enabled; }).Select(t => t.name));
            var inactive = new HashSet<string>(RootsOf(zone, root).SelectMany(Members).Where(t => !t.gameObject.activeSelf).Select(t => t.name));
            foreach (var group in new[] { "Floor_Masonry", "Wall_Masonry" })
            {
                var g = pass.Find(group); if (g == null) continue;
                foreach (Transform c in g)
                {
                    string src = c.name.Substring(c.name.IndexOf('_') + 1);
                    if (!hidden.Contains(src) && !inactive.Contains(src)) continue; // 꺼진 회색 도형의 바닥돌·벽돌은 공중에 떠 있어 같이 끈다
                    if (!zone.In(CenterOf(c))) continue;
                    Undo.RecordObject(c.gameObject, "Dress"); c.gameObject.SetActive(false);
                }
            }
            int torches = 0;
            foreach (var br in pass.GetComponentsInChildren<Transform>(true).Where(x => x.name == "Wall_Brazier").ToList())
            {
                var plinth = br.Find("Stone_Plinth"); if (plinth == null || !zone.In(plinth.position)) continue;
                foreach (var r in br.GetComponentsInChildren<MeshRenderer>(true)) { Undo.RecordObject(r, "Dress"); r.enabled = false; }
                var bottom = plinth.position + Vector3.down * plinth.lossyScale.y * 0.5f;
                float y = bottom.y;
                // 바닥이 없는 곳(구덩이 위에 떠 있는 화로)은 FW01 횃불을 세울 수 없어 기획자 화로를 그대로 둔다
                var tb = LocalBounds(Torch);
                Vector3 foot = new Vector3(plinth.position.x, 0, plinth.position.z);
                if (Physics.Raycast(plinth.position + Vector3.up * 0.5f, Vector3.down, out var hit, 2.5f, ~0, QueryTriggerInteraction.Ignore))
                    y = hit.point.y;
                else
                {
                    // 바닥 없는 곳(구덩이 위): 가까운 벽에 붙은 반쪽 기둥을 벽 바닥부터 세우고 그 위에 횃불을 올린다
                    var wall = NearestWall(zone, root, plinth.position, out var dir, out var faceDist);
                    if (wall == null) { foreach (var r in br.GetComponentsInChildren<MeshRenderer>(true)) { Undo.RecordObject(r, "Dress"); r.enabled = true; } log.AppendLine("바닥·벽 없는 화로는 그대로 둠: " + plinth.position.ToString("F0")); continue; }
                    float wallBottom = wall.position.y - wall.lossyScale.y * 0.5f;
                    var col = plinth.position + dir * (faceDist - 0.75f); col.y = 0;
                    Fit(PillarHalf, parent, new Vector3(col.x, (wallBottom + y) * 0.5f, col.z), Quaternion.LookRotation(dir, Vector3.up), new Vector3(1.5f, y - wallBottom, 1.5f)).name = "TorchColumn";
                    foot = col;
                }
                var go = Fit(Torch, parent, new Vector3(foot.x, y + tb.size.y * 0.5f, foot.z), Quaternion.identity, tb.size);
                go.name = "Torch";
                // 빛은 기획자 점광원을 쓴다 (URP 추가 데이터를 먼저 지워야 Light가 지워진다)
                foreach (var l in go.GetComponentsInChildren<Light>(true)) l.enabled = false;
                // 점광원을 불꽃 높이로 옮긴다
                var light = br.GetComponentInChildren<Light>(true);
                if (light) { Undo.RecordObject(light.transform, "Dress"); light.transform.position = new Vector3(foot.x, y + tb.size.y + 0.1f, foot.z); }
                torches++;
            }
            // 홀 장식 기둥(Masonry_Pier, 아치 소속 제외) → FW01 통기둥
            foreach (var pier in pass.GetComponentsInChildren<Transform>(true).Where(x => x.name == "Masonry_Pier" && x.parent.name != "Stone_Arch" && x.gameObject.activeSelf).ToList())
            {
                var c = CenterOf(pier); if (!zone.In(c)) continue;
                var rs = pier.GetComponentsInChildren<Renderer>(true); var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                Fit(Pillar, parent, b.center, Quaternion.identity, b.size).name = "Pier";
                Undo.RecordObject(pier.gameObject, "Dress"); pier.gameObject.SetActive(false);
            }
            // 출구 옆 장식 벽(Exit_StoneWall, 충돌 없음) → 벽돌 벽
            foreach (var w in pass.GetComponentsInChildren<Transform>(true).Where(x => x.name == "Exit_StoneWall").ToList())
            {
                var r = w.GetComponent<MeshRenderer>(); if (r == null || !zone.In(w.position)) continue;
                DressWall(parent, w); Undo.RecordObject(r, "Dress"); r.enabled = false;
            }
            // 출입구 아치(기둥+쐐기돌)는 문틀로 바뀌었으니 끈다
            foreach (var arch in pass.GetComponentsInChildren<Transform>(true).Where(x => x.name == "Stone_Arch").ToList())
                if (zone.In(CenterOf(arch)) && doorCenters.Any(d => Vector3.Distance(new Vector3(d.x, 0, d.z), new Vector3(CenterOf(arch).x, 0, CenterOf(arch).z)) < 3f))
                { Undo.RecordObject(arch.gameObject, "Dress"); arch.gameObject.SetActive(false); }
            return torches;
        }

        // 구역 회색 벽 중 가장 가까운 것: dir = 점 → 벽 방향(수평), faceDist = 점에서 벽 안쪽 면까지 거리
        static Transform NearestWall(Zone zone, Transform root, Vector3 p, out Vector3 dir, out float faceDist)
        {
            Transform best = null; dir = Vector3.zero; faceDist = 0; float bestD = 6f;
            foreach (var zr in RootsOf(zone, root))
                foreach (Transform w in Members(zr))
                {
                    if (!IsCube(w) || !w.gameObject.activeInHierarchy || !(MatName(w) == "Walls" || (MatName(w) == "Stone" && w.lossyScale.y > 2.5f))) continue;
                    var ws = w.lossyScale; bool thinX = ws.x < ws.z;
                    var axis = thinX ? w.right : w.forward; var along = thinX ? w.forward : w.right;
                    var rel = w.position - p; rel.y = 0;
                    if (Mathf.Abs(Vector3.Dot(rel, along)) > (thinX ? ws.z : ws.x) * 0.5f) continue;
                    float d = Vector3.Dot(rel, axis), face = Mathf.Abs(d) - (thinX ? ws.x : ws.z) * 0.5f;
                    if (face < bestD) { bestD = face; best = w; dir = axis * Mathf.Sign(d); faceDist = face; }
                }
            return best;
        }

        // 기획자 장식 돌덩이(충돌 없음): 대기석 옆 계단식 받침은 돌기둥과 겹쳐 끄고, 구덩이 옆 갈비뼈 돌은 FW01 기둥으로 바꾼다
        static readonly string[] HideDecor = { "Terrace_Buttress", "UpperGallery_FrontMasonry", "Crate_Plank", "Crate_IronBand" };
        static readonly string[] PillarDecor = { "Broken_Chasm_Rib" };
        static void DressDecorStones(Zone zone, Transform parent, Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(false).Where(x => HideDecor.Contains(x.name) || PillarDecor.Contains(x.name)).ToList())
            {
                var r = t.GetComponent<MeshRenderer>(); if (r == null || !r.enabled || !zone.In(t.position) || t.GetComponent<Collider>()) continue;
                if (PillarDecor.Contains(t.name)) Fit(Pillar, parent, t.position, t.rotation, t.lossyScale).name = "Rib";
                Undo.RecordObject(r, "Dress"); r.enabled = false;
            }
        }

        // 벽걸이 횃불 받침(Torch_Bracket, 충돌 없음) -> 밑 바닥에 FW01 횃불, 가까운 Warm_Light를 불꽃 높이로
        static int DressBrackets(Zone zone, Transform parent, Transform root)
        {
            int n = 0;
            var lights = root.GetComponentsInChildren<Light>(true).Where(l => l.name == "Warm_Light").ToList();
            foreach (var b in root.GetComponentsInChildren<Transform>(false).Where(x => x.name == "Torch_Bracket").ToList())
            {
                var r = b.GetComponent<MeshRenderer>(); if (r == null || !r.enabled || !zone.In(b.position)) continue;
                if (!Physics.Raycast(b.position, Vector3.down, out var hit, 8f, ~0, QueryTriggerInteraction.Ignore)) continue;
                var tb = LocalBounds(Torch);
                var foot = new Vector3(b.position.x, hit.point.y, b.position.z);
                var go = Fit(Torch, parent, foot + Vector3.up * tb.size.y * 0.5f, Quaternion.identity, tb.size); go.name = "Torch";
                foreach (var l in go.GetComponentsInChildren<Light>(true)) l.enabled = false;
                Undo.RecordObject(r, "Dress"); r.enabled = false;
                var near = lights.OrderBy(l => Vector3.Distance(l.transform.position, b.position)).FirstOrDefault();
                if (near != null && Vector3.Distance(near.transform.position, b.position) < 2f) { Undo.RecordObject(near.transform, "Dress"); near.transform.position = foot + Vector3.up * (tb.size.y + 0.1f); }
                n++;
            }
            return n;
        }

        static Vector3 CenterOf(Transform t)
        {
            var rs = t.GetComponentsInChildren<Renderer>(true); if (rs.Length == 0) return t.position;
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b.center;
        }

        // 천장: 탑뷰 때 숨기는 목록(TopViewConsole.hideWhileViewing)에 새 천장도 넣는다
        static int DressCeilings(Zone zone, Transform parent, Transform root)
        {
            var group = root.Find("Dungeon_Spatial_Pass/Ceilings_HideForTopView");
            if (group == null) return 0;
            var consoles = Object.FindObjectsByType<TopViewConsole>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int count = 0;
            foreach (Transform c in group)
            {
                var mr = c.GetComponent<MeshRenderer>(); if (mr == null) continue;
                if (!zone.In(c.position)) continue;
                var g = NewChild(parent, "Ceiling_" + c.name);
                var s = c.lossyScale; var rot = c.rotation;
                int nx = Mathf.Max(1, Mathf.RoundToInt(s.x / 6f)), nz = Mathf.Max(1, Mathf.RoundToInt(s.z / 6f));
                var cb = LocalBounds(zone.ceiling);
                var added = new List<Renderer>();
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < nz; j++)
                    {
                        var cpos = c.TransformPoint(new Vector3((i + 0.5f) / nx - 0.5f, -0.5f, (j + 0.5f) / nz - 0.5f));
                        var go = Fit(zone.ceiling, g, cpos - rot * Vector3.up * (cb.size.y * 0.5f - 0.05f), rot, new Vector3(s.x / nx, cb.size.y, s.z / nz), true);
                        // 그림자는 뒤의 천장 판이 드리우므로 갈빗대는 그림자를 끈다 (그림자 계산 줄이기)
                        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        added.AddRange(go.GetComponentsInChildren<Renderer>(true));
                    }
                // 원래 천장 판(어두운 색)은 갈빗대 뒤 배경으로 남긴다 → 갈빗대 사이로 하늘이 비치지 않음
                foreach (var con in consoles)
                {
                    var so = new SerializedObject(con);
                    var arr = so.FindProperty("hideWhileViewing");
                    bool listed = false;
                    for (int i = 0; i < arr.arraySize; i++) if (arr.GetArrayElementAtIndex(i).objectReferenceValue == mr) listed = true;
                    if (!listed) continue;
                    foreach (var r in added) { arr.arraySize++; arr.GetArrayElementAtIndex(arr.arraySize - 1).objectReferenceValue = r; }
                    so.ApplyModifiedProperties();
                    log.AppendLine("탑뷰 숨김 목록에 천장 " + added.Count + "개 추가: " + con.name);
                }
                count++;
            }
            return count;
        }

        // 다시 만들기 전에 되돌린다: 겉모습 삭제, 회색 도형·장식 레이어 다시 켜기, 탑뷰 목록에서 빠진 항목 정리
        public static string Restore(string zoneName, bool save = true)
        {
            var zone = Zones.First(z => z.name == zoneName);
            var root = GameObject.Find(RootName).transform;
            var existing = root.Find(DressName + "/" + zoneName);
            if (existing != null) Undo.DestroyObjectImmediate(existing.gameObject);
            foreach (var b in root.GetComponentsInChildren<Transform>(true).Where(x => x.name == "Torch_Bracket"))
            { var r = b.GetComponent<MeshRenderer>(); if (r && !r.enabled && zone.In(b.position)) { Undo.RecordObject(r, "Restore"); r.enabled = true; } }
            foreach (var zr in RootsOf(zone, root))
                foreach (Transform t in Members(zr))
                {
                    if (!IsCube(t) || !IsPlainBlock(t) || !t.GetComponent<Collider>()) continue;
                    var m = zone.Canon(MatName(t));
                    if (m != "Stone" && m != "Walls" && m != "Trim") continue;
                    var r = t.GetComponent<MeshRenderer>(); if (r && !r.enabled) { Undo.RecordObject(r, "Restore"); r.enabled = true; }
                }
            if (zone.extraHidden != null)
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                    if (!r.enabled && zone.extraHidden.Contains(r.name) && zone.In(r.transform.position)) { Undo.RecordObject(r, "Restore"); r.enabled = true; }
            // Z5~: 움직이는 도형에 단 겉모습(_Dress) 삭제, 따로 처리한 소품·갈빗대 렌더러 켜기, 명판 재질 되돌리기
            if (zone.skip != null || zone.moving != null)
                foreach (var zr in RootsOf(zone, root).ToList())
                    foreach (var t in zr.GetComponentsInChildren<Transform>(true).ToList())
                    {
                        if (t == null) continue;
                        if (t.name == MoverDress) { Undo.DestroyObjectImmediate(t.gameObject); continue; }
                        var r = t.GetComponent<MeshRenderer>();
                        if (r == null) continue;
                        if (!r.enabled && zone.Skips(t.name) && t.GetComponent<Collider>() && !t.name.StartsWith("Door_")) { Undo.RecordObject(r, "Restore"); r.enabled = true; }
                        if (t.name.StartsWith("Relic_Plaque_") && r.sharedMaterial != null && r.sharedMaterial.name == "M_Stage2_GuideRune")
                        { Undo.RecordObject(r, "Restore"); r.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/04_Resources/Map/Stage2/Z5/Gold.mat"); }
                    }
            foreach (var t in root.GetComponentsInChildren<Transform>(true).Where(x => HideDecor.Contains(x.name) || PillarDecor.Contains(x.name)))
            {
                var r = t.GetComponent<MeshRenderer>();
                if (r && !r.enabled && zone.In(t.position)) { Undo.RecordObject(r, "Restore"); r.enabled = true; }
            }
            var pass = root.Find("Dungeon_Spatial_Pass");
            if (pass != null)
            {
                foreach (var t in pass.GetComponentsInChildren<Transform>(true))
                {
                    if (t == pass) continue;
                    // 묶음 오브젝트는 원점에 있으므로 모양 중심으로 구역을 판단한다
                    bool inZone = zone.In(t.childCount > 0 ? CenterOf(t) : t.position);
                    if (!inZone) continue;
                    if (!t.gameObject.activeSelf && (t.name.StartsWith("Flagstones_") || t.name.StartsWith("Masonry_") || t.name == "Stone_Arch")) { Undo.RecordObject(t.gameObject, "Restore"); t.gameObject.SetActive(true); }
                    var r = t.GetComponent<MeshRenderer>();
                    if (r && !r.enabled && (t.parent.name == "Wall_Brazier" || t.parent.name == "Ceilings_HideForTopView" || t.name == "Exit_StoneWall")) { Undo.RecordObject(r, "Restore"); r.enabled = true; }
                }
            }
            foreach (var con in Object.FindObjectsByType<TopViewConsole>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var so = new SerializedObject(con); var arr = so.FindProperty("hideWhileViewing");
                for (int i = arr.arraySize - 1; i >= 0; i--) if (arr.GetArrayElementAtIndex(i).objectReferenceValue == null) arr.DeleteArrayElementAtIndex(i);
                so.ApplyModifiedProperties();
            }
            if (save) { EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene()); }
            return "되돌림: " + zoneName;
        }

        // 검토용 캡처 (LOD0 고정). 파일은 스크래치 폴더에 둔다.
        public static string Capture(string file, Vector3 pos, Vector3 lookAt, int w = 1600, int h = 900)
        {
            var go = new GameObject("DressCaptureCam") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var cam = go.AddComponent<Camera>();
                var main = Camera.main;
                if (main) { cam.CopyFrom(main); }
                cam.fieldOfView = 60; cam.rect = new Rect(0, 0, 1, 1);
                var data = cam.GetUniversalAdditionalCameraData(); data.renderPostProcessing = true; data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
                go.transform.position = pos; go.transform.LookAt(lookAt);
                var lods = Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None);
                foreach (var l in lods) l.ForceLOD(0);
                var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                RenderTexture.active = prev; cam.targetTexture = null; RenderTexture.ReleaseTemporary(rt);
                foreach (var l in lods) l.ForceLOD(-1);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                return file;
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
#endif
