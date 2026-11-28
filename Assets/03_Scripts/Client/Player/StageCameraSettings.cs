using UnityEngine;

namespace VaroGO.Client
{
    // 씬마다 다른 카메라 설정. 씬에 하나 두면 그 씬이 열려 있는 동안만 적용된다.
    // avoidObstacles: 벽이 캐릭터를 가리면 카메라를 벽 앞으로 당긴다 (PlayerTuning 값이 꺼져 있어도 이 씬에서는 켠다).
    // 벽·천장으로 둘러싸인 Stage2 던전에서 카메라가 벽 바깥으로 나가 화면이 막히는 것을 막는다.
    public class StageCameraSettings : MonoBehaviour
    {
        [Tooltip("켜면 이 씬에서는 벽이 캐릭터를 가릴 때 카메라를 벽 앞으로 당긴다")]
        [SerializeField] bool avoidObstacles = true;

        public static bool AvoidObstacles { get; private set; }

        void OnEnable() { AvoidObstacles = avoidObstacles; }
        void OnDisable() { AvoidObstacles = false; }
    }
}
