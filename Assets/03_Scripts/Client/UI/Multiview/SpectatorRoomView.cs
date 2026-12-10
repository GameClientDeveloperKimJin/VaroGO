using System.Collections.Generic;
using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaroGO.Net;
using VaroGO.Net.Lobby;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// 대기실(RoomPanel) 관전 표시 (2026-12-11, 기획서 v0.2 05 대기실). RoomPanel에 붙는다.
    /// 서버 값(NetBootstrap)을 읽기만 한다. 팀·준비·시작 동작은 그대로 서버 LobbyUI.
    /// 관전자 화면: "관전 중" 보라 태그, 방 코드·복사·스팀 초대(CodeBar) 숨김, 좌하단 팀·준비 자리에 안내 문구, 우하단 관전자 목록.
    /// 플레이어 화면: 관전자 수 칩(0명이면 숨김, 누르면 닉네임 툴팁), 관전자 입장·퇴장 토스트(LobbyMessageView).
    /// </summary>
    public class SpectatorRoomView : MonoBehaviour
    {
        [Header("관전자 화면")]
        [SerializeField] GameObject spectatingTag;
        [SerializeField] GameObject guidePanel;
        [SerializeField] GameObject listPanel;
        [SerializeField] TMP_Text listTitle;
        [SerializeField] TMP_Text[] listRows;
        [Header("관전자에게 숨길 것")]
        [SerializeField] GameObject codeBar;
        [SerializeField] GameObject teamReadyPanel;
        [Header("플레이어 화면")]
        [SerializeField] Button chip;
        [SerializeField] TMP_Text chipText;
        [SerializeField] GameObject tooltip;
        [SerializeField] TMP_Text tooltipText;

        [Header("문구")]
        [SerializeField] string meSuffix = " (관전)";
        [SerializeField] string emptySlot = "빈 자리";
        [SerializeField] string joinToast = "{0} 님이 관전을 시작했어요";
        [SerializeField] string leaveToast = "{0} 님이 관전을 그만뒀어요";
        [SerializeField] Color emptyColor = new Color32(94, 56, 26, 110);
        [SerializeField] Color nameColor = new Color32(94, 56, 26, 255);

        readonly List<PlayerRef> shown = new List<PlayerRef>();
        readonly Dictionary<PlayerRef, string> names = new Dictionary<PlayerRef, string>();
        readonly Dictionary<PlayerRef, float> pendingJoin = new Dictionary<PlayerRef, float>(); // 닉네임 기다리는 입장 토스트 (최대 2초)
        const float NickWait = 2f;
        bool baseline, wasSpectator;
        LobbyMessageView messages;

        void Awake()
        {
            if (chip != null) chip.onClick.AddListener(() => { if (tooltip != null) tooltip.SetActive(!tooltip.activeSelf); });
            if (tooltip != null) tooltip.SetActive(false);
        }

        void OnEnable()
        {
            baseline = false;
            shown.Clear();
            names.Clear();
            pendingJoin.Clear();
            Apply(false, null);
        }

        void OnDisable()
        {
            // 방을 나가면 숨겼던 것 되돌림
            if (wasSpectator) Apply(false, null);
        }

        void Update()
        {
            var net = NetBootstrap.Instance;
            bool spectator = net != null && net.IsLocalSpectator;
            var list = net != null ? net.Spectators : null;
            Apply(spectator, list);
            if (net != null && list != null) Toasts(net, list, spectator);
        }

        void Apply(bool spectator, IReadOnlyList<PlayerRef> list)
        {
            if (spectator != wasSpectator || !baseline)
            {
                SetActive(spectatingTag, spectator);
                SetActive(guidePanel, spectator);
                SetActive(listPanel, spectator);
                SetActive(codeBar, !spectator);
                SetActive(teamReadyPanel, !spectator);
                if (!spectator && tooltip != null) tooltip.SetActive(false);
                wasSpectator = spectator;
            }
            int count = list != null ? list.Count : 0;
            var net = NetBootstrap.Instance;
            int max = net != null ? net.SpectatorMax : 2;

            // 플레이어 화면: 관전자 칩
            bool chipOn = !spectator && count > 0;
            if (chip != null) SetActive(chip.gameObject, chipOn);
            if (!chipOn && tooltip != null && tooltip.activeSelf) tooltip.SetActive(false);
            if (chipText != null) chipText.text = $"관전 {count}";
            if (tooltipText != null && list != null)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < list.Count; i++) { if (i > 0) sb.Append('\n'); sb.Append(Nick(net, list[i])); }
                tooltipText.text = sb.ToString();
            }

            // 관전자 화면: 목록
            if (!spectator) return;
            if (listTitle != null) listTitle.text = $"관전 {count} / {max}";
            if (listRows == null) return;
            PlayerRef me = net != null && net.Runner != null ? net.Runner.LocalPlayer : PlayerRef.None;
            for (int i = 0; i < listRows.Length; i++)
            {
                var row = listRows[i];
                if (row == null) continue;
                bool has = list != null && i < list.Count;
                row.text = !has ? emptySlot : list[i] == me ? Nick(net, list[i]) + meSuffix : Nick(net, list[i]);
                row.color = has ? nameColor : emptyColor;
            }
        }

        // 플레이어 화면에서만: 관전자 입장·퇴장 토스트
        void Toasts(NetBootstrap net, IReadOnlyList<PlayerRef> list, bool spectator)
        {
            if (!baseline)
            {
                baseline = true;
                Remember(net, list);
                return;
            }
            if (!spectator)
            {
                foreach (var p in list)
                    if (!shown.Contains(p) && !pendingJoin.ContainsKey(p)) pendingJoin[p] = Time.unscaledTime;
                // 닉네임이 오면(또는 2초 지나면) 입장 토스트
                if (pendingJoin.Count > 0)
                {
                    var done = new List<PlayerRef>();
                    foreach (var kv in pendingJoin)
                    {
                        if (!Contains(list, kv.Key)) { done.Add(kv.Key); continue; }
                        bool hasNick = !string.IsNullOrWhiteSpace(net.NicknameOf(kv.Key));
                        if (!hasNick && Time.unscaledTime - kv.Value < NickWait) continue;
                        Toast(string.Format(joinToast, Nick(net, kv.Key)));
                        done.Add(kv.Key);
                    }
                    foreach (var p in done) pendingJoin.Remove(p);
                }
                foreach (var p in shown)
                    if (!Contains(list, p)) Toast(string.Format(leaveToast, names.TryGetValue(p, out var n) ? n : "관전자"));
            }
            Remember(net, list);
        }

        void Remember(NetBootstrap net, IReadOnlyList<PlayerRef> list)
        {
            shown.Clear();
            foreach (var p in list)
            {
                shown.Add(p);
                names[p] = Nick(net, p);
            }
        }

        void Toast(string text)
        {
            if (messages == null) messages = FindFirstObjectByType<LobbyMessageView>();
            if (messages != null) messages.ShowToast(text);
        }

        static string Nick(NetBootstrap net, PlayerRef p)
        {
            string n = net != null ? net.NicknameOf(p) : null;
            return string.IsNullOrWhiteSpace(n) ? "관전자" : n;
        }

        static bool Contains(IReadOnlyList<PlayerRef> list, PlayerRef p)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == p) return true;
            return false;
        }

        static void SetActive(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on) go.SetActive(on);
        }
    }
}
