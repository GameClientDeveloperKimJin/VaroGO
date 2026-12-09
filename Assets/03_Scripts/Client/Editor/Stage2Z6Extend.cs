using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // 2026-12-09 Z6 확장 (로드맵 12번, 한 번만 실행): 그네 6 → 9개, 발판 1.3배, 톱날 3개.
    // 6번 그네 뒤(z 279.5)부터 있는 것(출구 발판·Z7·Z8·소품·조명)을 전부 (0, +1.35, +14.4) 옮기고, 걸쳐 있는 Z6 벽·용암은 늘린다.
    // Z6 벽·천장 겉모습(Stage2_Dress/Z6, CeilingFill, Fill_Enclosure)은 옮기지 않는다 → 실행 뒤 Stage2Dresser.Dress("Z6")·FillCeilings()로 다시 만든다.
    public static class Stage2Z6Extend
    {
        const string RootName = "Stage02_Rough_20261127";
        const string ScenePath = "Assets/01_Scenes/PlayScene_Stage2.unity";
        const float Cut = Stage2GimmickSetup.Z6Cut;
        static Vector3 Shift => Stage2GimmickSetup.Z6Shift;
        const float SwingPitch = 4.8f, SwingRise = 0.45f, DeckScale = 1.3f;

        // 통째로 옮기는 묶음 (안에 원점에 있는 꺼진 물건이 섞여 있어 하나씩 판단하면 안 된다)
        static readonly string[] Whole =
        {
            "Z7_Narrowing_Roller_Ascent", "Z8_Reunion_CrystalHall", "Stage2_Dress/Z7", "Stage2_Dress/Z8", "Dungeon_Spatial_Pass/Z8_Crystal_Sanctum",
        };
        // 나중에 다시 만드는 겉모습 (건드리지 않는다)
        static readonly string[] Regenerated = { "Stage2_Dress/Z6", "Stage2_Dress/CeilingFill", "Dungeon_Spatial_Pass/Fill_Enclosure" };

        [MenuItem("VaroGO/Stage2/Z6 확장 (한 번만)")]
        static void Menu() => Debug.Log("[Stage2Z6Extend] " + Run());

        public static string Run()
        {
            if (Application.isPlaying) return "Play 중에는 안 됨";
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) return "PlayScene_Stage2를 열어야 함";
            var root = GameObject.Find(RootName)?.transform;
            if (root == null) return RootName + " 없음";
            var ledge = root.Find("Z6_Lava_IronSwings/Exit_Ledge");
            if (ledge == null) return "Exit_Ledge 없음";
            if (Mathf.Abs(ledge.position.z - 286f) > 0.05f) return "이미 옮겨졌음 (Exit_Ledge z " + ledge.position.z.ToString("F1") + ") — 다시 실행하지 않는다";
            var chasm = root.Find("Z6_Playable_ChainChasm");
            var swings6 = root.Find("Z6_Lava_IronSwings");
            var log = new StringBuilder("Z6 확장\n");

            // ---- 1) 뒤쪽 옮기기 ----
            var whole = new HashSet<Transform>(Whole.Select(p => root.Find(p)).Where(t => t != null));
            var regen = new HashSet<Transform>(Regenerated.Select(p => root.Find(p)).Where(t => t != null));
            if (whole.Count != Whole.Length) return "통째로 옮길 묶음을 못 찾음: " + string.Join(", ", Whole.Where(p => root.Find(p) == null));
            int moved = 0;
            var unknown = new List<string>();
            foreach (var t in whole) { Move(t); moved++; log.AppendLine("  통째 이동: " + t.name); }
            var stack = new Stack<Transform>();
            foreach (var r in scene.GetRootGameObjects()) stack.Push(r.transform);
            while (stack.Count > 0)
            {
                var t = stack.Pop();
                if (whole.Contains(t) || regen.Contains(t)) continue;
                if (t.name.StartsWith("Ceiling_Fill_")) continue; // FillCeilings가 다시 만든다
                // Z6 안에서 자리를 지키는 것: 그네·예전 줄(꺼짐)·버팀벽
                if (t.parent == chasm && (t.name.StartsWith("IronSwing_") || t.name.StartsWith("Chain_"))) continue;
                if (t.parent == swings6 && t.name == "Buttress") continue;
                if (Stretch(t, log)) continue;
                if (!TryBounds(t, out var b))
                {
                    if (t.childCount == 0) { if (t.position.z >= Cut && t != root) { Move(t); moved++; log.AppendLine("  이동(빈 것): " + Path(t)); } }
                    else foreach (Transform ch in t) stack.Push(ch);
                    continue;
                }
                if (b.min.z >= Cut) { Move(t); moved++; continue; }
                if (b.max.z <= Cut) continue;
                bool own = t.GetComponent<Renderer>() != null || t.GetComponent<Collider>() != null || t.GetComponent<Light>() != null;
                if (t.childCount > 0 && !own) { foreach (Transform ch in t) stack.Push(ch); continue; }
                unknown.Add(Path(t) + " z " + b.min.z.ToString("F1") + "~" + b.max.z.ToString("F1"));
            }
            log.AppendLine("  이동 " + moved + "개");

            // ---- 2) 발판 1.3배 + 새 그네 3개 ----
            var s6 = chasm.Find("IronSwing_6"); var w6 = chasm.Find("Central_Wire_IronSwing_6");
            var beam6 = chasm.Cast<Transform>().Where(c => c.name == "Overhead_Anchor_Beam").OrderBy(c => c.position.z).Last();
            var s1 = chasm.Find("IronSwing_1");
            for (int i = 7; i <= 9; i++)
            {
                var pos = new Vector3(i % 2 == 1 ? -1f : 1f, s1.position.y + SwingRise * (i - 1), s1.position.z + SwingPitch * (i - 1));
                var s = Clone(s6, "IronSwing_" + i, pos);
                var w = Clone(w6, "Central_Wire_IronSwing_" + i, w6.position);
                float top = pos.y + s.lossyScale.y * 0.5f, len = 17f - top;
                w.position = new Vector3(pos.x, (top + 17f) * 0.5f, pos.z);
                w.localScale = new Vector3(w.localScale.x, len * 0.5f, w.localScale.z);
                Clone(beam6, "Overhead_Anchor_Beam", new Vector3(beam6.position.x, beam6.position.y, pos.z));
            }
            for (int i = 1; i <= 9; i++)
            {
                var s = chasm.Find("IronSwing_" + i);
                Undo.RecordObject(s, "Z6 extend");
                var sc = s.localScale;
                s.localScale = new Vector3(2.6f * DeckScale, sc.y, 2.4f * DeckScale);
            }
            log.AppendLine("  그네 9개, 발판 " + (2.6f * DeckScale).ToString("F2") + " × " + (2.4f * DeckScale).ToString("F2"));

            // ---- 3) 톱날 3번 (8번 그네 앞) ----
            var saw2 = chasm.Find("Moving_Saw_2");
            var rail2 = chasm.Cast<Transform>().Where(c => c.name == "Saw_Travel_Rail").OrderBy(c => c.position.z).Last();
            float sawZ = s1.position.z + SwingPitch * 7 - 2.5f, sawY = s1.position.y + SwingRise * 7 + 0.1f;
            Clone(saw2, "Moving_Saw_3", new Vector3(saw2.position.x, sawY, sawZ));
            Clone(rail2, "Saw_Travel_Rail", new Vector3(rail2.position.x, sawY + (rail2.position.y - saw2.position.y), sawZ));
            log.AppendLine("  톱날 3번 z " + sawZ.ToString("F1") + " y " + sawY.ToString("F2"));

            // ---- 4) 용암 빛·버팀벽·채움 빛 ----
            var glow = chasm.Cast<Transform>().Where(c => c.name == "Lava_Glow").OrderBy(c => c.position.z).ToList();
            if (glow.Count > 0)
            {
                Clone(glow[glow.Count - 1], "Lava_Glow", new Vector3(-8f, 4f, 286f));
                Clone(glow[glow.Count - 1], "Lava_Glow", new Vector3(8f, 4f, 294f));
            }
            foreach (var bt in swings6.Cast<Transform>().Where(c => c.name == "Buttress" && Mathf.Abs(c.position.z - 290f) < 0.1f).ToList())
                Clone(bt, "Buttress", new Vector3(bt.position.x, bt.position.y, 298f));
            var lights = root.Find("Stage2_Dress/Lighting_Z5Z8");
            if (lights != null)
            {
                CloneLight(lights, "Z6_Lava_Fill", new[] { 285f, 296f });
                CloneLight(lights, "Z6_Swing_Fill", new[] { 280f, 288f });
            }

            // ---- 5) 월드 좌표가 든 값 ----
            var dc = Object.FindAnyObjectByType<DebrisCourse>(FindObjectsInactive.Include);
            if (dc != null)
            {
                var so = new SerializedObject(dc);
                foreach (var n in new[] { "activeZ", "pitZ" }) { var p = so.FindProperty(n); p.vector2Value += new Vector2(Shift.z, Shift.z); }
                foreach (var n in new[] { "spawnZ", "despawnZ" }) so.FindProperty(n).floatValue += Shift.z;
                foreach (var n in new[] { "spawnBaseY", "warningY", "despawnY" }) so.FindProperty(n).floatValue += Shift.y;
                so.ApplyModifiedProperties();
                log.AppendLine("  롤러 코스 값 옮김");
            }
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (mb == null || mb.GetType().Name != "ZoneVolume") continue;
                var so = new SerializedObject(mb); var p = so.FindProperty("area"); if (p == null) continue;
                var a = p.boundsValue;
                if (a.min.z >= Cut) a.center += Shift;                                     // Z7·Z8
                else if (a.max.z > Cut) a.SetMinMax(a.min, a.max + new Vector3(0, 0, Shift.z)); // Z6
                else continue;
                p.boundsValue = a; so.ApplyModifiedProperties();
                log.AppendLine("  구역 볼륨 " + mb.name + " z " + a.min.z.ToString("F1") + "~" + a.max.z.ToString("F1"));
            }

            // ---- 6) 다시 연결·겉모습 ----
            log.Append(Stage2GimmickSetup.SetupZ6());
            LateDress("DressChains", root, log);
            LateDress("DressVarco", root, log);
            LateDress("DressLava", root, log);
            // 움직이는 물체의 겉모습에 Static이 있으면 빌드에서 겉모습만 제자리에 남는다
            int unstatic = 0;
            foreach (var t in chasm.GetComponentsInChildren<Transform>(true))
            {
                if (t.GetComponentInParent<IronSwing>(true) == null && t.GetComponentInParent<RailSaw>(true) == null && !t.name.StartsWith("ChainLinks_")) continue;
                foreach (var k in t.GetComponentsInChildren<Transform>(true))
                    if (GameObjectUtility.GetStaticEditorFlags(k.gameObject) != 0) { GameObjectUtility.SetStaticEditorFlags(k.gameObject, 0); unstatic++; }
            }
            log.AppendLine("  움직이는 겉모습 Static 해제 " + unstatic);

            log.AppendLine(unknown.Count == 0 ? "  판단 못 한 것 없음" : "  판단 못 한 것 " + unknown.Count + ":\n    " + string.Join("\n    ", unknown));
            EditorSceneManager.MarkSceneDirty(scene);
            return log.ToString();
        }

        static void Move(Transform t)
        {
            Undo.RecordObject(t, "Z6 extend");
            t.position += Shift;
        }

        // 걸쳐 있는 Z6 벽·용암: 뒤쪽으로 14.4m 늘린다
        static bool Stretch(Transform t, StringBuilder log)
        {
            if (t.name != "Boundary_West" && t.name != "Boundary_East" && t.name != "Lava_Death_Surface" && t.name != "Lava_KillZone") return false;
            if (t.parent == null || (t.parent.name != "Z6_Lava_IronSwings" && t.parent.name != "Z6_Playable_ChainChasm")) return false;
            Undo.RecordObject(t, "Z6 extend");
            float dz = Shift.z;
            var box = t.GetComponent<BoxCollider>();
            if (t.GetComponent<MeshFilter>() == null && box != null)
            {
                // 크기를 충돌 상자로 정한 것 (KillZone)
                Undo.RecordObject(box, "Z6 extend");
                box.size = new Vector3(box.size.x, box.size.y, box.size.z + dz / Mathf.Max(0.0001f, t.lossyScale.z));
            }
            else t.localScale = new Vector3(t.localScale.x, t.localScale.y, t.localScale.z + dz);
            t.position += new Vector3(0f, 0f, dz * 0.5f);
            log.AppendLine("  늘림: " + t.name);
            return true;
        }

        static bool TryBounds(Transform t, out Bounds b)
        {
            bool has = false; var acc = new Bounds();
            void Add(Bounds x) { if (!has) { acc = x; has = true; } else acc.Encapsulate(x); }
            foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                Add(r is ParticleSystemRenderer || r.bounds.size == Vector3.zero ? new Bounds(r.transform.position, Vector3.zero) : r.bounds);
            foreach (var c in t.GetComponentsInChildren<Collider>(true))
                Add(c.bounds.size == Vector3.zero ? new Bounds(c.transform.position, Vector3.zero) : c.bounds);
            foreach (var l in t.GetComponentsInChildren<Light>(true)) if (l.type != LightType.Directional) Add(new Bounds(l.transform.position, Vector3.zero));
            foreach (var p in t.GetComponentsInChildren<ReflectionProbe>(true)) Add(new Bounds(p.transform.position, Vector3.zero));
            foreach (var a in t.GetComponentsInChildren<AudioSource>(true)) Add(new Bounds(a.transform.position, Vector3.zero));
            b = acc;
            return has;
        }

        static Transform Clone(Transform src, string name, Vector3 pos)
        {
            var go = Object.Instantiate(src.gameObject, src.parent);
            Undo.RegisterCreatedObjectUndo(go, "Z6 extend");
            go.name = name;
            go.transform.position = pos;
            return go.transform;
        }

        static void CloneLight(Transform group, string name, float[] zs)
        {
            var src = group.Cast<Transform>().Where(c => c.name == name).OrderBy(c => c.position.z).LastOrDefault();
            if (src == null) return;
            foreach (var z in zs) Clone(src, name, new Vector3(src.position.x, src.position.y, z));
        }

        // Stage2LateDresser의 부분 꾸미기 (private) — 그네·톱 겉모습과 사슬 고리, 용암 거품을 새 크기·개수에 맞춘다
        static void LateDress(string method, Transform root, StringBuilder log)
        {
            var ty = typeof(Stage2LateDresser);
            var logField = ty.GetField("log", BindingFlags.Static | BindingFlags.NonPublic);
            var m = ty.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic);
            if (m == null || logField == null) { log.AppendLine("  " + method + " 없음"); return; }
            var sb = new StringBuilder();
            logField.SetValue(null, sb);
            m.Invoke(null, new object[] { root });
            log.Append("  " + sb.ToString().Replace("\n", "\n  ").TrimEnd(' '));
        }

        static string Path(Transform t)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x.name != RootName; x = x.parent) parts.Insert(0, x.name);
            return string.Join("/", parts);
        }
    }
}
