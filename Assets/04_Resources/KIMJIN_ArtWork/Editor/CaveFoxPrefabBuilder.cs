#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Z3 동굴 여우(정지 모델) 프리팹 생성: 루트 + Visual(MeshFilter·MeshRenderer, CaveFox_Static.obj + M_CaveFox).
// 애니메이션 없음(콜라이더·동작 없음). CaveAnimal.Model 칸에 연결해 쓴다.
public static class CaveFoxPrefabBuilder
{
    const string Root = "Assets/04_Resources/KIMJIN_ArtWork/";
    const string ObjPath = Root + "Model/CaveAnimals/CaveFox_Static.obj";
    const string MatPath = Root + "Material/CaveAnimals/M_CaveFox.mat";
    const string OutDir = Root + "Model/CaveAnimals/Prefab";

    [MenuItem("VAROGO/Art/CaveFox 프리팹 만들기 (정지 모델)")]
    public static void Build()
    {
        var mesh = AssetDatabase.LoadAllAssetsAtPath(ObjPath).OfType<Mesh>().FirstOrDefault();
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mesh == null || mat == null) { Debug.LogError("[CaveFox] 메시 또는 재질을 못 찾음"); return; }
        if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);
        AssetDatabase.Refresh();

        var go = new GameObject("CaveFox");
        var vis = new GameObject("Visual");
        vis.transform.SetParent(go.transform, false);
        vis.AddComponent<MeshFilter>().sharedMesh = mesh;
        vis.AddComponent<MeshRenderer>().sharedMaterial = mat;
        var path = OutDir + "/CaveFox.prefab";
        PrefabUtility.SaveAsPrefabAsset(go, path);
        Object.DestroyImmediate(go);
        AssetDatabase.SaveAssets();
        Debug.Log("[CaveFox] 프리팹 생성: " + path + " (길이 약 1.2m, 피벗 발 가운데, 정면 +Z)");
    }
}
#endif
