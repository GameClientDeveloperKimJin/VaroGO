using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VaroGO.Client.EditorTools
{
    // Z5 미로 천장은 함정 때 떨어지므로 정적 묶음(Static Batching)에서 뺀다. 묶이면 옮겨도 화면에서는 제자리에 남는다.
    // 씬 파일은 바꾸지 않고(조각이 6천 개라 덮어쓰기 기록이 너무 커짐) Play·빌드 때 처리되는 사본에만 적용한다.
    class DoorMazeCeilingUnbatch : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            foreach (var root in scene.GetRootGameObjects())
                foreach (var maze in root.GetComponentsInChildren<DoorMaze>(true))
                {
                    var list = new SerializedObject(maze).FindProperty("ceilings");
                    for (int i = 0; i < list.arraySize; i++)
                        if (list.GetArrayElementAtIndex(i).objectReferenceValue is Transform c)
                            foreach (var t in c.GetComponentsInChildren<Transform>(true))
                                GameObjectUtility.SetStaticEditorFlags(t.gameObject, GameObjectUtility.GetStaticEditorFlags(t.gameObject) & ~StaticEditorFlags.BatchingStatic);
                }
        }
    }
}
