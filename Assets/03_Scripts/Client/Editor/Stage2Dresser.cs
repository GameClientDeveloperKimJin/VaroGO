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
            public bool In(Vector3 p) { if (area.Contains(p)) return true; if (extra != null) foreach (var b in extra) if (b.Contains(p)) return true; return false; }
        }
        static readonly Zone[] Zones =
        {
            new Zone { name = "Z0", roots = new[] { "Z0_Entrance" }, area = MinMax(new Vector3(-11, -3, -5), new Vector3(11, 12, 14.6f)) },
            new Zone { name = "Z1", roots = new[] { "Z1_GlassMemory_5x6" }, area = MinMax(new Vector3(-14, -10, 14.6f), new Vector3(14, 15, 60)) },
            new Zone { name = "Z3", roots = new[] { "Z3_Warehouse_Puzzle", "Z3_RequiredRoute", "Z3_Optional_StackAndRescue", "Z3_Z5_Link/Rest_Connector" }, area = MinMax(new Vector3(-86, 0, 70), new Vector3(-30.9f, 30, 135)), extra = new[] { MinMax(new Vector3(-31, 3, 108), new Vector3(10, 25, 127)) } },
            new Zone { name = "Z2", roots = new[] { "Z2_PartnerControlledPlatforms", "Z2_CooperativeCrossing/A_Red_Lane", "Z2_CooperativeCrossing/B_Blue_Lane" }, area = MinMax(new Vector3(-32, -10, 60.01f), new Vector3(19, 22, 102.6f)) },
        };

        static Bounds MinMax(Vector3 a, Vector3 b) { var x = new Bounds(); x.SetMinMax(a, b); return x; }

        static readonly Dictionary<string, GameObject> prefabCache = new Dictionary<string, GameObject>();
        static readonly Dictionary<string, Bounds> boundsCache = new Dictionary<string, Bounds>();
        static StringBuilder log;
        static readonly List<Vector3> doorCenters = new List<Vector3>();
        static List<Transform> zoneCeilings = new List<Transform>();

        static GameObject Prefab(string name)
        {
            if (prefabCache.TryGetValue(name, out var p) && p) return p;
            var guid = AssetDatabase.FindAssets(name + " t:Prefab", new[] { FW }).FirstOrDefault(g => Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(g)) == name);
            p = guid == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (p == null) throw new System.Exception("프리팹 없음: " + name);
            prefabCache[name] = p;
            return p;
        }

        // LOD0 기준 모양 크기 (프리팹 원점 기준)
        static Bounds LocalBounds(string name)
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
        static GameObject Fit(string prefab, Transform parent, Vector3 center, Quaternion rot, Vector3 size, bool keepY = false)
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
            return t.childCount == 0;
        }

        static void Hide(Transform t) { var r = t.GetComponent<MeshRenderer>(); if (r && r.enabled) { Undo.RecordObject(r, "Dress"); r.enabled = false; } }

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

            int floors = 0, walls = 0, pillars = 0, doors = 0;
            var doorGroups = new Dictionary<string, List<Transform>>();
            foreach (var rn in zone.roots)
            {
                var zr = root.Find(rn);
                foreach (Transform t in Members(zr))
                {
                    if (!t.gameObject.activeInHierarchy || !IsCube(t) || !IsPlainBlock(t) || !t.GetComponent<Collider>()) continue;
                    string m = MatName(t);
                    var size = t.lossyScale; var rot = t.rotation; var center = t.position;
                    string n = t.name;
                    string doorKey = DoorKey(n);
                    if (doorKey != null) { if (!doorGroups.TryGetValue(doorKey, out var l)) doorGroups[doorKey] = l = new List<Transform>(); l.Add(t); continue; }
                    bool thin = Mathf.Min(size.x, size.z) < 1.5f;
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

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return zoneName + ": 바닥 " + floors + ", 벽 " + walls + ", 기둥 " + pillars + ", 출입구 " + doors + ", 횃불 " + torches + ", 천장 " + ceilings + "\n" + log;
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

        static Transform NewChild(Transform p, string n)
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
            int nx = Mathf.Max(1, Mathf.RoundToInt(s.x / 4f)), nz = Mathf.Max(1, Mathf.RoundToInt(s.z / 4f));
            var fb = LocalBounds(Floor);
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    // 바닥 모양 윗면이 회색 도형 윗면보다 1cm 위에 오게
                    var top = t.TransformPoint(new Vector3((i + 0.5f) / nx - 0.5f, 0.5f, (j + 0.5f) / nz - 0.5f)) + rot * Vector3.up * 0.01f;
                    Fit(Floor, g, top - rot * Vector3.up * (fb.size.y * 0.5f), rot, new Vector3(s.x / nx, fb.size.y, s.z / nz), true);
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
            var hidden = new HashSet<string>(zone.roots.SelectMany(rn => Members(root.Find(rn))).Where(t => { var r = t.GetComponent<MeshRenderer>(); return r && !r.enabled; }).Select(t => t.name));
            var inactive = new HashSet<string>(zone.roots.SelectMany(rn => Members(root.Find(rn))).Where(t => !t.gameObject.activeSelf).Select(t => t.name));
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
            foreach (var rn in zone.roots)
                foreach (Transform w in Members(root.Find(rn)))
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
                var cb = LocalBounds(Ceiling);
                var added = new List<Renderer>();
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < nz; j++)
                    {
                        var cpos = c.TransformPoint(new Vector3((i + 0.5f) / nx - 0.5f, -0.5f, (j + 0.5f) / nz - 0.5f));
                        var go = Fit(Ceiling, g, cpos - rot * Vector3.up * (cb.size.y * 0.5f - 0.05f), rot, new Vector3(s.x / nx, cb.size.y, s.z / nz), true);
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
            foreach (var rn in zone.roots)
                foreach (Transform t in Members(root.Find(rn)))
                {
                    if (!IsCube(t) || !IsPlainBlock(t) || !t.GetComponent<Collider>()) continue;
                    var m = MatName(t);
                    if (m != "Stone" && m != "Walls" && m != "Trim") continue;
                    var r = t.GetComponent<MeshRenderer>(); if (r && !r.enabled) { Undo.RecordObject(r, "Restore"); r.enabled = true; }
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
