#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Z3 동굴 부엉이 프리팹 2종 생성: 루트 + Visual(MeshFilter·MeshRenderer, CaveOwl_Static.obj).
//  - CaveOwl_Pose.prefab : M_CaveOwl_Pose (머리·날개·숨쉬기 셰이더 포즈용, 코드로 값 조절)
//  - CaveOwl_Still.prefab: M_CaveOwl (움직임 없는 정지용)
// 콜라이더·동작 없음. CaveAnimal.Model 칸에 연결해 쓴다.
public static class CaveOwlPrefabBuilder
{
    const string Root = "Assets/04_Resources/KIMJIN_ArtWork/";
    const string ObjPath = Root + "Model/CaveAnimals/CaveOwl_Static.obj";
    const string OutDir = Root + "Model/CaveAnimals/Prefab";

    [MenuItem("VAROGO/Art/CaveOwl 프리팹 만들기 (포즈 셰이더)")]
    public static void Build()
    {
        var mesh = AssetDatabase.LoadAllAssetsAtPath(ObjPath).OfType<Mesh>().FirstOrDefault();
        if (mesh == null) { Debug.LogError("[CaveOwl] 메시를 못 찾음: " + ObjPath); return; }
        if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);
        AssetDatabase.Refresh();

        foreach (var (prefabName, matName) in new[] { ("CaveOwl_Pose", "M_CaveOwl_Pose"), ("CaveOwl_Still", "M_CaveOwl") })
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>($"{Root}Material/CaveAnimals/{matName}.mat");
            if (mat == null) { Debug.LogError("[CaveOwl] 재질 없음: " + matName); continue; }
            var go = new GameObject(prefabName);
            var vis = new GameObject("Visual");
            vis.transform.SetParent(go.transform, false);
            vis.AddComponent<MeshFilter>().sharedMesh = mesh;
            vis.AddComponent<MeshRenderer>().sharedMaterial = mat;
            var path = $"{OutDir}/{prefabName}.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            Debug.Log("[CaveOwl] 프리팹 생성: " + path);
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[CaveOwl] 완료. 높이 0.9m, 피벗 발 가운데 바닥, 정면 +Z.");
    }
}
#endif
