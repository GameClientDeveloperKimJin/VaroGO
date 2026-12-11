#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

// 파란 크리스탈 재질 생성: URP Lit + base_color(밝게 보정한 텍스처) + Emission(같은 텍스처) + 매끈한 표면.
// 이미 있는 재질은 덮어쓰지 않는다(KJ가 손본 값 보호). 처음 한 번만 쓴다.
public static class BlueCrystalMaterialBuilder
{
    const string Root = "Assets/04_Resources/KIMJIN_ArtWork/";
    const string TexPath = Root + "Model/BlueCrystal/base_color.png";
    const string OutDir = Root + "Material/BlueCrystal";
    const string MatPath = OutDir + "/M_BlueCrystal.mat";

    [MenuItem("VAROGO/Art/BlueCrystal 재질 만들기 (밝은 수정)")]
    public static void Build()
    {
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath);
        if (tex == null) { Debug.LogError("[BlueCrystal] 텍스처 없음: " + TexPath); return; }
        if (AssetDatabase.LoadAssetAtPath<Material>(MatPath) != null)
        { Debug.LogWarning("[BlueCrystal] 재질이 이미 있음, 덮어쓰지 않음: " + MatPath); return; }
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) { Debug.LogError("[BlueCrystal] URP Lit 셰이더를 못 찾음"); return; }
        if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);

        var m = new Material(sh) { name = "M_BlueCrystal" };
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Smoothness", 0.85f);
        m.SetFloat("_Metallic", 0f);
        m.EnableKeyword("_EMISSION");
        m.SetTexture("_EmissionMap", tex);
        m.SetColor("_EmissionColor", new Color(0.35f, 0.85f, 1.2f, 1f)); // HDR 값, 크게 하면 더 밝게 빛남
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
        AssetDatabase.CreateAsset(m, MatPath);
        AssetDatabase.SaveAssets();
        Debug.Log("[BlueCrystal] 재질 생성: " + MatPath + " (더 밝게: _EmissionColor 값을 키운다)");
    }
}
#endif
