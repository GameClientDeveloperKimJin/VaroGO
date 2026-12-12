using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 매달림 구출 QTE (ui_4.md). 구하는 사람이 E로 손을 잡으면 매달린 사람 PC가 QTE를 시작하고,
    // 두 화면 모두 같은 GameClock 시각으로 링을 그린다. 각자 자기 화면에서 E를 눌러 판정(성공 구간 안/밖)을 정하고,
    // 매달린 PC가 둘 다 성공 → 끌어올리기 / 한 명이라도 실패·시간 초과 → 손을 놓고 떨어짐.
    // UI(1안 링 등)는 TryGetRescueQteView로 값만 읽는다.
    public partial class PlayerController
    {
        public struct RescueQteView
        {
            public float Progress;       // 링 진행 0~1 (준비 중에는 음수)
            public float Target, Window; // 성공 구간 가운데·반폭
            public bool IAmHanger;
            public int MyResult, PartnerResult, Outcome; // 0 아직, 1 성공, 2 실패
            public float OutcomeAge;     // 판정 뒤 지난 시간 (초)
            public PlayerRole MyRole, PartnerRole;
            public int Variant;          // 1 링, 2 합류 슬라이더, 3 진자, 4 세로 게이지
            public int Attempt, MaxAttempts; // 몇 번째 기회 / 전체 기회
            public bool Retry;           // 실패했지만 기회가 남아 곧 다시 한다
            public Vector3 Anchor;       // 맞잡은 손 (월드)
            public Vector3 MyPos, PartnerPos; // 두 캐릭터 몸 가운데 (월드, 4안 세로 게이지)
            public float MyPressT;       // 내가 E를 누른 순간의 진행 t (안 눌렀으면 -1)
        }

        IRescueQteState qteNet;
        bool qteNetResolved;
        LocalRescueQteState qteLocal;
        PlayerRole ledgeRescueFrom = PlayerRole.None;
        int qteSeenSeq;      // 구하는 쪽: 손 잡는 자세를 잡은 QTE 번호
        int myPressSeq;      // 내가 이미 누른 QTE 번호 (한 번만)
        int myPressResult;
        float myPressT = -1f;
        readonly System.Collections.Generic.List<GameObject> qteUis = new System.Collections.Generic.List<GameObject>();
        bool qteUiBuilt;

        IRescueQteState QteState
        {
            get
            {
                if (!qteNetResolved) { qteNetResolved = true; qteNet = GetComponent<IRescueQteState>(); }
                if (GameServices.IsOnline) return qteNet != null && qteNet.Ready ? qteNet : null;
                return qteLocal ??= new LocalRescueQteState();
            }
        }

        static double QteNow => GameServices.Clock != null ? GameServices.Clock.Now : Time.timeAsDouble;

        float QteTotal => tuning.rescueQteLead + tuning.rescueQteDuration + tuning.rescueQteGrace;

        // 진행 중 (판정 전). 오래된 값(매달린 사람이 나감 등)은 끝난 것으로 본다
        bool QteLive(IRescueQteState s) =>
            s != null && s.Seq > 0 && s.Outcome == 0 && QteNow - s.StartTime < QteTotal + 2f;

        int MaxAttempts => Mathf.Max(1, tuning.rescueQteAttempts);

        // 실패했지만 기회가 남아 있다 → 매달린 PC가 곧 다음 기회를 시작한다
        bool QteRetryPending(IRescueQteState s) =>
            s != null && s.Seq > 0 && s.Outcome == 2 && Mathf.Max(1, s.Attempt) < MaxAttempts
            && QteNow - s.OutcomeTime < tuning.rescueQteRetryDelay + 2f;

        // 판정 뒤 결과 표시 중
        bool QteHolding(IRescueQteState s) =>
            s != null && s.Seq > 0 && s.Outcome != 0 && QteNow - s.OutcomeTime <= tuning.rescueQteResultHold;

        float QteProgress(IRescueQteState s) =>
            (float)((QteNow - (s.StartTime + tuning.rescueQteLead)) / Mathf.Max(0.1f, tuning.rescueQteDuration));

        int QteJudge(IRescueQteState s)
        {
            float t = QteProgress(s);
            if (t < 0f) return 0; // 아직 링이 안 움직임: 무시
            return Mathf.Abs(t - tuning.rescueQteTarget) <= tuning.rescueQteWindow ? 1 : 2;
        }

        // ---------- 매달린 쪽 (판정 권한) ----------

        // UpdateHang에서. 끌어올릴 요청이 왔을 때 QTE를 시작했으면 true (false면 예전처럼 바로 올라간다)
        bool QteBegin()
        {
            if (!tuning.ledgeRescueQte) return false;
            var s = QteState;
            if (s == null) return false;
            if (QteLive(s)) return true; // 이미 진행 중 (늦게 온 E는 버린다)
            if (QteRetryPending(s)) return true; // 다음 기회를 기다리는 중 (새로 시작하지 않는다)
            s.Begin(QteNow, ledgeRescueFrom, PickQteVariant(), 1);
            return true;
        }

        // 이번 구출 화면 시안. 매달린 PC가 뽑아 공유 상태에 넣으므로 두 화면이 같다
        int PickQteVariant()
        {
            var uis = tuning.rescueQteUis;
            int force = tuning.rescueQteForceVariant;
            if (force >= 1 && uis != null && force <= uis.Length && uis[force - 1] != null) return force;
            int count = 0;
            if (uis != null) foreach (var u in uis) if (u != null) count++;
            if (count == 0) return 1;
            int pick = Random.Range(0, count);
            for (int i = 0; i < uis.Length; i++)
                if (uis[i] != null && pick-- == 0) return i + 1;
            return 1;
        }

        // UpdateHang에서 매 틱. 판정이 나서 올라가거나 떨어졌으면 true
        bool UpdateQteHanger()
        {
            var s = QteState;
            if (QteRetryPending(s))
            {
                // 실패 표시를 잠깐 보여 준 뒤 같은 화면으로 다음 기회. 그동안 손은 놓지 않는다
                if (QteNow - s.OutcomeTime >= tuning.rescueQteRetryDelay)
                    s.Begin(QteNow, s.Rescuer, s.Variant, Mathf.Max(1, s.Attempt) + 1);
                return false;
            }
            if (!QteLive(s)) return false;
            int h = s.HangerResult, r = s.RescuerResult;
            if (!GameServices.IsOnline)
            {
                // 혼자 테스트: 조종하지 않는 쪽(더미)은 상대가 누르면 성공으로 본다
                var rescuer = Partner;
                if (!IsLocal && h == 0 && r != 0) h = 1;
                if ((rescuer == null || !rescuer.IsLocal) && r == 0 && h != 0) r = 1;
            }
            int outcome = 0;
            if (h == 2 || r == 2) outcome = 2;
            else if (h == 1 && r == 1) outcome = 1;
            else if (QteNow - s.StartTime > QteTotal) outcome = 2; // 시간 안에 못 누름
            if (outcome == 0) return false;
            s.SetOutcome(outcome, QteNow);
            if (outcome == 1)
            {
                if (bound && stunned) Free(); // 기절: 깨어남
                else StartClimb(true);
                return true;
            }
            if (Mathf.Max(1, s.Attempt) < MaxAttempts) return false; // 기회 남음: 매달린 채 다음 기회
            if (bound && stunned) return true; // 기절: 기회를 다 써도 그대로 기절 (파트너가 E로 다시 시도)
            ReleaseLedge();
            return true;
        }

        // 매달리지 않게 됐는데(죽음·순간이동 등) QTE가 남아 있으면 실패로 닫는다
        void UpdateQteOwnerSafety()
        {
            if (hanging || (bound && stunned) || (!IsLocal && GameServices.IsOnline)) return;
            var s = QteState;
            if (QteLive(s)) s.SetOutcome(2, QteNow);
        }

        void QtePressHanger()
        {
            var s = QteState;
            if (!QteLive(s) || myPressSeq == s.Seq) return;
            int res = QteJudge(s);
            if (res == 0) return;
            myPressSeq = s.Seq;
            myPressResult = res;
            myPressT = QteProgress(s);
            s.SetHangerResult(res);
        }

        // ---------- 구하는 쪽 ----------

        // 파트너가 나를 구하는 사람으로 QTE를 진행 중이면 그 상태
        IRescueQteState PartnerQte(bool includeHold)
        {
            var p = Partner;
            if (p == null) return null;
            var s = p.QteState;
            if (s == null || s.Seq == 0 || s.Rescuer != Role) return null;
            // 다음 기회를 기다리는 동안에도 구하는 사람은 손을 잡은 채 서 있는다
            return QteLive(s) || QteRetryPending(s) || (includeHold && QteHolding(s)) ? s : null;
        }

        // TryLedgeRescue에서. QTE 중이면 E를 타이밍 입력으로 쓴다
        bool TryQtePressRescuer()
        {
            if (!IsLocal) return false;
            var s = PartnerQte(true);
            if (s == null) return false;
            if (s.Outcome == 0 && myPressSeq != s.Seq)
            {
                int res = QteJudge(s);
                if (res != 0)
                {
                    myPressSeq = s.Seq;
                    myPressResult = res;
                    myPressT = QteProgress(s);
                    rescuePressedAt = Time.time; // 성공해서 파트너가 올라오면 끌어올리기 자세 (PlayPullUp)
                    s.SendRescuerResult(s.Seq, res);
                }
            }
            return true; // QTE 중 E는 다른 상호작용으로 넘기지 않는다
        }

        // Simulate에서 UpdatePullUp 전에. 구하는 동안 손 잡는 자리에 서서 움직이지 않는다
        void UpdateQteRescuer()
        {
            if (!IsLocal || hanging || climbing || bound) return;
            var s = PartnerQte(false);
            if (s == null) return;
            if (qteSeenSeq != s.Seq)
            {
                qteSeenSeq = s.Seq;
                if (Partner.IsStunned) StartWakePose(Partner);
                else StartPullUpPose(Partner);
            }
            if (pullUpUntil < simTime + 0.1f) pullUpUntil = simTime + 0.1f;
        }

        // ---------- UI ----------

        // 시안 4종 화면을 모두 만들어 두고, 각 화면은 View.Variant가 자기 번호일 때만 켜진다
        void EnsureQteUi()
        {
            if (qteUiBuilt || !IsLocal || tuning.rescueQteUis == null) return;
            qteUiBuilt = true;
            for (int i = 0; i < tuning.rescueQteUis.Length; i++)
            {
                var prefab = tuning.rescueQteUis[i];
                if (prefab == null) continue;
                var go = Instantiate(prefab);
                go.name = prefab.name + " (" + name + ")";
                var ui = go.GetComponent<RescueQteUIBase>();
                if (ui != null) ui.Bind(this, i + 1);
                qteUis.Add(go);
            }
            if (tuning.rescuePromptUi != null)
            {
                var go = Instantiate(tuning.rescuePromptUi);
                go.name = tuning.rescuePromptUi.name + " (" + name + ")";
                var prompt = go.GetComponent<LedgeRescuePromptUI>();
                if (prompt != null) prompt.Bind(this);
                qteUis.Add(go);
                hasRescuePromptUi = true;
            }
            if (tuning.thornPromptUi != null)
            {
                var go = Instantiate(tuning.thornPromptUi);
                go.name = tuning.thornPromptUi.name + " (" + name + ")";
                var prompt = go.GetComponent<ThornRescuePromptUI>();
                if (prompt != null) prompt.Bind(this);
                qteUis.Add(go);
                hasThornPromptUi = true;
            }
            if (tuning.interactPromptUi != null)
            {
                var go = Instantiate(tuning.interactPromptUi);
                go.name = tuning.interactPromptUi.name + " (" + name + ")";
                var prompt = go.GetComponent<InteractPromptUI>();
                if (prompt != null) prompt.Bind(this);
                qteUis.Add(go);
            }
            if (tuning.zipRopeUi != null)
            {
                var go = Instantiate(tuning.zipRopeUi);
                go.name = tuning.zipRopeUi.name + " (" + name + ")";
                var zip = go.GetComponent<ZipRopeUI>();
                if (zip != null) zip.Bind(this);
                qteUis.Add(go);
            }
            if (tuning.zipRideUi != null)
            {
                var go = Instantiate(tuning.zipRideUi);
                go.name = tuning.zipRideUi.name + " (" + name + ")";
                var ride = go.GetComponent<ZipRideUI>();
                if (ride != null) ride.Bind(this);
                qteUis.Add(go);
            }
            if (tuning.rockfallUi != null)
            {
                var go = Instantiate(tuning.rockfallUi);
                go.name = tuning.rockfallUi.name + " (" + name + ")";
                var rock = go.GetComponent<RockfallUI>();
                if (rock != null) rock.Bind(this);
                qteUis.Add(go);
            }
            if (tuning.hangPromptUi != null)
            {
                var go = Instantiate(tuning.hangPromptUi);
                go.name = tuning.hangPromptUi.name + " (" + name + ")";
                var hang = go.GetComponent<HangReleasePromptUI>();
                if (hang != null) hang.Bind(this);
                qteUis.Add(go);
                hasHangPromptUi = true; // 임시 회색 글상자(Gimmicks.cs OnGUI) 숨김
            }
        }

        bool hasRescuePromptUi, hasThornPromptUi;

        // ---------- 관전 화면 (멀티뷰) ----------

        /// <summary>관전자 PC에서 이 플레이어 시점의 화면을 그리는 중. 구출 화면은 내 캐릭터가 아니어도 값을 읽는다</summary>
        public bool SpectatorViewed { get; private set; }
        /// <summary>관전자 PC: 이 플레이어 시점을 그리는 카메라. 관전 중이 아니면 null</summary>
        public Camera SpectatorCamera { get; private set; }

        // 내 화면에만 보이던 연출 상태 (NetPlayer가 관전 화면용으로 보낸다)
        public bool TopViewing { get; set; }  // 수정구 탑뷰 보는 중 (TopViewConsole)
        public int MazeReading { get; set; }  // 미로에서 읽는 창 (DoorMaze). 0 = 없음
        readonly System.Collections.Generic.List<GameObject> spectatorUis = new System.Collections.Generic.List<GameObject>();

        /// <summary>관전자 PC: 이 플레이어 시점의 구출 화면(QTE 4종·가시 묶임)을 그 카메라 영역에 띄운다. null이면 지운다</summary>
        public void SetSpectatorView(Camera cam)
        {
            foreach (var go in spectatorUis) if (go != null) Destroy(go);
            spectatorUis.Clear();
            SpectatorViewed = cam != null;
            SpectatorCamera = cam;
            if (cam == null || tuning == null) return;
            if (tuning.rescueQteUis != null)
                for (int i = 0; i < tuning.rescueQteUis.Length; i++)
                {
                    var prefab = tuning.rescueQteUis[i];
                    if (prefab == null) continue;
                    var go = Instantiate(prefab);
                    go.name = prefab.name + " (관전 " + name + ")";
                    var ui = go.GetComponent<RescueQteUIBase>();
                    if (ui != null) { ui.Bind(this, i + 1); ui.BindSpectator(cam); }
                    SpectatorCanvas.Attach(go, cam);
                    spectatorUis.Add(go);
                }
            if (tuning.thornPromptUi != null)
            {
                var go = Instantiate(tuning.thornPromptUi);
                go.name = tuning.thornPromptUi.name + " (관전 " + name + ")";
                var prompt = go.GetComponent<ThornRescuePromptUI>();
                if (prompt != null) prompt.Bind(this);
                SpectatorCanvas.Attach(go, cam);
                spectatorUis.Add(go);
            }
        }

        // 가시 묶임 안내 (ThornRescuePromptUI): 0 숨김, 1 내가 묶임 "동료를 기다려요", 2 묶인 동료 옆 "가시 풀기 [A]⇄[D]"
        public int ThornPromptMode
        {
            get
            {
                // 관전 화면: 묶인 쪽 안내만 (연타 수는 동기화되지 않는다)
                if (SpectatorViewed) return !dead && IsBound && !TryGetRescueQteView(out _) ? 1 : 0;
                if (!IsLocal || dead || PlayerInputReader.Blocked || PlayerInputReader.MenuOpen || PlayerInputReader.PauseOpen) return 0;
                if (TryGetRescueQteView(out _)) return 0;
                return bound ? 1 : rescuing ? 2 : 0;
            }
        }

        // 화면 아래 E 안내 알약 (LedgeRescuePromptUI) 문구. 우선순위는 E 처리 순서(TryCarryInteract)와 같다.
        // 매달린 사람 화면·QTE 중·묶임(ThornRescuePromptUI)에는 안 띄운다. 돌 줍기는 돌 위 상호작용 표시(InteractPromptUI)
        public bool TryGetKeyPrompt(out string prefix, out string action)
        {
            prefix = action = null;
            if (!IsLocal || dead || PlayerInputReader.Blocked || PlayerInputReader.MenuOpen || PlayerInputReader.PauseOpen) return false;
            if (bound || rescuing || hanging || climbing || TryGetRescueQteView(out _)) return false;
            if (ledgeRescuer) action = Partner != null && Partner.IsStunned ? "깨우기" : "끌어올리기";
            else if (carried != null)
            {
                // 던지는 물건 = [E] 던지기 + [G] 놓기. 던지지 않는 물건(상자·방패) = 쓸 곳 근처면 [E] 꽂기 등 + [G] 내려놓기, 아니면 [G] 내려놓기만
                if (puttingDown) action = null;
                else if (carried.CanThrow) action = "던지기";
                else action = carried.HeldUseLabel(this) ?? carried.DropLabel;
            }
            else if (grabbedPushable != null)
            {
                prefix = grabbedPushable.RequiredPushers >= 2 && !grabbedPushable.VisiblyMoving
                    ? "무거워요! 파트너도 잡고 같은 방향으로 같이 밀어요" : "앞으로 걸어 밀기";
                action = "놓기";
            }
            else if (grounded && FindPushable() != null) action = "잡기";
            return action != null;
        }

        /// <summary>두 번째 키 안내 (E 알약 옆에 띄울 것): 돌을 들고 있으면 놓기 키(기본 G) + "놓기". 없으면 false</summary>
        public bool TryGetSecondKeyPrompt(out string key, out string action)
        {
            key = action = null;
            if (!TryGetKeyPrompt(out _, out _) || carried == null || puttingDown || FirstKeyIsDrop) return false;
            key = input != null ? input.DropKeyName : "G";
            action = carried.DropLabel;
            return true;
        }

        // 첫 알약이 E가 아니라 놓기 키인가 (던지지 않는 물건을 들고, 쓸 곳이 근처에 없을 때)
        bool FirstKeyIsDrop => carried != null && !puttingDown && !carried.CanThrow && carried.HeldUseLabel(this) == null
            && !ledgeRescuer && grabbedPushable == null;

        /// <summary>첫 알약의 키 글자 (보통 E)</summary>
        public string FirstKeyName => FirstKeyIsDrop ? (input != null ? input.DropKeyName : "G") : "E";

        bool HasQteUi => qteUis.Count > 0;

        // 코스 씬을 바로 Play하면 일시정지 메뉴(타이틀에서 따라오는 공용 UI)가 없다 → 하나 만든다.
        // 이미 있으면(타이틀부터 시작) 아무것도 안 한다. 중복은 PersistentUI가 막는다
        void EnsurePauseMenu()
        {
            if (IsLocal && tuning.partnerLostSkin != null) UI.PartnerLostOverlay.ApplySkin(tuning.partnerLostSkin); // 같은 스킨이면 바로 돌아온다
            if (!IsLocal || tuning.pauseMenuUi == null || UI.PauseMenu.Exists) return;
            var go = Instantiate(tuning.pauseMenuUi);
            go.name = tuning.pauseMenuUi.name;
        }

        void OnDestroyQteUi()
        {
            foreach (var go in qteUis) if (go != null) Destroy(go);
            qteUis.Clear();
            foreach (var go in spectatorUis) if (go != null) Destroy(go);
            spectatorUis.Clear();
        }

        public bool TryGetRescueQteView(out RescueQteView v)
        {
            v = default;
            if ((!IsLocal && !SpectatorViewed) || dead) return false;
            IRescueQteState s = null;
            bool hanger = false;
            var own = QteState;
            if (own != null && own.Seq > 0 && (QteLive(own) || QteRetryPending(own) || QteHolding(own))) { s = own; hanger = true; }
            else s = PartnerQte(true);
            if (s == null) return false;

            var partner = Partner;
            v.Progress = QteProgress(s);
            v.Target = tuning.rescueQteTarget;
            v.Window = tuning.rescueQteWindow;
            v.IAmHanger = hanger;
            v.Variant = s.Variant > 0 ? s.Variant : 1;
            v.Attempt = Mathf.Max(1, s.Attempt);
            v.MaxAttempts = MaxAttempts;
            v.Retry = QteRetryPending(s);
            v.Outcome = s.Outcome;
            v.OutcomeAge = s.Outcome != 0 ? (float)(QteNow - s.OutcomeTime) : 0f;
            v.MyRole = Role;
            v.PartnerRole = partner != null ? partner.Role : PlayerRole.None;
            int mine = hanger ? s.HangerResult : s.RescuerResult;
            if (mine == 0 && myPressSeq == s.Seq) mine = myPressResult; // 상대 PC에 도착하기 전에도 내 입력은 바로 보인다
            v.MyResult = mine;
            v.PartnerResult = hanger ? s.RescuerResult : s.HangerResult;
            var hangerPc = hanger ? this : partner;
            var rescuerPc = hanger ? partner : this;
            v.MyPressT = myPressSeq == s.Seq ? myPressT : -1f;
            v.MyPos = BodyPoint();
            v.PartnerPos = partner != null ? partner.BodyPoint() : v.MyPos;
            v.Anchor = hangerPc != null && rescuerPc != null
                ? (hangerPc.HandPoint() + rescuerPc.HandPoint()) * 0.5f
                : HandPoint();
            return true;
        }

        // 몸 가운데 (발 + 키의 절반)
        Vector3 BodyPoint()
        {
            float h = cc != null ? cc.height : 1.8f;
            return transform.position + Vector3.up * h * 0.5f;
        }

        // 양손 가운데 (휴머노이드가 아니면 머리 높이)
        Vector3 HandPoint()
        {
            if (animator != null && animator.isHuman)
            {
                var l = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                var r = animator.GetBoneTransform(HumanBodyBones.RightHand);
                if (l != null && r != null) return (l.position + r.position) * 0.5f;
                if (r != null) return r.position;
            }
            float h = cc != null ? cc.height : 1.8f;
            return transform.position + Vector3.up * h * 0.9f;
        }
    }
}
