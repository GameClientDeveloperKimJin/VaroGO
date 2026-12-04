#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // Stage2 천장을 '씬 뷰에서만' 숨기거나 보인다 (Unity 씬 뷰 숨김 = 눈 아이콘과 같음).
    // 게임 화면·빌드·씬 파일에는 영향이 없다. 설정은 이 PC에만 저장된다(EditorPrefs). 기본은 숨김.
    // 대상: 기획자 천장 묶음(Ceilings_HideForTopView), Stage2_Dress 아래 천장 겉모습(Ceiling_*), Z5 미로 방 천장(Ceiling_Falls_On_Trap, 편집 중에는 원래 꺼져 있음).
    [InitializeOnLoad]
    public static class Stage2CeilingView
    {
        const string ScenePath = "Assets/01_Scenes/PlayScene_Stage2.unity";
        const string Menu = "VaroGO/Stage2/천장 보이기 (씬 뷰)";
        const string PrefKey = "VaroGO.Stage2.CeilingsVisible";

        static Stage2CeilingView()
        {
            EditorSceneManager.sceneOpened += (s, m) => { if (s.path == ScenePath) EditorApplication.delayCall += Apply; };
            EditorApplication.delayCall += Apply;
        }

        public static bool Visible
        {
            get => EditorPrefs.GetBool(PrefKey, false);
            set { EditorPrefs.SetBool(PrefKey, value); Apply(); }
        }

        [MenuItem(Menu, false, 200)]
        static void Toggle() => Visible = !Visible;

        [MenuItem(Menu, true)]
        static bool ToggleValidate() { UnityEditor.Menu.SetChecked(Menu, Visible); return true; }

        // 지금 설정을 열린 Stage2 씬에 적용한다 (꾸미기 도구가 천장을 새로 만든 뒤에도 호출)
        public static void Apply()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != ScenePath) return;
            var targets = Targets();
            if (targets.Count == 0) return;
            var svm = SceneVisibilityManager.instance;
            if (Visible) svm.Show(targets.ToArray(), true);
            else
            {
                svm.Hide(targets.ToArray(), true);
                EnableSceneVisibility();
            }
        }

        // 씬 뷰 툴바의 '숨김 적용' 토글(눈 아이콘)이 꺼져 있으면 숨김이 무시되어 천장이 보인다 → 켠다 (내부 속성이라 리플렉션)
        static void EnableSceneVisibility()
        {
            var prop = typeof(SceneView).GetProperty("sceneVisActive",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (prop == null || !prop.CanWrite) return;
            foreach (var o in SceneView.sceneViews)
            {
                var view = o as SceneView;
                if (view == null || (bool)prop.GetValue(view, null)) continue;
                prop.SetValue(view, true, null);
                view.Repaint();
            }
        }

        static List<GameObject> Targets()
        {
            var list = new List<GameObject>();
            var root = GameObject.Find("Stage02_Rough_20261127");
            if (root == null) return list;
            var group = root.transform.Find("Dungeon_Spatial_Pass/Ceilings_HideForTopView");
            if (group != null) list.Add(group.gameObject);
            var dress = root.transform.Find("Stage2_Dress");
            if (dress != null)
                foreach (Transform zone in dress)
                    foreach (Transform c in zone)
                        if (c.name.StartsWith("Ceiling_")) list.Add(c.gameObject);
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "Ceiling_Falls_On_Trap") list.Add(t.gameObject);
            return list;
        }
    }
}
#endif
