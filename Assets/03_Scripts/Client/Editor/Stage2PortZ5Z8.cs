#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VaroGO.Client.EditorTools
{
    // 기획자 씬(MapDesign_Stage2)의 Z5~Z8을 게임 씬(PlayScene_Stage2)으로 옮긴다. (2026-12-02 사용자 결정)
    // - Z5 미로: x -90 (x -30~66, z 136~232). 동쪽 통로(Z5_Side_Entry_Connection)는 옮기지 않는다.
    // - Z6·Z7·Z8과 그 외벽·장식: z +64.
    // - Z4는 만들지 않는다. Z3 출구 → Z5 앞마당 연결 바닥(Split_Link, A/B_Approach)만 옮긴다.
    //   임시 발판 TEMP_Z3_Exit_LandingPad는 기획자 Rest_Connector와 위치·크기가 같아 이름만 바꾼다(겉모습이 이미 씌워져 있음).
    // - 기획자 씬은 저장하지 않는다. 기획자 스크립트(Assets/Stage2_Z*)는 떼어 낸다.
    // - 기획자 폴더의 재질·메시·물리 재질은 Assets/04_Resources/Map/Stage2/Z5~Z7/로 복사해 참조를 바꾼다.
    // 사용: Stage2PortZ5Z8.Port() → 결과 확인 → Stage2PortZ5Z8.Save()
    public static class Stage2PortZ5Z8
    {
        const string PlayPath = "Assets/01_Scenes/PlayScene_Stage2.unity";
        const string DesignPath = "Assets/01_Scenes/MapDesign/MapDesign_Stage2.unity";
        const string RootName = "Stage02_Rough_20261127";
        const string LinkRoot = "Z3_Z5_Link";
        const string CopyRoot = "Assets/04_Resources/Map/Stage2";
        static readonly string[] DesignerFolders = { "Assets/Stage2_Z5/", "Assets/Stage2_Z6/", "Assets/Stage2_Z7/" };

        public static readonly Vector3 Z5Offset = new Vector3(-90, 0, 0);
        public static readonly Vector3 LateOffset = new Vector3(0, 0, 64);

        static readonly string[] LateFlagstones =
        {
            "Flagstones_Entry_Ledge", "Flagstones_Exit_Ledge", "Flagstones_Z7_Link",
            "Flagstones_Ascent_Ramp_1", "Flagstones_Ascent_Ramp_2", "Flagstones_Ascent_Ramp_3",
            "Flagstones_Ascent_Ramp_4", "Flagstones_Ascent_Ramp_5", "Flagstones_Ascent_Ramp_6",
            "Flagstones_Summit", "Flagstones_Entry",
        };
        static readonly string[] LinkFlagstones = { "Flagstones_A_Approach", "Flagstones_B_Approach" };

        class Pair { public Transform src, dst; public Vector3 offset; }
        static readonly List<Pair> pairs = new List<Pair>();
        static readonly List<GameObject> copies = new List<GameObject>();
        static StringBuilder log;

        static Transform Child(Transform t, string path)
        {
            var c = t.Find(path);
            if (c == null) throw new System.Exception("없음: " + t.name + "/" + path);
            return c;
        }

        static Transform Group(Transform parent, string name, Transform like)
        {
            var g = parent.Find(name);
            if (g != null) return g;
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Port Z5-Z8");
            go.transform.SetParent(parent, false);
            if (like != null)
            {
                go.transform.position = like.position;
                go.transform.rotation = like.rotation;
                go.transform.localScale = like.lossyScale;
                go.SetActive(like.gameObject.activeSelf);
            }
            log.AppendLine("  그룹 생성: " + name);
            return go.transform;
        }

        // src를 복제해 dstParent 아래에 두고 월드 위치에 offset을 더한다. 원본과 짝을 기록한다.
        static Transform Copy(Transform src, Transform dstParent, Vector3 offset)
        {
            var go = Object.Instantiate(src.gameObject);
            Undo.RegisterCreatedObjectUndo(go, "Port Z5-Z8");
            go.name = src.name;
            go.transform.SetParent(dstParent, true);
            go.transform.SetPositionAndRotation(src.position + offset, src.rotation);
            // SetParent(world)로 스케일이 이미 맞지만, 부모 스케일이 1이 아닐 때를 대비해 다시 맞춘다
            var ps = dstParent.lossyScale;
            go.transform.localScale = new Vector3(src.lossyScale.x / ps.x, src.lossyScale.y / ps.y, src.lossyScale.z / ps.z);
            go.SetActive(src.gameObject.activeSelf);
            var a = src.GetComponentsInChildren<Transform>(true);
            var b = go.GetComponentsInChildren<Transform>(true);
            if (a.Length != b.Length) throw new System.Exception("복제 개수 다름: " + src.name);
            for (int i = 0; i < a.Length; i++) pairs.Add(new Pair { src = a[i], dst = b[i], offset = offset });
            copies.Add(go);
            return go.transform;
        }

        public static string Port()
        {
            if (Application.isPlaying) throw new System.Exception("Play 중에는 실행하지 않는다");
            log = new StringBuilder();
            pairs.Clear(); copies.Clear();

            // 1. 씬 열기: 게임 씬(단독) + 기획자 씬(추가, 저장 안 함)
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isDirty && s.path != PlayPath) throw new System.Exception("저장 안 된 씬이 있다: " + s.path);
            }
            var play = EditorSceneManager.OpenScene(PlayPath, OpenSceneMode.Single);
            var design = EditorSceneManager.OpenScene(DesignPath, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(play);

            var src = design.GetRootGameObjects().First(g => g.name == RootName).transform;
            var dst = play.GetRootGameObjects().First(g => g.name == RootName).transform;
            if (dst.Find("Z5_Cooperative_Maze") != null) throw new System.Exception("이미 옮겼다 (Z5_Cooperative_Maze 있음)");

            // 2. Z3 → Z5 연결 바닥
            var temp = Child(dst, "TEMP_Z3_Exit_LandingPad");
            var rest = Child(src, "Z4_LowPriority_Interchange/Rest_Connector");
            if ((temp.position - rest.position).sqrMagnitude > 1e-6f || (temp.lossyScale - rest.lossyScale).sqrMagnitude > 1e-6f)
                throw new System.Exception("임시 발판과 Rest_Connector가 다르다");
            var link = Group(dst, LinkRoot, null);
            link.SetSiblingIndex(temp.GetSiblingIndex());
            Undo.SetTransformParent(temp, link, "Port Z5-Z8");
            Undo.RecordObject(temp.gameObject, "Port Z5-Z8");
            temp.gameObject.name = "Rest_Connector";
            pairs.Add(new Pair { src = rest, dst = temp, offset = Vector3.zero });
            log.AppendLine("Z3_Z5_Link: 임시 발판 → Rest_Connector (이름만 바꿈)");
            foreach (var n in new[] { "Split_Link", "A_Approach", "B_Approach" })
                Copy(Child(src, "Z4_LowPriority_Interchange/" + n), link, Vector3.zero);

            // 3. Z5 미로 (동쪽 통로 제외)
            var maze = Copy(Child(src, "Z5_Cooperative_Maze"), dst, Z5Offset);
            var side = maze.Find("Z5_Side_Entry_Connection");
            int before = pairs.Count;
            pairs.RemoveAll(p => p.dst == side || p.dst.IsChildOf(side));
            Undo.DestroyObjectImmediate(side.gameObject);
            log.AppendLine("Z5_Cooperative_Maze: 동쪽 통로 제외 (" + (before - pairs.Count) + "개)");

            // 4. Z6
            Copy(Child(src, "Z6_Playable_ChainChasm"), dst, LateOffset);
            CopyActiveChildren(Child(src, "Z6_Lava_IronSwings"), dst, LateOffset, null);
            // 5. Z7 (켜진 자식만: 기획자가 끈 옛 계단·대피 홈·벽은 옮기지 않는다)
            CopyActiveChildren(Child(src, "Z7_Narrowing_Roller_Ascent"), dst, LateOffset, null);
            // 6. Z8 (라벨 제외, 꺼진 Magic_Stone_Proxy는 옮김)
            CopyChildren(Child(src, "Z8_Reunion_CrystalHall"), dst, LateOffset, t => !t.name.StartsWith("Label_"));

            // 7. 장식 레이어
            var sp = Child(src, "Dungeon_Spatial_Pass");
            var dp = Child(dst, "Dungeon_Spatial_Pass");
            var sWall = Child(sp, "Wall_Masonry");
            var dWall = Group(dp, "Wall_Masonry", sWall);
            int walls = 0;
            foreach (Transform c in sWall)
            {
                if (!c.gameObject.activeSelf) continue;
                // 그룹 자신의 원점(0,0,0)은 빼고 실제 돌(자손)의 위치로 판단한다
                var parts = c.GetComponentsInChildren<Transform>(true).Where(t => t != c).ToArray();
                if (parts.Length == 0) continue;
                float minZ = parts.Min(t => t.position.z);
                if (minZ <= 169) continue; // Z0~Z3·옛 Z5 자리(z 130~168) 외벽은 옮기지 않는다
                if (parts.Any(t => t.position.z <= 169)) throw new System.Exception("구역이 섞인 외벽 그룹: " + c.name);
                Copy(c, dWall, LateOffset); walls++;
            }
            log.AppendLine("Wall_Masonry: z>169 그룹 " + walls + "개");

            var sFloor = Child(sp, "Floor_Masonry");
            var dFloor = Group(dp, "Floor_Masonry", sFloor);
            foreach (var n in LateFlagstones) Copy(Child(sFloor, n), dFloor, LateOffset);
            foreach (var n in LinkFlagstones) Copy(Child(sFloor, n), dFloor, Vector3.zero);

            var sanctum = Child(sp, "Z8_Crystal_Sanctum");
            Copy(sanctum, dp, LateOffset);

            var sFinal = Child(sp, "Final_Spatial_Adjustments");
            var dFinal = Group(dp, "Final_Spatial_Adjustments", sFinal);
            foreach (Transform c in sFinal) if (c.name == "UpperSanctum_Wall") Copy(c, dFinal, LateOffset);

            var sCeil = Child(sp, "Ceilings_HideForTopView");
            var dCeil = Group(dp, "Ceilings_HideForTopView", sCeil);
            int ceil = 0;
            foreach (Transform c in sCeil) if (c.gameObject.activeSelf && c.position.z > 169) { Copy(c, dCeil, LateOffset); ceil++; }
            log.AppendLine("Ceilings_HideForTopView: z>169 " + ceil + "개");

            // 8. 대조 (원본 + 오프셋)
            string verify = Verify();

            // 9. 기획자 스크립트 떼기, 재질 사본으로 바꾸기
            string strip = StripDesignerScripts();
            string remap = RemapDesignerAssets();

            EditorSceneManager.CloseScene(design, true); // 저장하지 않고 닫음
            EditorSceneManager.MarkSceneDirty(play);
            log.AppendLine(verify).AppendLine(strip).AppendLine(remap);
            log.AppendLine("복제 루트 " + copies.Count + "개, 대조 오브젝트 " + pairs.Count + "개. 저장은 Save()로 따로 한다.");
            return log.ToString();
        }

        static void CopyActiveChildren(Transform src, Transform dstRoot, Vector3 offset, System.Func<Transform, bool> extra)
        {
            CopyChildren(src, dstRoot, offset, t => t.gameObject.activeSelf && (extra == null || extra(t)));
        }

        static void CopyChildren(Transform src, Transform dstRoot, Vector3 offset, System.Func<Transform, bool> include)
        {
            // 루트는 빈 그룹으로 만들고(원본과 같은 위치 + offset), 고른 자식만 복제한다
            var g = new GameObject(src.name);
            Undo.RegisterCreatedObjectUndo(g, "Port Z5-Z8");
            g.transform.SetParent(dstRoot, false);
            g.transform.SetPositionAndRotation(src.position + offset, src.rotation);
            g.transform.localScale = src.localScale;
            g.SetActive(src.gameObject.activeSelf);
            pairs.Add(new Pair { src = src, dst = g.transform, offset = offset });
            int n = 0, skipped = 0;
            foreach (Transform c in src)
            {
                if (include(c)) { Copy(c, g.transform, offset); n++; }
                else skipped++;
            }
            log.AppendLine(src.name + ": 자식 " + n + "개 옮김, " + skipped + "개 제외");
        }

        static string Verify()
        {
            int bad = 0; var sb = new StringBuilder();
            foreach (var p in pairs)
            {
                var dp = p.dst.position - p.offset - p.src.position;
                float ang = Quaternion.Angle(p.dst.rotation, p.src.rotation);
                var ds = p.dst.lossyScale - p.src.lossyScale;
                bool ok = dp.magnitude < 1e-3f && ang < 0.01f && ds.magnitude < 1e-3f
                          && p.dst.gameObject.activeSelf == p.src.gameObject.activeSelf
                          && (p.dst.name == p.src.name || (p.src.name == "Rest_Connector"));
                if (!ok) { bad++; if (bad <= 20) sb.AppendLine("  불일치: " + Path(p.src) + " d=" + dp + " ang=" + ang + " ds=" + ds); }
            }
            return "대조: " + pairs.Count + "개 중 불일치 " + bad + "개\n" + sb;
        }

        static string StripDesignerScripts()
        {
            var removed = new Dictionary<string, int>();
            foreach (var root in copies.Where(c => c != null))
                foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    var script = MonoScript.FromMonoBehaviour(mb);
                    var path = script ? AssetDatabase.GetAssetPath(script) : "";
                    if (!DesignerFolders.Any(f => path.StartsWith(f))) continue;
                    var key = mb.GetType().Name;
                    removed[key] = removed.TryGetValue(key, out var k) ? k + 1 : 1;
                    Undo.DestroyObjectImmediate(mb);
                }
            return "기획자 스크립트 제거: " + string.Join(", ", removed.Select(kv => kv.Key + "×" + kv.Value));
        }

        // 기획자 폴더 에셋(재질·메시·물리 재질)을 우리 폴더로 복사하고, 복제한 오브젝트의 참조를 사본으로 바꾼다
        static string RemapDesignerAssets()
        {
            var map = new Dictionary<string, Object>();
            var sb = new StringBuilder();
            foreach (var folder in DesignerFolders)
            {
                string zone = folder.TrimEnd('/').Split('_').Last(); // Z5/Z6/Z7
                string dstFolder = CopyRoot + "/" + zone;
                EnsureFolder(dstFolder);
                foreach (var guid in AssetDatabase.FindAssets("", new[] { folder.TrimEnd('/') }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (AssetDatabase.IsValidFolder(path) || path.Contains("/Editor/")) continue;
                    var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                    if (ext == ".cs" || ext == ".md") continue;
                    var target = dstFolder + "/" + System.IO.Path.GetFileName(path);
                    if (AssetDatabase.LoadMainAssetAtPath(target) == null && !AssetDatabase.CopyAsset(path, target))
                        throw new System.Exception("복사 실패: " + path);
                    map[path] = AssetDatabase.LoadMainAssetAtPath(target);
                    sb.Append(System.IO.Path.GetFileName(target)).Append(' ');
                }
            }
            AssetDatabase.SaveAssets();

            int changed = 0;
            var other = new Dictionary<string, int>();
            foreach (var root in copies.Where(c => c != null))
                foreach (var comp in root.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null) continue;
                    var so = new SerializedObject(comp);
                    var it = so.GetIterator();
                    bool dirty = false;
                    while (it.Next(true))
                    {
                        if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                        var path = AssetDatabase.GetAssetPath(it.objectReferenceValue);
                        if (string.IsNullOrEmpty(path)) continue;
                        if (map.TryGetValue(path, out var copy))
                        {
                            // 메인 에셋이 아닌 하위 에셋이면 같은 이름의 하위 에셋을 찾는다
                            Object rep = copy;
                            if (!AssetDatabase.IsMainAsset(it.objectReferenceValue))
                                rep = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(copy)).FirstOrDefault(a => a.name == it.objectReferenceValue.name && a.GetType() == it.objectReferenceValue.GetType());
                            if (rep == null) throw new System.Exception("하위 에셋 대응 없음: " + path);
                            Undo.RecordObject(comp, "Port Z5-Z8");
                            it.objectReferenceValue = rep; dirty = true; changed++;
                        }
                        else if (path.StartsWith("Assets/") && !path.StartsWith("Assets/04_Resources") && !path.StartsWith("Assets/02_Prefabs"))
                        {
                            var top = string.Join("/", path.Split('/').Take(2));
                            other[top] = other.TryGetValue(top, out var k) ? k + 1 : 1;
                        }
                    }
                    if (dirty) so.ApplyModifiedPropertiesWithoutUndo();
                }
            return "에셋 복사: " + sb + "\n참조 교체 " + changed + "곳. 그 밖의 폴더 참조: " + string.Join(", ", other.Select(kv => kv.Key + "×" + kv.Value));
        }

        static void EnsureFolder(string path)
        {
            var parts = path.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        static string Path(Transform t) { var s = t.name; while (t.parent) { t = t.parent; s = t.name + "/" + s; } return s; }

        public static string Save()
        {
            var play = SceneManager.GetSceneByPath(PlayPath);
            if (!play.IsValid() || !play.isLoaded) throw new System.Exception("게임 씬이 열려 있지 않다");
            EditorSceneManager.SaveScene(play);
            return "저장: " + PlayPath;
        }
    }
}
#endif
