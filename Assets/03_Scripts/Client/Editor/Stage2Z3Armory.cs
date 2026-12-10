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
    /// <summary>
    /// Stage2 Z3 창고 기믹 재구현 (로드맵 13번, 2026-12-09): 밀기 상자 → 들어 나르는 상자 + 방패 + 불화살 + 2층 문.
    /// 메뉴 "VaroGO/Stage2/Z3 방패·화살 만들기"를 다시 돌려도 같은 결과 (좌표는 아래 표가 기준. 씬에서 손으로 바꾼 값은 표에도 적는다).
    /// - Z3_ShieldArrows (씬 NetworkObject 루트): Z3Armory + 상태, 쌓는 칸 3, 꽂는 곳, 2층 문, 발사대 12 + 지휘(22번)
    /// - Z3_CarryItems: 상자 3·방패 2 (물건마다 NetworkObject + NetworkTransform — 중첩 금지라 따로 묶음)
    /// - 옛 밀기 상자(Z3_Warehouse_Puzzle/Push_Crates)는 지운다
    /// </summary>
    public static partial class Stage2Z3Armory
    {
        const string LogicName = "Z3_ShieldArrows";
        const string ItemsName = "Z3_CarryItems";
        const float Floor = 6f;          // 1층 바닥 윗면
        const float ArrowY = 7.2f;       // 화살 높이 (바닥 + 1.2)
        // 2026-12-10 팀 테스트: 폭·깊이 0.8배(1.4 → 1.12), 높이는 그대로(쌓아서 받침대 오르는 높이 유지, 사용자 결정)
        static readonly Vector3 CrateSize = new Vector3(1.12f, 1.3f, 1.12f);
        const float CrateSpeed = 0.4f; // 든 동안 걷기 배율
        static readonly Vector3 CrateHandOffset = new Vector3(0f, 0.02f, 0.05f); // 밑을 받쳐 들기 (CarryCrate.handOffset 설명 참고)
        // VARCO 방패(Z3_Shield, 폭:높이:두께 = 0.52:1:0.12) 비율에 맞춘 크기. 충돌(줍기)도 같은 크기. 화살 막는 판은 CarryShield.plateSize(1.4×2.0)로 따로
        // 2026-12-09: 들었을 때 키 1.8m 캐릭터를 다 가리도록 0.65×1.25 → 1.0×1.95
        // 2026-12-09 팀 테스트로 2/3(0.67×1.3)로 줄였다가 2026-12-10 원래 크기로 되돌림 (팀 피드백). 엎드리면 방패를 숨겨(CarryShield) 머리 뚫림을 없앤다
        static readonly Vector3 ShieldSize = new Vector3(1.0f, 1.95f, 0.23f);
        // VARCO 발사대(Z3_ArrowLauncher, 0.79:1:1) 높이. 뒤판은 벽 속으로 들어가고 포구가 발사 위치보다 0.1m 앞에 오게 둔다
        const float LauncherHeight = 1.1f;

        // 상자 놓는 구역 (2026-12-09 마인크래프트식 미리보기로 변경, 옛 칸 3개 대신): 받침대(Climb_Base, x -58~-52 · z 103.5~108.2 · 윗면 10) 바로 앞.
        // 이 안에서 상자를 들면 몸 앞 놓일 자리가 반투명으로 보이고 G로 놓는다
        static readonly Bounds PlaceZone = new Bounds(new Vector3(-55f, Floor + 2.25f, 100.75f), new Vector3(10f, 4.5f, 5.5f));
        // 상자 처음 자리 (화살 길을 건너 날라야 하는 곳)
        static readonly Vector3[] CrateStarts =
        {
            new Vector3(-75f, Floor + 0.65f, 78f),
            new Vector3(-71f, Floor + 0.65f, 95f),
            new Vector3(-40f, Floor + 0.65f, 76f),
            // 2026-12-10: 여분 3개 (화살 길 서 z101.4·남 x-44·동 z80·북 x-68을 피함)
            new Vector3(-79f, Floor + 0.65f, 90f),
            new Vector3(-50f, Floor + 0.65f, 90f),
            new Vector3(-60f, Floor + 0.65f, 74f),
        };
        // 방패 처음 자리: Z3 입구 스폰(-36, 6.2, 98) 옆 바닥에 눕혀 둔다
        static readonly Vector3[] ShieldStarts =
        {
            new Vector3(-39f, Floor + 0.13f, 96.0f), // 바닥에 눕힘: 두께 절반(0.115) + 여유 (방패 1.0×1.95m, 2026-12-10 원래 크기)
            new Vector3(-39f, Floor + 0.13f, 98.9f),
        };
        // 발사대 (22번 개편 2026-12-10: 층마다 6개, Z3ArrowDirector가 사람을 노려 쏜다). 번호 = 표 순서.
        // 위치는 벽 안쪽 면에서 0.6m 앞, 방향 = 벽 정면(조준은 여기서 좌우 ±80°·위아래 ±40°). range·phase는 지휘 없이 쓸 때(낱개 프리팹)만 쓰인다
        const float UpperArrowY = 14.4f; // 2층 바닥(13.2) + 1.2
        static readonly (string name, int floor, Vector3 pos, Vector3 dir, float range, float phase)[] Launchers =
        {
            ("Launcher_West",   0, new Vector3(-82.4f, ArrowY, 101.4f), Vector3.right,   50.8f, 0f),
            ("Launcher_South",  0, new Vector3(-44f,   ArrowY, 72.6f),  Vector3.forward, 36.6f, 4.5f),
            ("Launcher_East",   0, new Vector3(-31.6f, ArrowY, 80f),    Vector3.left,    50.8f, 3f),
            ("Launcher_North",  0, new Vector3(-68f,   ArrowY, 109.4f), Vector3.back,    36.6f, 1.5f),
            ("Launcher_West2",  0, new Vector3(-82.4f, ArrowY, 84f),    Vector3.right,   50.8f, 0f),
            ("Launcher_South2", 0, new Vector3(-68f,   ArrowY, 72.6f),  Vector3.forward, 36.6f, 0f),
            // 2층: 북벽 선반 사이 2 (복도·전시실), 동벽, 칸막이 A 동쪽 면, 기어 나오는 벽 북쪽 면, 북쪽 복도 서벽(방패 꽂는 홈 쪽)
            ("Upper_North_W",   1, new Vector3(-65f,   UpperArrowY, 131.4f), Vector3.back,    20f, 0f),
            ("Upper_North_E",   1, new Vector3(-47f,   UpperArrowY, 131.4f), Vector3.back,    20f, 0f),
            ("Upper_East",      1, new Vector3(-31.6f, UpperArrowY, 126f),   Vector3.left,    30f, 0f),
            ("Upper_Partition", 1, new Vector3(-60.9f, UpperArrowY, 114f),   Vector3.right,   29f, 0f),
            ("Upper_South",     1, new Vector3(-45f,   UpperArrowY, 111.1f), Vector3.forward, 20f, 0f),
            ("Upper_West",      1, new Vector3(-82.4f, UpperArrowY, 128f),   Vector3.right,   20f, 0f),
        };
        // 지휘가 노리는 층 구역 (발 위치 기준) / 노리지 않는 곳
        static readonly Bounds[] ArrowFloorAreas =
        {
            new Bounds(new Vector3(-57f, 8.75f, 91f), new Vector3(52f, 7.5f, 38f)),    // 1층 x -83~-31 · y 5~12.5 · z 72~110
            new Bounds(new Vector3(-57f, 15.75f, 121f), new Vector3(52f, 6.5f, 22f)),  // 2층 x -83~-31 · y 12.5~19 · z 110~132
        };
        static readonly Bounds[] ArrowSafeAreas =
        {
            new Bounds(new Vector3(-55f, 11f, 105.85f), new Vector3(6f, 3f, 4.7f)),    // 받침대 위 (사용자 결정: 여기만 안전)
            new Bounds(new Vector3(-35.5f, 7f, 98f), new Vector3(9f, 4f, 6f)),         // 입구 부활 칸 + 방패 놓인 곳
        };
        // 받침대 위: 노리는 듯 머리 옆 2m로 빗나가게 (22번 후속 2026-12-10)
        static readonly Bounds[] ArrowNearMissAreas = { new Bounds(new Vector3(-55f, 11f, 105.85f), new Vector3(6f, 3f, 4.7f)) };
        const float ArrowRestSeconds = 1.5f; // 사용자 결정 2026-12-10 후속: 0.5 → 1.5 (그 사이 분위기 화살 2~3발)
        // 2층 밧줄 방 입구 문. 2026-12-09 사용자 결정: 밧줄을 남쪽 방(칸막이 A·B 안쪽, x -83~-62.5 · z 110~123)으로 옮기고
        // 문은 그 방 입구(칸막이 B 동쪽 끝 x -66 ~ 칸막이 A x -62.5, z 123)에 단다. 예전 자리(x -62, z 124~130)는 열어 둔다.
        // 문짝 폭은 로컬 x, 두께는 로컬 z. 높이는 칸막이(윗면 19.2)와 같게 6m
        static readonly Vector3 DoorPos = new Vector3(-64.25f, 13.2f, 123f);
        static readonly Vector3 DoorSize = new Vector3(3.7f, 6f, 0.5f);
        // 방 서쪽 틈 막기 (칸막이 B 서쪽 끝 x -82 ~ 서쪽 벽 안쪽 면 x -83, 칸막이와 같은 높이)
        static readonly Vector3 RoomSealCenter = new Vector3(-82.45f, 16.2f, 123f);
        static readonly Vector3 RoomSealSize = new Vector3(1.3f, 6f, 1f);
        // 밧줄 뭉치(Rope_Pickup)를 둘 자리: 방 안쪽 깊은 곳
        static readonly Vector3 RopePickupPos = new Vector3(-76f, 13.7f, 115.5f);
        // 문 북쪽 끝 ~ 북벽 사이(선반 뒤 0.7m 틈·선반 위)를 막는 고정 벽 (겉모습 없음)
        static readonly Vector3 FillerCenter = new Vector3(-62f, 16.2f, 131.125f);
        static readonly Vector3 FillerSize = new Vector3(0.5f, 6f, 1.75f);
        // 방패 꽂는 홈: 문 바로 앞(북쪽) 바닥 (2026-12-09 사용자 결정: 벽 받침 → 바닥 홈).
        // Shield_Socket = 꽂힌 방패의 가운데 자리(홈에 SocketSink만큼 묻혀 똑바로 섬, 바깥 면이 북쪽). 홈 겉모습은 그 아래 바닥에 붙인다
        const float UpperFloorTop = 13.2f;
        const float SocketSink = 0.25f;
        static readonly Vector3 SocketFloor = new Vector3(-64.25f, UpperFloorTop, 124.7f);
        static Vector3 SocketPos => SocketFloor + Vector3.up * (ShieldSize.y * 0.5f - SocketSink);

        const string CratePath = "Assets/04_Resources/Map/TriForge Assets/Fantasy Worlds - Forest/Prefabs/Doodads/P_FW01_Crate_A_02.prefab";
        const string DoorVisualPath = "Assets/04_Resources/Model/Z8_GateSlab/Z8_GateSlab_Visual.prefab";
        // VARCO 모델 3종 (2026-12-09). 셋 다 모델 앞면이 -z라 y 180°로 돌려 넣는다
        const string ShieldVisualPath = "Assets/04_Resources/Model/Z3_Shield/Z3_Shield_Visual.prefab";
        const string LauncherVisualPath = "Assets/04_Resources/Model/Z3_ArrowLauncher/Z3_ArrowLauncher_Visual.prefab";
        const string ArrowVisualPath = "Assets/04_Resources/Model/Z3_FireArrow/Z3_FireArrow_Visual.prefab";
        const string MatFolder = "Assets/04_Resources/Material/Client/Z3Armory";
        const string ClientLevel = "Assets/02_Prefabs/Client/Level/";
        const string NetLevel = "Assets/02_Prefabs/Net/Level/";

        [MenuItem("VaroGO/Stage2/Z3 방패·화살 만들기")]
        static void BuildMenu() => Debug.Log(Build());

        [MenuItem("VaroGO/Stage2/Z3 방패·화살 프리팹 저장")]
        static void PrefabsMenu() => Debug.Log(MakePrefabs());

        static T Ensure<T>(GameObject go) where T : Component
        {
            var c = go.GetComponent<T>();
            return c != null ? c : Undo.AddComponent<T>(go);
        }

        static Transform Child(Transform parent, string name)
        {
            var t = parent.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Z3 armory");
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static void Clear(Transform t, string name)
        {
            var old = t.Find(name);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
        }

        static void NetRoot(GameObject go, bool moves)
        {
            var no = Ensure<NetworkObject>(go);
            Undo.RecordObject(no, "Z3 armory");
            no.Flags |= NetworkObjectFlags.MasterClientObject;
            no.Flags &= ~(NetworkObjectFlags.DestroyWhenStateAuthorityLeaves | NetworkObjectFlags.AllowStateAuthorityOverride);
            if (!moves) return;
            var nt = Ensure<NetworkTransform>(go);
            Undo.RecordObject(nt, "Z3 armory");
            // 클라 코드가 Unity 물리로 움직인다: 방장 화면 보간을 끈다 (밀기 상자·돌과 같은 설정)
            nt.ConfigFlags |= NetworkTransform.NetworkTransformFlags.DisableSharedModeInterpolation;
        }

        static Material Mat(string name, Color color, bool unlit, Color emission = default)
        {
            string path = MatFolder + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder("Assets/04_Resources/Material/Client", "Z3Armory");
                m = new Material(Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", color);
            if (emission != default) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", emission); }
            EditorUtility.SetDirty(m);
            return m;
        }

        // 상자 놓기 미리보기 재질: URP Unlit 반투명 (색은 Z3Armory가 _BaseColor로 바꾼다)
        static Material GhostMat()
        {
            var m = Mat("M_Z3_CrateGhost", new Color(1f, 1f, 1f, 0.35f), true);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }

        // 놓는 구역 바닥 표시: 얇은 테두리 4줄 (꽉 찬 판은 너무 눈에 띔). 받침대 쪽(북쪽) 변은 받침대 벽이라 생략
        static void ZoneMark(Transform root, Material mark)
        {
            Clear(root, "Place_Zone");
            var z = Child(root, "Place_Zone");
            const float w = 0.1f, h = 0.02f, y = Floor + 0.012f;
            Vector3 c = PlaceZone.center, e = PlaceZone.extents;
            Shape(PrimitiveType.Cube, z, "Edge_South", new Vector3(c.x, y, c.z - e.z + w * 0.5f), new Vector3(e.x * 2f, h, w), mark);
            Shape(PrimitiveType.Cube, z, "Edge_West", new Vector3(c.x - e.x + w * 0.5f, y, c.z), new Vector3(w, h, e.z * 2f), mark);
            Shape(PrimitiveType.Cube, z, "Edge_East", new Vector3(c.x + e.x - w * 0.5f, y, c.z), new Vector3(w, h, e.z * 2f), mark);
        }

        /// <summary>2026-12-09 상자 놓기 방식 변경만 씬에 적용 (옛 칸 삭제, 구역·미리보기 재질 연결). 다른 것은 건드리지 않는다</summary>
        [MenuItem("VaroGO/Stage2/Z3 상자 놓는 구역·미리보기 적용")]
        public static void ApplyPlaceZone()
        {
            var root = GameObject.Find(LogicName);
            if (root == null) { Debug.LogError("없음: " + LogicName + " (PlayScene_Stage2를 여세요)"); return; }
            var armory = root.GetComponent<Z3Armory>();
            var mark = Mat("M_Z3_SlotMark", new Color(0.55f, 0.42f, 0.22f), true);
            Clear(root.transform, "Stack_Slots");
            ZoneMark(root.transform, mark);
            var so = new SerializedObject(armory);
            so.FindProperty("placeZone").boundsValue = PlaceZone;
            so.FindProperty("ghostMaterial").objectReferenceValue = GhostMat();
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(root.scene);
            Debug.Log("[Z3] 상자 놓는 구역·미리보기 적용 완료");
        }

        // 기본 도형 겉모습 (VARCO 모델로 바꾸기 전). 충돌 없음
        static GameObject Shape(PrimitiveType type, Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(type);
            Undo.RegisterCreatedObjectUndo(go, "Z3 armory");
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        static void NoStaticNoCollider(GameObject go)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                foreach (var c in t.GetComponents<Collider>()) Object.DestroyImmediate(c);
            }
        }

        // 프리팹 겉모습을 상자 크기에 맞춰 넣는다 (바닥 기준 → 가운데 기준)
        static void FitVisual(Transform parent, string prefabPath, Vector3 size, Quaternion rot)
        {
            Clear(parent, "Visual");
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (src == null) throw new System.Exception("에셋 없음: " + prefabPath);
            var vis = (GameObject)PrefabUtility.InstantiatePrefab(src, parent);
            Undo.RegisterCreatedObjectUndo(vis, "Z3 armory");
            PrefabUtility.UnpackPrefabInstance(vis, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            vis.name = "Visual";
            NoStaticNoCollider(vis);
            vis.transform.localRotation = rot;
            vis.transform.localScale = Vector3.one;
            vis.transform.localPosition = Vector3.zero;
            var rs = vis.GetComponentsInChildren<Renderer>();
            Bounds b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            // 월드 크기를 로컬 축으로 (rot는 y 90° 배수만 쓴다)
            Vector3 world = Quaternion.Inverse(parent.rotation) * b.size;
            world = new Vector3(Mathf.Abs(world.x), Mathf.Abs(world.y), Mathf.Abs(world.z));
            Vector3 s = new Vector3(size.x / world.x, size.y / world.y, size.z / world.z);
            Vector3 visScale = Quaternion.Inverse(rot) * s;
            vis.transform.localScale = new Vector3(Mathf.Abs(visScale.x), Mathf.Abs(visScale.y), Mathf.Abs(visScale.z));
            rs = vis.GetComponentsInChildren<Renderer>();
            b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            vis.transform.position += parent.position - b.center;
        }

        // VARCO 불화살은 컨셉 그림처럼 비스듬히 누운 채로 만들어졌다(모델 xy 대각선).
        // 꼬리 끝 A·촉 끝 B(모델 좌표, 꼭짓점에서 잰 값)로 촉이 로컬 +z를 보게 세우고 길이 1m, 가운데를 원점에 둔다.
        static readonly Vector3 ArrowTail = new Vector3(0.501f, 0.886f, 0f), ArrowTip = new Vector3(-0.5f, 0.003f, -0.001f);
        const float ArrowLength = 1f;
        static void ArrowVisual(Transform arrow)
        {
            Clear(arrow, "Visual");
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(ArrowVisualPath);
            if (src == null) throw new System.Exception("에셋 없음: " + ArrowVisualPath);
            var vis = (GameObject)PrefabUtility.InstantiatePrefab(src, arrow);
            Undo.RegisterCreatedObjectUndo(vis, "Z3 armory");
            PrefabUtility.UnpackPrefabInstance(vis, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            vis.name = "Visual";
            NoStaticNoCollider(vis);
            var dir = ArrowTip - ArrowTail;
            var rot = Quaternion.FromToRotation(dir.normalized, Vector3.forward);
            float s = ArrowLength / dir.magnitude;
            vis.transform.localRotation = rot;
            vis.transform.localScale = Vector3.one * s;
            vis.transform.localPosition = -(rot * ((ArrowTail + ArrowTip) * 0.5f)) * s;
            foreach (var r in vis.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        [MenuItem("VaroGO/Stage2/Z3 상자 다시 만들기")]
        static void CratesMenu()
        {
            var items = GameObject.Find(ItemsName);
            var root = GameObject.Find(LogicName);
            if (items == null || root == null) { Debug.LogError("PlayScene_Stage2를 열고 Z3 방패·화살을 먼저 만드세요"); return; }
            var crates = BuildCrates(items.transform);
            var aso = new SerializedObject(root.GetComponent<Z3Armory>());
            var cp = aso.FindProperty("crates"); cp.arraySize = crates.Count;
            for (int i = 0; i < crates.Count; i++) cp.GetArrayElementAtIndex(i).objectReferenceValue = crates[i];
            aso.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(items.scene);
            Debug.Log($"Z3 상자 다시 만들기: {crates.Count}개, 크기 {CrateSize}");
        }

        // 상자 (2026-12-10 로드맵 21번: 6개·폭 0.8배·느리게). 처음 자리·크기·겉모습·네트워크 칸을 맞춘다
        static List<CarryCrate> BuildCrates(Transform items)
        {
            var crates = new List<CarryCrate>();
            for (int i = 0; i < CrateStarts.Length; i++)
            {
                var t = Child(items, "Crate_" + i);
                t.SetPositionAndRotation(CrateStarts[i], Quaternion.identity);
                var box = Ensure<BoxCollider>(t.gameObject);
                box.size = CrateSize; box.center = Vector3.zero;
                var rb = Ensure<Rigidbody>(t.gameObject);
                rb.mass = 20f;
                Ensure<LocalCarryState>(t.gameObject);
                Ensure<VaroGO.Net.NetCarryState>(t.gameObject);
                var crate = Ensure<CarryCrate>(t.gameObject);
                var so = new SerializedObject(crate);
                so.FindProperty("speedMultiplier").floatValue = CrateSpeed;
                so.FindProperty("handOffset").vector3Value = CrateHandOffset;
                so.FindProperty("holdGap").floatValue = 0.13f;
                so.FindProperty("bodyClear").floatValue = 0.3f;   // 몸 가운데에서 상자 몸 쪽 면까지 최소 (2026-12-10 Fable 검수)
                so.FindProperty("chestClear").floatValue = 0.28f; // 가슴 뼈에서 최소 (달릴 때 얼굴과 띄움)
                so.ApplyModifiedProperties();
                crates.Add(crate);
                NetRoot(t.gameObject, true);
                FitVisual(t, CratePath, CrateSize, Quaternion.identity);
            }
            return crates;
        }

        public static string Build()
        {
            var log = new StringBuilder("Z3 방패·화살 만들기\n");
            var warehouse = GameObject.Find("Z3_Warehouse_Puzzle");
            if (warehouse == null) throw new System.Exception("없음: Z3_Warehouse_Puzzle (PlayScene_Stage2를 여세요)");
            var parent = warehouse.transform.parent;

            // 1) 옛 밀기 상자 삭제
            var push = warehouse.transform.Find("Push_Crates");
            if (push != null) { Undo.DestroyObjectImmediate(push.gameObject); log.AppendLine("  밀기 상자 Push_Crates 삭제"); }

            var wood = Mat("M_Z3_ShieldWood", new Color(0.45f, 0.3f, 0.18f), false);
            var steel = Mat("M_Z3_ShieldSteel", new Color(0.55f, 0.58f, 0.62f), false);
            var stone = Mat("M_Z3_LauncherStone", new Color(0.32f, 0.33f, 0.36f), false);
            var glow = Mat("M_Z3_LauncherGlow", new Color(1f, 0.45f, 0.1f), true);
            var arrowMat = Mat("M_Z3_FireArrow", new Color(1f, 0.55f, 0.15f), true);
            var mark = Mat("M_Z3_SlotMark", new Color(0.55f, 0.42f, 0.22f), true); // 놓는 구역 바닥 표시 (은은한 황토색)
            var ghost = GhostMat();

            // 2) 물건 (상자 3, 방패 2)
            var items = Child(parent, ItemsName);
            items.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var crates = BuildCrates(items);
            var shields = new List<CarryShield>();
            for (int i = 0; i < ShieldStarts.Length; i++)
            {
                var t = Child(items, "Shield_" + i);
                // 바깥 면(앞)이 위를 보게 눕힌다
                t.SetPositionAndRotation(ShieldStarts[i], Quaternion.LookRotation(Vector3.up, Vector3.forward));
                var box = Ensure<BoxCollider>(t.gameObject);
                box.size = ShieldSize; box.center = Vector3.zero;
                var rb = Ensure<Rigidbody>(t.gameObject);
                rb.mass = 3f;
                Ensure<LocalCarryState>(t.gameObject);
                Ensure<VaroGO.Net.NetCarryState>(t.gameObject);
                shields.Add(Ensure<CarryShield>(t.gameObject));
                NetRoot(t.gameObject, true);
                // 겉모습: VARCO 방패 (불꽃 문양 돌기가 로컬 +z = 바깥 면)
                FitVisual(t, ShieldVisualPath, ShieldSize, Quaternion.Euler(0f, 180f, 0f));
            }
            log.AppendLine($"  물건: 상자 {crates.Count}, 방패 {shields.Count}");

            // 3) 기믹 루트 (상태 + 칸 + 꽂는 곳 + 문 + 발사대)
            var root = Child(parent, LogicName);
            root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            Ensure<LocalZ3ArmoryState>(root.gameObject);
            Ensure<VaroGO.Net.NetZ3ArmoryState>(root.gameObject);
            var armory = Ensure<Z3Armory>(root.gameObject);
            NetRoot(root.gameObject, false);

            // 옛 쌓는 칸(Stack_Slots) 삭제 → 놓는 구역 바닥 표시 1개
            Clear(root, "Stack_Slots");
            ZoneMark(root, mark);

            var socket = SocketDoorRope(root, warehouse.transform, log);

            // 발사대
            BuildLaunchers(root, items, glow, log);

            // Z3Armory 연결
            var aso = new SerializedObject(armory);
            var cp = aso.FindProperty("crates"); cp.arraySize = crates.Count;
            for (int i = 0; i < crates.Count; i++) cp.GetArrayElementAtIndex(i).objectReferenceValue = crates[i];
            var sp = aso.FindProperty("shields"); sp.arraySize = shields.Count;
            for (int i = 0; i < shields.Count; i++) sp.GetArrayElementAtIndex(i).objectReferenceValue = shields[i];
            aso.FindProperty("socket").objectReferenceValue = socket;
            aso.FindProperty("placeZone").boundsValue = PlaceZone;
            aso.FindProperty("ghostMaterial").objectReferenceValue = ghost;
            aso.FindProperty("stateObject").objectReferenceValue = root.gameObject;
            aso.ApplyModifiedProperties();

            EditorSceneManager.MarkSceneDirty(warehouse.scene);
            log.AppendLine("  완료. 씬 저장은 따로 (EditorSceneManager.SaveScene)");
            return log.ToString();
        }

        [MenuItem("VaroGO/Stage2/Z3 발사대 다시 만들기")]
        static void LaunchersMenu()
        {
            var root = GameObject.Find(LogicName);
            var items = GameObject.Find(ItemsName);
            if (root == null || items == null) { Debug.LogError("PlayScene_Stage2를 열고 Z3 방패·화살을 먼저 만드세요"); return; }
            var log = new StringBuilder("Z3 발사대 다시 만들기\n");
            BuildLaunchers(root.transform, items.transform, Mat("M_Z3_LauncherGlow", new Color(1f, 0.45f, 0.1f), true), log);
            EditorSceneManager.MarkSceneDirty(root.scene);
            Debug.Log(log.ToString());
        }

        // 발사대 12개 + 지휘(Z3ArrowDirector, 22번 2026-12-10). 표에 없는 옛 발사대는 지운다
        static void BuildLaunchers(Transform root, Transform items, Material glow, StringBuilder log)
        {
            var lRoot = Child(root, "Arrow_Launchers");
            var names = new HashSet<string>(Launchers.Select(x => x.name));
            for (int i = lRoot.childCount - 1; i >= 0; i--)
                if (!names.Contains(lRoot.GetChild(i).name)) { log.AppendLine($"  옛 발사대 삭제: {lRoot.GetChild(i).name}"); Undo.DestroyObjectImmediate(lRoot.GetChild(i).gameObject); }
            var director = Ensure<Z3ArrowDirector>(lRoot.gameObject);
            var list = new List<ArrowLauncher>();
            for (int idx = 0; idx < Launchers.Length; idx++)
            {
                var (name, floor, pos, dir, range, phase) = Launchers[idx];
                var l = Child(lRoot, name);
                l.SetSiblingIndex(idx);
                l.SetPositionAndRotation(pos, Quaternion.LookRotation(dir));
                Clear(l, "Body"); Clear(l, "Warn"); Clear(l, "Arrow"); Clear(l, "BlockFx"); Clear(l, "ImpactFx");
                // 몸통: VARCO 돌 짐승 머리 발사대. 포구(모델 높이 약 45%)가 발사 위치에 오게 조금 올리고 뒤로 민다
                var body = Child(l, "Body");
                body.localPosition = new Vector3(0f, LauncherHeight * 0.05f, -LauncherHeight * 0.4f);
                body.localRotation = Quaternion.identity;
                FitVisual(body, LauncherVisualPath, new Vector3(0.79f, 1f, 1f) * LauncherHeight, Quaternion.Euler(0f, 180f, 0f));
                // 예고: 발사구가 빛나고 주황 불빛
                var warn = Child(l, "Warn");
                Shape(PrimitiveType.Sphere, warn, "Glow", new Vector3(0f, 0f, 0.05f), Vector3.one * 0.3f, glow); // 짐승 머리 포구 안에서 빛남
                var lightGo = new GameObject("Light");
                Undo.RegisterCreatedObjectUndo(lightGo, "Z3 armory");
                lightGo.transform.SetParent(warn, false);
                lightGo.transform.localPosition = new Vector3(0f, 0f, 0.6f);
                var li = lightGo.AddComponent<Light>();
                li.type = LightType.Point; li.color = new Color(1f, 0.5f, 0.15f); li.range = 4f; li.intensity = 3f; li.shadows = LightShadows.None;
                // 화살: VARCO 불화살(촉이 로컬 +z, 길이 1m) + 불꽃 효과 (Stage2Z3ArrowFx.cs)
                var arrow = Child(l, "Arrow");
                ArrowVisual(arrow);
                var bfx = Child(l, "BlockFx");
                var ifx = Child(l, "ImpactFx");
                ArrowFx(arrow, warn, bfx, ifx);

                var la = Ensure<ArrowLauncher>(l.gameObject);
                var so = new SerializedObject(la);
                so.FindProperty("arrow").objectReferenceValue = arrow;
                so.FindProperty("warnObject").objectReferenceValue = warn.gameObject;
                so.FindProperty("blockFx").objectReferenceValue = bfx.gameObject;
                so.FindProperty("impactFx").objectReferenceValue = ifx.gameObject;
                so.FindProperty("period").floatValue = 6f;
                so.FindProperty("phase").floatValue = phase;
                so.FindProperty("warnSeconds").floatValue = 0.8f;
                so.FindProperty("speed").floatValue = 13f; // 2026-12-10 15 → 10 (팀 피드백: 화살 약간 늦춤), 2026-12-11 10 → 13 (사용자 시험: 너무 느림)
                so.FindProperty("range").floatValue = range;
                so.FindProperty("hitRadius").floatValue = 0.45f;
                so.FindProperty("director").objectReferenceValue = director;
                so.FindProperty("launcherIndex").intValue = idx;
                so.FindProperty("stopState").objectReferenceValue = root.gameObject;
                so.ApplyModifiedProperties();
                list.Add(la);

                // 점검: 몸통 뒤에 벽이 있나, 정면 길에 무엇이 있나
                bool wall = Physics.Raycast(pos, -dir, 1.2f, ~0, QueryTriggerInteraction.Ignore);
                var ray = Physics.RaycastAll(pos + dir * 0.6f, dir, range - 0.8f, ~0, QueryTriggerInteraction.Ignore)
                    .Where(h => !h.collider.transform.IsChildOf(root) && !h.collider.transform.IsChildOf(items)).OrderBy(h => h.distance).ToList();
                log.AppendLine($"  [{idx}] {name} {floor + 1}층 뒤벽={(wall ? "있음" : "없음!")} 정면: " + (ray.Count == 0 ? "막힘 없음" : string.Join(", ", ray.Take(3).Select(h => $"{h.collider.name}@{h.distance + 0.6f:F1}m"))));
            }

            var dso = new SerializedObject(director);
            var lp = dso.FindProperty("launchers"); lp.arraySize = list.Count;
            var fp = dso.FindProperty("floors"); fp.arraySize = list.Count;
            for (int i = 0; i < list.Count; i++) { lp.GetArrayElementAtIndex(i).objectReferenceValue = list[i]; fp.GetArrayElementAtIndex(i).intValue = Launchers[i].floor; }
            var ap = dso.FindProperty("floorAreas"); ap.arraySize = ArrowFloorAreas.Length;
            for (int i = 0; i < ArrowFloorAreas.Length; i++) ap.GetArrayElementAtIndex(i).boundsValue = ArrowFloorAreas[i];
            var sp = dso.FindProperty("safeAreas"); sp.arraySize = ArrowSafeAreas.Length;
            for (int i = 0; i < ArrowSafeAreas.Length; i++) sp.GetArrayElementAtIndex(i).boundsValue = ArrowSafeAreas[i];
            dso.FindProperty("stateObject").objectReferenceValue = root.gameObject;
            dso.FindProperty("restSeconds").floatValue = ArrowRestSeconds;
            var np = dso.FindProperty("nearMissAreas"); np.arraySize = ArrowNearMissAreas.Length;
            for (int i = 0; i < ArrowNearMissAreas.Length; i++) np.GetArrayElementAtIndex(i).boundsValue = ArrowNearMissAreas[i];
            var tp = dso.FindProperty("floorTops"); tp.arraySize = 2;
            tp.GetArrayElementAtIndex(0).floatValue = Floor; tp.GetArrayElementAtIndex(1).floatValue = UpperFloorTop;
            dso.ApplyModifiedProperties();
            log.AppendLine($"  발사대 {list.Count}개, 지휘 연결 (쉬는 틈 {ArrowRestSeconds}초)");
        }

        // 2026-12-10: 방패 크기만 다시 맞춘다 (전체 Build는 상자·발사대까지 덮어쓰므로). 방패 2개의 충돌·겉모습·바닥 자리 + 꽂는 홈
        [MenuItem("VaroGO/Stage2/Z3 방패 크기만 다시 맞추기")]
        public static string RefitShields()
        {
            var items = GameObject.Find(ItemsName);
            var warehouse = GameObject.Find("Z3_Warehouse_Puzzle");
            var root = GameObject.Find(LogicName);
            if (items == null || warehouse == null || root == null) return "PlayScene_Stage2를 열고 Z3 방패·화살을 먼저 만드세요";
            var log = new StringBuilder("Z3 방패 크기 " + ShieldSize + "\n");
            for (int i = 0; i < ShieldStarts.Length; i++)
            {
                var t = items.transform.Find("Shield_" + i);
                if (t == null) { log.AppendLine("  Shield_" + i + " 없음"); continue; }
                Undo.RecordObject(t, "Z3 shield");
                t.SetPositionAndRotation(ShieldStarts[i], Quaternion.LookRotation(Vector3.up, Vector3.forward));
                var box = t.GetComponent<BoxCollider>();
                Undo.RecordObject(box, "Z3 shield");
                box.size = ShieldSize; box.center = Vector3.zero;
                FitVisual(t, ShieldVisualPath, ShieldSize, Quaternion.Euler(0f, 180f, 0f));
                log.AppendLine("  Shield_" + i + " 맞춤");
            }
            SocketDoorRope(root.transform, warehouse.transform, log);
            EditorSceneManager.MarkSceneDirty(warehouse.scene);
            return log.ToString();
        }

        [MenuItem("VaroGO/Stage2/Z3 밧줄 방 문·바닥 홈 다시 적용")]
        static void SocketDoorRopeMenu()
        {
            var warehouse = GameObject.Find("Z3_Warehouse_Puzzle");
            var root = GameObject.Find(LogicName);
            if (warehouse == null || root == null) { Debug.LogError("PlayScene_Stage2를 열고 Z3 방패·화살을 먼저 만드세요"); return; }
            var log = new StringBuilder("Z3 밧줄 방 문·바닥 홈\n");
            SocketDoorRope(root.transform, warehouse.transform, log);
            EditorSceneManager.MarkSceneDirty(warehouse.scene);
            Debug.Log(log.ToString());
        }

        // 방패 꽂는 바닥 홈 + 밧줄 방 문 + 밧줄 뭉치 자리 (2026-12-09 사용자 결정). Z3Armory.socket 연결도 다시 한다
        public static Transform SocketDoorRope(Transform root, Transform warehouse, StringBuilder log)
        {
            var socket = Child(root, "Shield_Socket");
            socket.SetPositionAndRotation(SocketPos, Quaternion.LookRotation(Vector3.forward));
            Clear(socket, "Bracket"); Clear(socket, "Groove");
            // 바닥 홈: 돌 테두리 + 어두운 홈 + 은은한 빛 (바닥 충돌은 그대로, 겉모습만 얹음)
            var groove = Child(socket, "Groove");
            groove.localPosition = new Vector3(0f, -(ShieldSize.y * 0.5f - SocketSink), 0f); // 바닥 윗면
            groove.localRotation = Quaternion.identity;
            var rim = Mat("M_Z3_SocketRim", new Color(0.42f, 0.42f, 0.45f), false);
            var slot = Mat("M_Z3_SocketSlot", new Color(0.03f, 0.03f, 0.035f), true);
            var slotGlow = Mat("M_Z3_SocketGlow", new Color(0.85f, 0.6f, 0.25f), true);
            float gw = ShieldSize.x + 0.2f, gd = ShieldSize.z + 0.15f, rimW = 0.18f, rimH = 0.08f;
            Shape(PrimitiveType.Cube, groove, "Rim_N", new Vector3(0f, rimH * 0.5f, (gd + rimW) * 0.5f), new Vector3(gw + rimW * 2f, rimH, rimW), rim);
            Shape(PrimitiveType.Cube, groove, "Rim_S", new Vector3(0f, rimH * 0.5f, -(gd + rimW) * 0.5f), new Vector3(gw + rimW * 2f, rimH, rimW), rim);
            Shape(PrimitiveType.Cube, groove, "Rim_E", new Vector3((gw + rimW) * 0.5f, rimH * 0.5f, 0f), new Vector3(rimW, rimH, gd), rim);
            Shape(PrimitiveType.Cube, groove, "Rim_W", new Vector3(-(gw + rimW) * 0.5f, rimH * 0.5f, 0f), new Vector3(rimW, rimH, gd), rim);
            Shape(PrimitiveType.Cube, groove, "Slot", new Vector3(0f, 0.012f, 0f), new Vector3(gw, 0.02f, gd), slot);
            Shape(PrimitiveType.Cube, groove, "Glow", new Vector3(0f, 0.016f, 0f), new Vector3(gw - 0.12f, 0.02f, 0.05f), slotGlow);
            foreach (var r in groove.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // 밧줄 뭉치를 문 있는 방 안으로 (RopeRescue는 Rope_Pickup 자리에서 줍는다)
            var ropePick = warehouse.transform.Find("Rope_Pickup");
            if (ropePick != null) { Undo.RecordObject(ropePick, "Z3 armory"); ropePick.position = RopePickupPos; log.AppendLine("  밧줄 뭉치 → " + RopePickupPos); }

            // 문: 충돌은 Door_Slab, 겉모습은 Z8 돌문 모델을 문 크기에 맞춰
            var door = Child(root, "Rope_Door");
            door.SetPositionAndRotation(DoorPos, Quaternion.identity);
            var dbox = Ensure<BoxCollider>(door.gameObject);
            dbox.size = DoorSize; dbox.center = new Vector3(0f, DoorSize.y * 0.5f, 0f);
            var dso = new SerializedObject(Ensure<Door>(door.gameObject));
            dso.FindProperty("stateObject").objectReferenceValue = root.gameObject;
            dso.FindProperty("openOffset").vector3Value = new Vector3(0f, -(DoorSize.y + 0.05f), 0f);
            dso.FindProperty("moveTime").floatValue = 2f;
            dso.FindProperty("invert").boolValue = false;
            dso.ApplyModifiedProperties();
            var doorVisualCenter = Child(door, "VisualPivot");
            doorVisualCenter.localPosition = new Vector3(0f, DoorSize.y * 0.5f, 0f);
            doorVisualCenter.localRotation = Quaternion.identity;
            FitVisual(doorVisualCenter, DoorVisualPath, DoorSize, Quaternion.identity);
            var filler = Child(root, "Door_GapFiller");
            filler.SetPositionAndRotation(FillerCenter, Quaternion.identity);
            var fbox = Ensure<BoxCollider>(filler.gameObject);
            fbox.size = FillerSize; fbox.center = Vector3.zero;
            // 칸막이 B 서쪽 끝(x -82)과 서쪽 벽(x -83) 사이 1m 틈: 문을 거치지 않고 방에 들어갈 수 있었다 → 벽으로 막는다
            var seal = Child(root, "Room_WestSeal");
            seal.SetPositionAndRotation(RoomSealCenter, Quaternion.identity);
            var sbox = Ensure<BoxCollider>(seal.gameObject);
            sbox.size = RoomSealSize; sbox.center = Vector3.zero;
            Clear(seal, "Look");
            var look = Child(seal, "Look");
            look.localPosition = Vector3.zero; look.localRotation = Quaternion.identity;
            Stage2Dresser.Fit("P_FW01_Ruins_Int_Wall_A_4x6_01", look, RoomSealCenter, Quaternion.identity, RoomSealSize);

            // 겹침 점검: 문 자리에 이미 있는 충돌체 (칸막이 A 끝이 0.1m 겹치는 것은 정상)
            var hits = Physics.OverlapBox(DoorPos + Vector3.up * (DoorSize.y * 0.5f + 0.1f), new Vector3(DoorSize.x * 0.45f, DoorSize.y * 0.45f, 0.2f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)
                .Where(c => !c.transform.IsChildOf(root) && !c.isTrigger).Select(c => c.name).Distinct().ToList();
            log.AppendLine("  문 자리 겹침: " + (hits.Count == 0 ? "없음" : string.Join(", ", hits)));
            var armory = root.GetComponent<Z3Armory>();
            if (armory != null)
            {
                var aso = new SerializedObject(armory);
                aso.FindProperty("socket").objectReferenceValue = socket;
                aso.ApplyModifiedProperties();
            }
            return socket;
        }

        // ---- 프리팹 (CLAUDE.md: 씬 오브젝트를 복제해 저장, 참조 깨짐 점검) ----
        public static string MakePrefabs()
        {
            var log = new StringBuilder("Z3 방패·화살 프리팹\n");
            var root = GameObject.Find(LogicName);
            var items = GameObject.Find(ItemsName);
            if (root == null || items == null) throw new System.Exception("먼저 Z3 방패·화살 만들기를 실행하세요");

            // Client 세트: 기믹 + 물건을 한 프리팹에 (온라인은 물건마다 NetworkObject라 한 프리팹에 담지 않는다)
            var set = new GameObject("Set_Z3ShieldArrows");
            var logic = Clone(root.transform); logic.transform.SetParent(set.transform, true);
            var it = Clone(items.transform); it.transform.SetParent(set.transform, true);
            StripNet(set);
            // 복제본 안의 상자·방패로 다시 연결 (원본 씬 물건을 가리키지 않게)
            var a = new SerializedObject(logic.GetComponent<Z3Armory>());
            var cs = it.GetComponentsInChildren<CarryCrate>(true); var ss = it.GetComponentsInChildren<CarryShield>(true);
            var cp = a.FindProperty("crates"); cp.arraySize = cs.Length; for (int i = 0; i < cs.Length; i++) cp.GetArrayElementAtIndex(i).objectReferenceValue = cs[i];
            var sp = a.FindProperty("shields"); sp.arraySize = ss.Length; for (int i = 0; i < ss.Length; i++) sp.GetArrayElementAtIndex(i).objectReferenceValue = ss[i];
            a.ApplyModifiedPropertiesWithoutUndo();
            Save(set, ClientLevel + "Switches/Set_Z3ShieldArrows.prefab", log);

            // 온라인 기믹 루트 (상자·방패는 아래 낱개 프리팹)
            Save(Clone(root.transform), NetLevel + "Switches/Set_Z3ShieldArrows_Net.prefab", log);

            // 낱개
            var crate = items.transform.Find("Crate_0");
            Save(Clone(crate), NetLevel + "Switches/CarryCrate_Net.prefab", log);
            var c2 = Clone(crate); StripNet(c2); Save(c2, ClientLevel + "Switches/CarryCrate.prefab", log);
            var shield = items.transform.Find("Shield_0");
            Save(Clone(shield), NetLevel + "Switches/CarryShield_Net.prefab", log);
            var s2 = Clone(shield); StripNet(s2); Save(s2, ClientLevel + "Switches/CarryShield.prefab", log);
            var launcher = root.transform.Find("Arrow_Launchers/Launcher_West");
            var l2 = Clone(launcher);
            SetNull(new SerializedObject(l2.GetComponent<ArrowLauncher>()), "stopState"); // 낱개는 멈춤 스위치 없이 계속 쏜다
            SetNull(new SerializedObject(l2.GetComponent<ArrowLauncher>()), "director"); // 낱개는 지휘 없이 주기대로 앞으로 쏜다 (22번)
            Save(l2, ClientLevel + "Obstacles/ArrowLauncher.prefab", log);
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        static bool SetNull(SerializedObject so, string prop)
        {
            so.FindProperty(prop).objectReferenceValue = null;
            so.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        static GameObject Clone(Transform src)
        {
            var go = Object.Instantiate(src.gameObject);
            go.name = src.name;
            go.transform.SetPositionAndRotation(src.position, src.rotation);
            return go;
        }

        static void StripNet(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<NetworkBehaviour>(true)) Object.DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<NetworkObject>(true)) Object.DestroyImmediate(c);
        }

        static void Save(GameObject go, string path, StringBuilder log)
        {
            go.name = System.IO.Path.GetFileNameWithoutExtension(path);
            PrefabUtility.SaveAsPrefabAsset(go, path, out bool ok);
            Object.DestroyImmediate(go);
            if (!ok) throw new System.Exception("저장 실패: " + path);
            log.AppendLine("  저장: " + path + "  " + CheckRefs(path));
        }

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
                        else if (it.objectReferenceValue == null && it.depth <= 1 && it.name != "m_Script") empty.Add(c.GetType().Name + "." + it.propertyPath);
                    }
                }
            }
            return $"[스크립트 없음 {missingScripts}, 깨짐 {broken}, 비어 있음: {(empty.Count == 0 ? "없음" : string.Join(", ", empty.Distinct()))}]";
        }
    }
}
#endif
