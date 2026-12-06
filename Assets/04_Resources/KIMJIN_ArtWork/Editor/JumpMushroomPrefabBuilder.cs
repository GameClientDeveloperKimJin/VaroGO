#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// 점프 버섯 아트 확인용 프리팹 3종(Common/Red/Blue)을 만든다. 모델+재질만 있는 순수 비주얼(콜라이더·동작 없음).
// 게임용 프리팹(JumpMushroom_Common/_Red/_Blue)의 Visual 교체는 상호작용 세션 담당.
public static class JumpMushroomPrefabBuilder
{
    const string Root = "Assets/04_Resources/KIMJIN_ArtWork/";
    const string ObjPath = Root + "Model/JumpMushroom/JumpMushroom.obj";
    const string OutDir = Root + "Model/JumpMushroom/Prefab";

    [MenuItem("VAROGO/Art/JumpMushroom 프리팹 만들기 (아트 확인용)")]
    public static void Build()
    {
        var mesh = AssetDatabase.LoadAllAssetsAtPath(ObjPath).OfType<Mesh>().FirstOrDefault();
        if (mesh == null) { Debug.LogError("[JumpMushroom] 메시를 못 찾음: " + ObjPath); return; }
        if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);
        AssetDatabase.Refresh();

        foreach (var v in new[] { "Common", "Red", "Blue" })
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>($"{Root}Material/JumpMushroom/M_JumpMushroom_{v}.mat");
            if (mat == null) { Debug.LogError("[JumpMushroom] 재질 없음: " + v); continue; }

            var go = new GameObject($"JumpMushroomArt_{v}");
            var vis = new GameObject("Visual");
            vis.transform.SetParent(go.transform, false);
            vis.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = vis.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;

            var path = $"{OutDir}/JumpMushroomArt_{v}.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            Debug.Log("[JumpMushroom] 프리팹 생성: " + path);
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[JumpMushroom] 완료. 갓 지름 1.7m·높이 1.0m·피벗 바닥 가운데. 씬에 끌어놓고 확인하세요.");
    }
}
#endif
