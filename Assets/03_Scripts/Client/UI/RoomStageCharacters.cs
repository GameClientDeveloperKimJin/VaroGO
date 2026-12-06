using UnityEngine;
using VaroGO.Net;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// 로비 대기실 무대(RoomStage) 슬롯에 고른 팀의 캐릭터를 세운다. 레드 = C1, 블루 = C2.
    /// 팀을 아직 안 골랐으면 P1 = C1, P2 = C2를 회색으로 세운다 (2026-11-30 KJ: 팀 고르기 전엔 회색 컨셉). 슬롯이 비면 Occupied가 꺼지므로 모델도 같이 숨는다 (RoomStageView).
    /// 슬롯마다 하나씩, Slot_P1/Slot_P2 의 CharacterAnchor 에 붙인다.
    /// </summary>
    public class RoomStageCharacters : MonoBehaviour
    {
        [Tooltip("0 = P1(방장), 1 = P2")]
        [SerializeField] int slotIndex;
        [SerializeField] GameObject redModel;
        [SerializeField] GameObject blueModel;
        [Tooltip("팀을 안 골랐을 때 레드 모델에 씌울 회색 재질 (M_C1_Gray). 비우면 원래 색")]
        [SerializeField] Material redGray;
        [Tooltip("팀을 안 골랐을 때 블루 모델에 씌울 회색 재질 (M_C2_Gray). 비우면 원래 색")]
        [SerializeField] Material blueGray;

        Renderer[] redRenderers, blueRenderers;
        Material[][] redOriginal, blueOriginal;
        bool? grayShown;

        void Awake()
        {
            Cache(redModel, out redRenderers, out redOriginal);
            Cache(blueModel, out blueRenderers, out blueOriginal);
            Show(slotIndex == 0);
            SetGray(true);
        }

        static readonly int StandUpId = Animator.StringToHash("StandUp");
        bool standUpSent;

        // 게임 시작 연출: NetSession.Starting이 켜지면 두 PC 모두 모닥불에서 일어나는 트리거를 건다.
        // Animator에 "StandUp"(Trigger) 파라미터가 있을 때만. 앉기 루프는 컨트롤러 기본 상태로 둔다 (아트 팀장 세션 납품).
        void UpdateStandUp()
        {
            var s = NetSession.Instance;
            bool starting = s != null && s.Starting;
            if (starting == standUpSent) return;
            standUpSent = starting;
            foreach (var m in new[] { redModel, blueModel })
            {
                if (m == null) continue;
                foreach (var a in m.GetComponentsInChildren<Animator>(true))
                {
                    if (a.runtimeAnimatorController == null) continue;
                    bool has = false;
                    foreach (var p in a.parameters) if (p.nameHash == StandUpId) { has = true; break; }
                    if (!has) continue;
                    if (starting) a.SetTrigger(StandUpId); else a.ResetTrigger(StandUpId);
                }
            }
        }

        void Update()
        {
            var net = NetBootstrap.Instance;
            if (net == null) return;
            UpdateStandUp();
            var team = net.GetSlot(slotIndex).Team;
            Show(team == PlayerRole.A_Red || (team == PlayerRole.None && slotIndex == 0));
            SetGray(team == PlayerRole.None);
        }

        static void Cache(GameObject model, out Renderer[] renderers, out Material[][] original)
        {
            renderers = model != null ? model.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            original = new Material[renderers.Length][];
            for (int i = 0; i < renderers.Length; i++) original[i] = renderers[i].sharedMaterials;
        }

        void SetGray(bool gray)
        {
            if (grayShown == gray) return;
            grayShown = gray;
            Apply(redRenderers, redOriginal, gray ? redGray : null);
            Apply(blueRenderers, blueOriginal, gray ? blueGray : null);
        }

        static void Apply(Renderer[] renderers, Material[][] original, Material gray)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                if (gray == null) { renderers[i].sharedMaterials = original[i]; continue; }
                var mats = new Material[original[i].Length];
                for (int k = 0; k < mats.Length; k++) mats[k] = gray;
                renderers[i].sharedMaterials = mats;
            }
        }

        void Show(bool red)
        {
            if (redModel != null && redModel.activeSelf != red) redModel.SetActive(red);
            if (blueModel != null && blueModel.activeSelf == red) blueModel.SetActive(!red);
        }
    }
}
