using UnityEngine;

namespace VaroGO.Client
{
    // 씬마다 바닥(물·구덩이) 높이가 달라서, 이 씬에서 쓸 "떨어지면 사망하는 높이"를 정한다.
    // 씬에 하나만 둔다. 없으면 플레이어 프리팹(PlayerRespawn)의 killHeight를 그대로 쓴다.
    // 물에 닿으면 죽게 하려면 물 위치에 KillZone 트리거를 두고, 이 값은 물보다 아래(안전망)로 둔다.
    public class StageKillHeight : MonoBehaviour
    {
        [Tooltip("이 높이(Y)보다 낮아지면 사망. 물 KillZone보다 아래에 두는 안전망")]
        [SerializeField] float killHeight = -20f;

        static StageKillHeight active;

        // 이 씬의 사망 높이. 없으면 null
        public static float? Current => active != null ? active.killHeight : (float?)null;

        void OnEnable() => active = this;

        void OnDisable()
        {
            if (active == this) active = null;
        }
    }
}
