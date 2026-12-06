#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Z3 동굴 사슴: 클립 이름·루프 설정 + Animator 컨트롤러 + 확인용 프리팹(CaveDeer.prefab)을 한 번에 만든다.
// 맵 디자인 세션이 CaveAnimal 컴포넌트 Model 칸에 연결할 프리팹이다.
public static class CaveDeerSetup
{
    const string Dir = "Assets/04_Resources/KIMJIN_ArtWork/Model/CaveAnimals/Deer";
    const string MatPath = "Assets/04_Resources/KIMJIN_ArtWork/Material/CaveAnimals/M_CaveDeer.mat";

    [MenuItem("VAROGO/Art/CaveDeer 설정 (클립 루프 + 컨트롤러 + 프리팹)")]
    public static void Run()
    {
        var clips = new (string file, string clip)[] { ("Idle", "Idle"), ("Walk", "Walk"), ("Trot", "Trot"), ("Gallop", "Run") };
        var deerMat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (deerMat == null) { Debug.LogError("[CaveDeer] 재질 없음: " + MatPath); return; }
        // 5개 FBX 모두: VARCO 내장 텍스처 재질을 쓰지 않고 M_CaveDeer로 교체(재질 매핑)
        foreach (var n in new[] { "Rig", "Idle", "Walk", "Trot", "Gallop" })
        {
            var p = $"{Dir}/CaveDeer_{n}.fbx";
            var mi = AssetImporter.GetAtPath(p) as ModelImporter;
            if (mi == null) continue;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
            mi.SearchAndRemapMaterials(ModelImporterMaterialName.BasedOnMaterialName, ModelImporterMaterialSearch.Local);
            foreach (var kv in mi.GetExternalObjectMap().Where(k => k.Key.type == typeof(Material)).ToList()) mi.RemoveRemap(kv.Key);
            mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "material_0"), deerMat);
            mi.SaveAndReimport();
        }
        foreach (var (file, clipName) in clips)
        {
            var path = $"{Dir}/CaveDeer_{file}.fbx";
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null) { Debug.LogError("[CaveDeer] FBX 없음: " + path); continue; }
            var arr = imp.defaultClipAnimations;
            if (arr.Length == 0) { Debug.LogError("[CaveDeer] 클립 없음: " + path); continue; }
            var c = arr[0];
            c.name = clipName;
            c.loopTime = true;
            imp.clipAnimations = new[] { c };
            imp.SaveAndReimport();
        }

        var ctrlPath = $"{Dir}/AC_CaveDeer.controller";
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
        var sm = ctrl.layers[0].stateMachine;
        AnimatorState first = null;
        foreach (var (file, clipName) in clips)
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath($"{Dir}/CaveDeer_{file}.fbx").OfType<AnimationClip>().FirstOrDefault(x => !x.name.StartsWith("__preview"));
            if (clip == null) { Debug.LogError("[CaveDeer] 클립 못 찾음: " + file); continue; }
            var st = sm.AddState(clipName);
            st.motion = clip;
            if (first == null) { first = st; sm.defaultState = st; }
        }

        var rigPath = $"{Dir}/CaveDeer_Rig.fbx";
        var rig = AssetDatabase.LoadAssetAtPath<GameObject>(rigPath);
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (rig == null || mat == null) { Debug.LogError("[CaveDeer] 리그 FBX 또는 재질 없음"); return; }
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(rig);
        inst.name = "CaveDeer";
        foreach (var r in inst.GetComponentsInChildren<SkinnedMeshRenderer>()) r.sharedMaterial = mat;
        var anim = inst.GetComponent<Animator>() ?? inst.AddComponent<Animator>();
        anim.runtimeAnimatorController = ctrl;
        var outPath = $"{Dir}/CaveDeer.prefab";
        PrefabUtility.SaveAsPrefabAsset(inst, outPath);
        Object.DestroyImmediate(inst);
        AssetDatabase.SaveAssets();
        Debug.Log("[CaveDeer] 완료: " + outPath + " (상태 Idle/Walk/Trot/Run, 컨트롤러 AC_CaveDeer)");
    }
}
#endif
