using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // 동적(Dynamic) TMP 폰트 파일이 Play할 때마다 git 변경으로 남지 않게 한다 (2026-12-05).
    // 화면에 처음 나오는 한글은 TMP가 폰트 파일 안의 글자 이미지에 추가하고, 다음 저장 때 파일에 써 버린다.
    // 이 스크립트는 저장 목록에서 동적 폰트 파일만 빼서, 추가된 글자는 메모리에서만 쓰이고 파일은 커밋된 그대로 둔다.
    // 게임·빌드에는 영향 없다 (빌드는 원래 동적 데이터를 비우고 게임 중 다시 만든다).
    // 폰트 설정을 일부러 바꿔 저장해야 할 때: 메뉴 VAROGO/폰트/동적 폰트 저장 허용 을 켜고 저장 → 다시 끈다.
    class DynamicFontSaveGuard : AssetModificationProcessor
    {
        const string PrefKey = "VAROGO.AllowDynamicFontSave";
        const string MenuPath = "VAROGO/폰트/동적 폰트 저장 허용";
        static bool Allow { get => EditorPrefs.GetBool(PrefKey, false); set => EditorPrefs.SetBool(PrefKey, value); }
        static bool warned;

        [MenuItem(MenuPath)]
        static void Toggle()
        {
            Allow = !Allow;
            Debug.Log(Allow ? "[폰트] 동적 폰트 저장 허용: 켬 (저장 후 다시 꺼 주세요)" : "[폰트] 동적 폰트 저장 허용: 끔");
        }

        [MenuItem(MenuPath, true)]
        static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, Allow);
            return true;
        }

        static string[] OnWillSaveAssets(string[] paths)
        {
            if (Allow || Application.isBatchMode) return paths; // CI 빌드(batchmode)에서는 저장 목록을 건드리지 않는다 (BuildPlayer가 Unknown으로 중단됨)
            var kept = new List<string>(paths.Length);
            List<string> skipped = null;
            foreach (var p in paths)
            {
                if (IsDynamicFont(p)) (skipped ??= new List<string>()).Add(p);
                else kept.Add(p);
            }
            if (skipped != null && !warned)
            {
                warned = true; // 에디터를 켠 동안 한 번만 알린다
                Debug.Log("[폰트] 동적 폰트 파일은 저장하지 않음 (git 변경 방지): " + string.Join(", ", skipped)
                          + "\n폰트를 일부러 바꿨다면 메뉴 " + MenuPath + " 를 켜고 다시 저장하세요.");
            }
            return kept.ToArray();
        }

        static bool IsDynamicFont(string path)
        {
            if (!path.EndsWith(".asset")) return false;
            if (AssetDatabase.GetMainAssetTypeAtPath(path) != typeof(TMP_FontAsset)) return false;
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            return font != null && font.atlasPopulationMode == AtlasPopulationMode.Dynamic;
        }
    }
}
