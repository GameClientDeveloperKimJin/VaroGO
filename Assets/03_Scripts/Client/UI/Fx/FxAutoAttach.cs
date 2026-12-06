using System;
using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 연출 컴포넌트 자동 부착기 (연출 세션). 스테이지 내용이 Addressables로 씬 로드 뒤에 늦게 생겨서
    /// sceneLoaded 한 번으로는 놓친다 → 1초마다 등록된 대상(예: CaveAnimal → CaveAnimalFx)을 찾아 아직 없으면 붙인다.
    /// 씬·프리팹을 고치지 않고 다른 담당자 오브젝트에 연출을 얹을 때 쓴다.
    /// </summary>
    public class FxAutoAttach : MonoBehaviour
    {
        static FxAutoAttach instance;
        static readonly List<Action> scans = new();

        /// <summary>TTarget이 있는 오브젝트마다 TFx를 붙인다 (이미 있으면 건너뜀).</summary>
        public static void Register<TTarget, TFx>() where TTarget : Component where TFx : Component
        {
            scans.Add(() =>
            {
                foreach (var t in FindObjectsByType<TTarget>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (t.GetComponent<TFx>() == null) t.gameObject.AddComponent<TFx>();
            });
            Ensure();
        }

        static void Ensure()
        {
            if (instance != null) return;
            var go = new GameObject("FxAutoAttach (fx)") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            instance = go.AddComponent<FxAutoAttach>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { scans.Clear(); instance = null; }

        float next;

        void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 1f;
            foreach (var s in scans) s();
        }
    }
}
