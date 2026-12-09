#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z0~Z3 한 번에 통과하는 2인 봇 경로 (평가용). Play 중 DuoPlaytestStage2Route.RunFull("Stage2_eval/r3")
    // 끝나면 로그에 "표시 phaseE". 캡처는 Logs/DuoPlaytest/<folder>/, 조종 명령은 DuoPlaytest_조종단계.md 참고.
    public static class DuoPlaytestStage2Route
    {
        static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

        // Z1: 이웃 칸(대각선 포함)으로만 이어지는 안전 칸 경로 (가짜 칸을 가로지르지 않음)
        public static List<Vector2> GlassPath()
        {
            var g = Object.FindAnyObjectByType<GlassBridge>();
            var prev = new int[GlassBridge.TileCount]; for (int i = 0; i < prev.Length; i++) prev[i] = -2;
            var q = new Queue<int>();
            for (int c = 0; c < 5; c++) if (g.KindOf(c) != 0) { prev[c] = -1; q.Enqueue(c); }
            int end = -1;
            while (q.Count > 0)
            {
                int cur = q.Dequeue(), r = cur / 5, cc = cur % 5;
                if (r == GlassBridge.Rows - 1) { end = cur; break; }
                for (int dc = -1; dc <= 1; dc++)
                {
                    int nc = cc + dc; if (nc < 0 || nc > 4) continue;
                    int ni = (r + 1) * 5 + nc;
                    if (g.KindOf(ni) != 0 && prev[ni] == -2) { prev[ni] = cur; q.Enqueue(ni); }
                }
            }
            var list = new List<Vector2>();
            for (int i = end; i >= 0; i = prev[i]) list.Insert(0, TileXZ(g, i));
            return list;
        }

        // 칸 위치는 씬에서 읽는다 (2026-12-04: 줄 간격 5.85m·시작 쪽 3.5m 당김 — 숫자를 박지 않는다)
        public static Vector2 TileXZ(GlassBridge g, int index)
        {
            string n = "Glass_R" + (index / 5 + 1) + "_C" + (index % 5 + 1);
            foreach (var t in g.GetComponentsInChildren<Transform>(true))
                if (t.name == n) return new Vector2(t.position.x, t.position.z);
            return Vector2.zero;
        }

        static float TileHalf(GlassBridge g)
        {
            foreach (var t in g.GetComponentsInChildren<Transform>(true))
                if (t.name == "Glass_R1_C1") return t.lossyScale.x * 0.5f;
            return 1.7f;
        }

        // 줄 간격·틈은 씬에서 읽는다 (2026-12-09: 출발 바닥과 첫 줄 사이도 줄 사이와 같은 틈)
        static float RowZ(GlassBridge g, int row) => TileXZ(g, row * 5).y;
        static float GlassGap(GlassBridge g) => (RowZ(g, 1) - RowZ(g, 0)) - TileHalf(g) * 2f;
        // 출발 바닥 끝에서 0.4m 안쪽 (여기서 첫 줄로 뛴다)
        public static float DeckLaunchZ(GlassBridge g) => RowZ(g, 0) - TileHalf(g) - GlassGap(g) - 0.4f;
        // 마지막 줄에서 뛰어 도착 바닥에 내릴 자리 (도착 바닥 시작 + 1m)
        public static float ArrivalLandZ(GlassBridge g) => RowZ(g, GlassBridge.Rows - 1) + TileHalf(g) + GlassGap(g) + 1.0f;

        // 줄 사이 틈은 걸어서 못 건넌다 → 지금 칸의 다음 칸 쪽 가장자리까지 걸어가(가운데는 그 칸 안에 둠) 달리며 점프.
        // 첫 칸도 출발 바닥 끝에서 뛰어 오른다 (호출 전에 출발 바닥 끝 DeckLaunchZ, 첫 칸 x 앞에 서 있어야 함)
        static string GlassCrossing(GlassBridge g, List<Vector2> path, float arrivalZ)
        {
            float half = TileHalf(g), edge = half - 0.4f;
            var sb = new StringBuilder();
            for (int i = 0; i < path.Count; i++)
            {
                if (i == 0) { sb.Append(string.Format(Ci, "jumpto {0:F1} {1:F1} 0.6; ", path[0].x, path[0].y)); continue; }
                Vector2 p = path[i - 1], n = path[i];
                float ex = p.x + Mathf.Clamp(n.x - p.x, -edge, edge);
                sb.Append(string.Format(Ci, "goto {0:F2} {1:F2} 0.3; jumpto {2:F1} {3:F1} 0.6; ", ex, p.y + edge, n.x, n.y));
                if (i == 2) sb.Append("SHOT");
            }
            var last = path[path.Count - 1];
            sb.Append(string.Format(Ci, "goto {0:F2} {1:F2} 0.3; jumpto {0:F1} {2:F1} 0.6", last.x, last.y + edge, arrivalZ));
            return sb.ToString();
        }

        // ===== Z1 온라인 추가 시험 (2026-12-04): 탑뷰 색 유리·안전 칸 가장자리·이음새·가짜 칸 가장자리 =====
        // 지금 배치에서 같은 줄의 가짜 칸·안전 칸 이웃 짝을 찾아 블루를 kind 자리로 옮긴다. 로그로 라운드 변화를 본다.
        //  edgeSafe: 안전 칸 안쪽 가장자리(경계 0.1m 안) 2.5초 → 시작점으로 (깨지면 안 됨)
        //  seam: 두 칸 사이 틈 가운데 / edgeFake: 가짜 칸 안쪽 가장자리 → 가짜 칸이 깨지고 둘 다 처음으로
        public static string Z1Place(string kind)
        {
            var g = Object.FindAnyObjectByType<GlassBridge>();
            if (g == null) return "유리 다리 없음";
            float half = TileHalf(g);
            for (int r = 0; r < GlassBridge.Rows; r++)
                for (int c = 0; c < 4; c++)
                {
                    int a = r * 5 + c, b = a + 1;
                    bool fa = g.KindOf(a) == 0, fb = g.KindOf(b) == 0;
                    if (fa == fb) continue;
                    int fake = fa ? a : b, safe = fa ? b : a;
                    Vector2 pf = TileXZ(g, fake), ps = TileXZ(g, safe);
                    float dir = Mathf.Sign(pf.x - ps.x); // 안전 → 가짜 방향
                    float x = kind == "edgeSafe" ? ps.x + dir * (half - 0.1f)
                            : kind == "edgeFake" ? pf.x - dir * (half - 0.1f)
                            : (pf.x + ps.x) * 0.5f;
                    string tp = string.Format(Ci, "tp {0:F2} 0.3 {1:F2}", x, ps.y);
                    string cmd = kind == "edgeSafe"
                        ? "@clear; marksuffix ; " + tp + "; wait 2.5; mark edgeSafeStood; tp 1.0 0.3 13.6; wait 1.5; grounded; mark edgeSafeDone"
                        : "@clear; marksuffix ; " + tp + "; wait 5; grounded; mark " + kind + "Done";
                    DuoPlaytest.Run("blue", cmd);
                    return $"블루 {kind} x={x:F2} z={ps.y:F2} 가짜={fake} 안전={safe} " + GlassState(g);
                }
            return "가짜·안전 이웃 짝 없음 " + GlassState(g);
        }

        public static string GlassState(GlassBridge g = null)
        {
            if (g == null) g = Object.FindAnyObjectByType<GlassBridge>();
            return g == null ? "-" : g.DebugLayout().Split('\n')[0];
        }

        // 탑뷰 색 유리: 레드가 먼저 관측 장치에서 E로 켜고 끈 뒤 블루가 같은 일을 한다. 판정은 두 PC의 [Glass] 로그
        public static void Z1TopViews()
        {
            DuoPlaytest.Run("red", "@clear; marksuffix ; wait 0.5; goto -0.6 8 0.4; goto -1.2 12.7 0.35; e; wait 2.5; mark redTopOn; wait 1; e; wait 2; mark redTopOff");
            DuoPlaytest.Run("blue", "@clear; marksuffix ; wait 0.5; goto 1.6 8 0.4; waitfor partnerLog redTopOff; goto 1.0 12.9 0.35; e; wait 2.5; mark blueTopOn; wait 1; e; wait 2; mark blueTopOff");
        }

        // 온라인 시험용 (2026-12-03): 블루가 Z1 첫 줄 가짜 칸을 밟아 떨어진다 → 재배치 + 둘 다 처음으로. "표시 z1fell"에서 끝.
        // 그다음 RunFull을 다시 부르면 새 배치로 경로를 짠다.
        public static string RunZ1Fail()
        {
            if (DuoPlaytest.Instance == null) { var r = DuoPlaytest.Begin(false, null); if (r != "OK") return r; }
            var g = Object.FindAnyObjectByType<GlassBridge>();
            int fake = -1;
            for (int c = 0; c < 5; c++) if (g.KindOf(c) == 0) { fake = c; break; }
            if (fake < 0) return "Z1 첫 줄에 가짜 칸 없음";
            var pf = TileXZ(g, fake);
            string x = pf.x.ToString("F1", Ci), z = pf.y.ToString("F1", Ci), dz = DeckLaunchZ(g).ToString("F2", Ci);
            // 관측 발판 끝에서 첫 줄 가짜 칸으로 뛰어 오른다 (2026-12-09: 발판과 첫 줄 사이도 2.45m 틈)
            DuoPlaytest.Run("blue", $"wait 0.5; goto 1.6 8 0.4; goto 1.0 {dz} 0.4; goto {x} {dz} 0.4; jumpto {x} {z} 0.6; wait 6; mark z1fell");
            DuoPlaytest.Run("red", "waitfor partnerLog z1fell");
            return "OK 가짜 칸 열=" + fake;
        }

        // 6단계 온라인 시험 순서 (2026-12-03, 오프라인에서도 같음): Z1 일부러 추락 → Z0~Z3 → Z5 함정 → 새 배치로 Z5~Z8(+Z7 추가 시험).
        // 표시(mark)를 기다리며 다음 경로를 보낸다. 로그 "[Seq]". 온라인에서는 메인 에디터에서 부른다 (클론 몫은 파일로 감).
        public static string RunOnlineSequence(string folder, bool shots = true)
        {
            DuoPlaytest.ShotFolder = folder;
            if (DuoPlaytest.Instance == null) { var r = DuoPlaytest.Begin(false, null); if (r != "OK") return r; }
            DuoPlaytest.Instance.StartCoroutine(Sequence(folder, shots));
            return "OK 순서 시작";
        }

        static System.Collections.IEnumerator Sequence(string folder, bool shots)
        {
            var duo = DuoPlaytest.Instance;
            void L(string m) { Debug.Log("[Seq] " + m); duo.Log("순서: " + m); }
            bool ok = true;
            System.Collections.IEnumerator WaitMark(string m, float timeout)
            {
                float t0 = Time.time;
                while (!duo.HasMark(m) && Time.time - t0 < timeout) yield return null;
                if (!duo.HasMark(m)) { L("중단 — 시간 초과: " + m + " / " + duo.Summary()); ok = false; }
            }
            L("1 Z1 일부러 추락 " + RunZ1Fail());
            yield return WaitMark("z1fell", 60f); if (!ok) yield break;
            yield return new WaitForSeconds(2f);
            L("2 Z0~Z3 " + RunFull(folder, shots));
            // Z2에서 누가 죽으면(수직 발판 추락 등) Z2 입구로 모아 다시 (최대 3번)
            string suf = ""; int attempt = 0;
            while (true)
            {
                // 실패 신호: 누가 죽음 또는 Z2 리셋 (온라인에서 방장 봇이 상대·자기 사망을 놓칠 때가 있어 리셋도 본다)
                float t0 = Time.time; int d0 = duo.TotalDeaths, z0 = duo.Z2Resets;
                while (!duo.HasMark("phaseE" + suf) && duo.TotalDeaths == d0 && duo.Z2Resets == z0 && Time.time - t0 < 420f) yield return null;
                if (duo.HasMark("phaseE" + suf)) break;
                if ((duo.TotalDeaths != d0 || duo.Z2Resets != z0) && attempt < 3)
                {
                    attempt++; suf = "#" + attempt;
                    L("Z2~Z3 다시 (" + attempt + "번째, 사망·리셋) " + duo.Summary());
                    yield return new WaitForSeconds(6f);
                    L(RunFull(folder, shots, true, suf));
                    continue;
                }
                L("중단 — Z0~Z3 끝나지 않음 / " + duo.Summary()); yield break;
            }
            yield return new WaitForSeconds(2f);
            // Z5 (기획 v1.0, 2026-12-06): 둘을 Z3 착지 발판으로 옮긴 뒤 포털 입장 → 레드 함정 시험 → 열쇠·단서·문 전환 → 봉인 → 포털 → Z6~Z8
            L("3 Z5~Z8 " + RunLate(folder, shots, false, false, true, false, true));
            yield return WaitMark("phaseZ8", 1500f); if (!ok) yield break;
            L("끝 " + duo.Summary());
        }

        // ===== 구역별 온라인 시험 (2026-12-03, 사용자 결정) =====
        // 구역마다 입구(체크포인트 자리)로 옮겨 따로 시작. 시간 제한을 넘기면 '봇 실패'로 적고 다음 구역으로 넘어간다.
        // 한 구역의 봇 실수가 전체를 멈추지 않게 — 판정은 두 에디터의 [Probe]·[Net] 비교(동기화)로 한다. 로그 "[Zone]".
        // only: 돌릴 구역만 (예 "Z2,Z3,Z6,Z7"). 비우면 전부
        static string onlyZones = "";
        public static string RunZones(string folder, bool shots = true, string only = "")
        {
            onlyZones = only;
            DuoPlaytest.ShotFolder = folder;
            if (DuoPlaytest.Instance == null) { var r = DuoPlaytest.Begin(false, null); if (r != "OK") return r; }
            DuoPlaytest.Instance.StopAllCoroutines();
            DuoPlaytest.ClearMarks();
            DuoPlaytest.Instance.StartCoroutine(Zones(folder, shots));
            return "OK 구역별 시작";
        }

        static System.Collections.IEnumerator Zones(string folder, bool shots)
        {
            var duo = DuoPlaytest.Instance;
            var result = new List<string>();
            void L(string m) { Debug.Log("[Zone] " + m); duo.Log("구역: " + m); }
            float zoneStart = 0f;
            System.Collections.IEnumerator Wait(string zone, float timeout, params string[] marks)
            {
                float t0 = Time.time;
                bool Done() { foreach (var m in marks) if (!duo.HasMark(m)) return false; return true; }
                while (!Done() && Time.time - t0 < timeout) yield return null;
                string r = Done() ? $"{zone} 통과 {Time.time - zoneStart:F0}s" : $"{zone} 봇 실패(시간 초과 {timeout:F0}s)";
                result.Add(r); L(r + " / " + duo.Summary());
            }
            void Begin(string zone, string info) { zoneStart = Time.time; L(zone + " 시작 " + info); }
            void Tp(string who, float x, float y, float z) => DuoPlaytest.Run(who, string.Format(Ci, "@clear; marksuffix ; tp {0:F1} {1:F1} {2:F1}; wait 1.5; grounded", x, y, z));

            bool On(string z) => onlyZones.Length == 0 || ("," + onlyZones + ",").Contains("," + z + ",");
            // Z1: 일부러 추락(재배치) → 새 배치로 Z0~Z1
            if (On("Z1")) {
            // 2026-12-04 추가: 탑뷰 색 유리 → 안전 칸 가장자리(안 깨짐) → 이음새·가짜 칸 가장자리(깨지고 둘 다 처음으로)
            Begin("Z1", "탑뷰 색 유리 " + GlassState());
            Z1TopViews();
            yield return Wait("Z1-a 탑뷰", 90f, "redTopOff", "blueTopOff");
            foreach (var kind in new[] { "edgeSafe", "seam", "edgeFake" })
            {
                yield return new WaitForSeconds(2f);
                Begin("Z1", kind + " " + Z1Place(kind));
                yield return Wait("Z1 " + kind, 40f, kind + "Done");
                L("Z1 " + kind + " 뒤 " + GlassState());
            }
            yield return new WaitForSeconds(2f);
            Begin("Z1", "일부러 추락 " + RunZ1Fail());
            yield return Wait("Z1 추락", 60f, "z1fell");
            yield return new WaitForSeconds(2f);
            Begin("Z1", "건너기 " + RunFull(folder, shots, false, "", "Z01"));
            yield return Wait("Z1", 240f, "redZ1done", "blueZ1done");
            }

            // Z2: 입구로 옮겨 시작. 누가 죽거나 Z2가 처음으로 돌아가면 2번까지 다시
            if (On("Z2")) {
            string suf = ""; int attempt = 0;
            Begin("Z2", RunFull(folder, shots, false, suf, "Z2"));
            while (true)
            {
                float t0 = Time.time; int d0 = duo.TotalDeaths, z0 = duo.Z2Resets;
                while (!duo.HasMark("phaseD" + suf) && duo.TotalDeaths == d0 && duo.Z2Resets == z0 && Time.time - t0 < 200f) yield return null;
                if (duo.HasMark("phaseD" + suf)) { result.Add($"Z2 통과 {Time.time - zoneStart:F0}s (다시 {attempt}번)"); L(result[result.Count - 1]); break; }
                if ((duo.TotalDeaths != d0 || duo.Z2Resets != z0) && attempt < 2)
                {
                    attempt++; suf = "#" + attempt;
                    L("Z2 다시 (" + attempt + "번째) " + duo.Summary());
                    yield return new WaitForSeconds(6f);
                    L(RunFull(folder, shots, false, suf, "Z2"));
                    continue;
                }
                result.Add("Z2 봇 실패 (다시 " + attempt + "번)"); L(result[result.Count - 1] + " / " + duo.Summary()); break;
            }
            }

            // Z3: 입구로 옮겨 상자 계단·밧줄 구조
            if (On("Z3")) {
            yield return new WaitForSeconds(2f);
            Begin("Z3", RunFull(folder, shots, false, "", "Z3"));
            yield return Wait("Z3", 240f, "phaseE", "blueDone");
            }

            // Z5 (기획 v1.0, 2026-12-06): 포털 입장 → 레드 함정 시험(들어간 사람만 복귀) → 열쇠·단서·문 전환 → 봉인 → 포털 → Z6 입구
            if (On("Z5")) {
            yield return new WaitForSeconds(2f);
            var dm = Object.FindAnyObjectByType<DoorMaze>();
            L("Z5 배치 " + (dm != null ? dm.DebugDescribe() : "없음"));
            Begin("Z5", RunLate(folder, shots, false, false, true, false, false, true));
            yield return Wait("Z5", 480f, "z5done", "blueZ5done");
            }

            // Z6: 입구에서 차례로 건너기 (레드 먼저)
            if (On("Z6")) {
            Tp("red", -1.5f, 7.8f, 248f); Tp("blue", 1.5f, 7.8f, 248f);
            yield return new WaitForSeconds(3f);
            Begin("Z6", "");
            DuoPlaytest.Run("red", "z6cross; mark redZ6");
            DuoPlaytest.Run("blue", "waitfor partnerLog redZ6; z6cross; mark blueZ6");
            yield return Wait("Z6", 300f, "redZ6", "blueZ6");
            }

            // Z7B: 둘 다 기절 → 둘 다 체크포인트 (2026-12-04 2차 피드백). 롤러 오기 전 오르막 아래에서 동시에 맞은 것처럼
            if (On("Z7B")) {
            Tp("red", -1f, 12.15f, 307.9f); Tp("blue", 1f, 12.15f, 307.9f);
            yield return new WaitForSeconds(3f);
            Begin("Z7B", "둘 다 기절");
            DuoPlaytest.Run("red", "grounded; mark bsR; waitfor partnerLog bsB; stunhit; wait 4; mark bsDoneR");
            DuoPlaytest.Run("blue", "grounded; mark bsB; waitfor partnerLog bsR; stunhit; wait 4; mark bsDoneB");
            yield return Wait("Z7B", 60f, "bsDoneR", "bsDoneB");
            }

            // Z7: 오르기 → 아래로 돌아가 블루 엎드림·레드 서 있기 24초 → 다시 오르기
            if (On("Z7")) {
            Tp("red", -1f, 12.15f, 307.9f); Tp("blue", 1f, 12.15f, 307.9f);
            yield return new WaitForSeconds(3f);
            Begin("Z7", "");
            DuoPlaytest.Run("red", "z7climb; mark redZ7; waitfor partnerLog blueZ7; tp -1.5 10.65 307.9; wait 1.5; grounded; z7gap; goto -1.5 332.4 0.6; mark z7xr; waitfor partnerLog z7xb; log 서있기시작; wait 24; log 서있기끝; " + (shots ? "shot Z7_extra; " : "") + "z7climb; mark redZ7x");
            DuoPlaytest.Run("blue", "z7climb; mark blueZ7; waitfor partnerLog redZ7; tp 1.5 10.65 307.9; wait 1.5; grounded; z7gap; goto 1.5 332.4 0.6; prone on; mark z7xb; waitfor partnerLog z7xr; log 엎드림시작; wait 24; prone off; log 엎드림끝; z7climb; mark blueZ7x");
            yield return Wait("Z7", 420f, "redZ7x", "blueZ7x");
            }

            // Z8: 원형 홀 → 레드는 빨간 발판(-2,394.4), 블루는 파란 발판(2,394.4) → 선돌·마법의 돌 연출(약 6.5초) → CLEAR (2026-12-09)
            // Z7L: 같은 줄 시험 — 블루가 가운데 줄에서 엎드리고 레드가 그 뒤(아래)에 서서 45초.
            // 물건이 블루를 넘어가는지(방장 넘김 판정)와, 레드가 맞을 때 상대 색 물건이 잠깐 보이는지([Vis])를 한 번에 본다
            if (On("Z7L")) {
            Tp("red", -1f, 12.15f, 307.9f); Tp("blue", 1f, 12.15f, 307.9f);
            yield return new WaitForSeconds(3f);
            Begin("Z7L", "같은 줄 시험");
            DuoPlaytest.Run("red", "goto 0 325.4 0.4; mark laneR; waitfor partnerLog laneB; log 줄시험시작; wait 45; log 줄시험끝; mark laneDoneR");
            DuoPlaytest.Run("blue", "goto 0 332.4 0.4; prone on; mark laneB; waitfor partnerLog laneR; log 줄엎드림시작; wait 45; prone off; log 줄엎드림끝; mark laneDoneB");
            yield return Wait("Z7L", 120f, "laneDoneR", "laneDoneB");
            }

            if (On("Z8")) {
            Tp("red", -1f, 24.15f, 385.4f); Tp("blue", 1f, 24.15f, 385.4f);
            yield return new WaitForSeconds(3f);
            Begin("Z8", "");
            DuoPlaytest.Run("red", "goto -2 394.4 0.3; wait 8; " + (shots ? "look 0 400.4 10; shot Z8_clear; " : "") + "mark phaseZ8");
            DuoPlaytest.Run("blue", "goto 2 394.4 0.3; wait 8; mark blueZ8");
            yield return Wait("Z8", 90f, "phaseZ8", "blueZ8");
            }

            L("끝 — " + string.Join(" | ", result) + " / " + duo.Summary());
        }

        public static string RunFull(string folder, bool shots = true, bool fromZ2 = false, string suffix = "", string part = "all")
        {
            DuoPlaytest.ShotFolder = folder;
            if (DuoPlaytest.Instance == null)
            {
                var r = DuoPlaytest.Begin(false, null);
                if (r != "OK") return r;
            }
            var path = GlassPath();
            if (path.Count == 0) return "Z1 경로 없음";
            string S(string s) => shots ? s : "";
            // 줄 사이 2.45m 틈 → 점프로 건넌다. 2026-12-09: 출발 바닥~첫 줄도 같은 틈, 도착 바닥은 z 46.4~52 → 착지·출발 자리는 씬에서 계산
            var gb = Object.FindAnyObjectByType<GlassBridge>();
            string glass = GlassCrossing(gb, path, ArrivalLandZ(gb)), sx = path[0].x.ToString("F1", Ci);
            float launchZ = DeckLaunchZ(gb);
            // 관측 장치(x ±0.8, z 12~13) 옆에서 발판 앞끝으로 먼저 나온 뒤 첫 칸 앞으로 옆걸음
            string Approach(float side, float x) => string.Format(Ci, "goto {0:F1} {2:F2} 0.4; goto {1:F1} {2:F2} 0.4; ", side, x, launchZ);
            string z1Red = Approach(-1.2f, path[0].x) + $"look {sx} 40 20; " + glass.Replace("SHOT", S("shot Z1_bridge; ")) + "; goto -4 49.5 0.6; mark redCrossed; ";
            string z1Blue = "waitfor partnerLog redCrossed; " + Approach(1.0f, path[0].x) + glass.Replace("SHOT", "") + "; goto 2 49 0.6; mark blueCrossed; ";

            // 경로는 Z0~Z1 § Z2~Z3 두 부분. fromZ2면 Z2 입구로 옮겨 뒤쪽만 보낸다. 앞에 @clear(예전 명령 버림) + 표시 꼬리
            // part: all(전부) | Z01(Z0~Z1만) | Z2(Z2 입구로 옮겨 Z2만) | Z3(Z3 입구로 옮겨 Z3만) — 구역별 온라인 시험 (2026-12-03)
            void Send2(string who, string full)
            {
                int k = full.IndexOf('§'), k2 = full.IndexOf('¤');
                string z01 = full.Substring(0, k), z2 = full.Substring(k + 1, k2 - k - 1), z3 = full.Substring(k2 + 1);
                string head = "@clear; marksuffix " + suffix + "; ";
                bool red = who == "red";
                if (part == "Z01") DuoPlaytest.Run(who, head + z01 + (red ? "mark redZ1done" : "mark blueZ1done"));
                else if (part == "Z2" || (part == "all" && fromZ2)) DuoPlaytest.Run(who, head + (red ? "tp -1 3 61" : "tp 1 3 61") + "; wait 1.5; grounded; " + z2 + (part == "Z2" ? "" : z3));
                else if (part == "Z3") DuoPlaytest.Run(who, head + (red ? "tp -6 12 98" : "tp 6 12 98") + "; wait 1.5; grounded; " + z3);
                else DuoPlaytest.Run(who, head + z01 + z2 + z3);
            }
            Send2("blue", "wait 0.5; goto 1.6 8 0.4; waitfor partnerLog redAtConsole; goto 1.0 12.9 0.35; mark blueConsole; waitfor partnerLog topReq; e; wait 2.5; mark topOn; waitfor partnerLog topShot; wait 0.5; e; wait 2; mark topOff; " + z1Blue +
                "goto 1 50.5 0.5; goto 1 55 0.5; §goto 1 61 0.6; goto 14 63 0.4; waitfor partnerLog redOnR0; goto 14 65.3 0.3; waitfor platLow Neutral_Entry_Lift 2.25; goto 14 68 0.5; waitfor y 6.25; jumpto 12.4 70.4 0.5; mark blueWS1; " +
                "waitfor partnerLog redWS1; waitfor plat B2_Horizontal 12 73 0.8; jumpto 12 73 0.6; waitfor plat B2_Horizontal 3 73 0.5; jumpto 2.1 75.4 0.5; mark blueWS2; waitfor partnerLog redWS2; jumpto 6 78 0.8; jumpto 9.3 80.4 0.5; goto 9.0 79.6 0.3; mark blueWS3; " +
                "waitfor partnerLog redWS3; waitfor platLow B4_Vertical 7.1; jumpto 10 83 0.6; waitfor y 10.8; jumpto 13.4 85.4 0.5; mark blueWS4; waitfor partnerLog redWS4; waitfor plat B5_Horizontal 12 88 0.8; jumpto 12 88 0.6; waitfor plat B5_Horizontal 3 88 0.5; jumpto 2.1 90.4 0.5; mark blueWS5; " +
                "waitfor partnerLog redWS5; jumpto 6 93 0.8; mark blueB6; goto 6 98 0.6; mark blueDeck; waitfor partnerLog phaseD; ¤goto -20 99.5 0.6; goto -36 99 0.4; goto -39 95.2 0.3; face -39 96.6; e; waitfor holding ~4; mark blueShield; z3escort redReady; goto -52 97 0.5; " +
                // 2026-12-09 Z3 방패·불화살: 블루가 방패를 들고 레드를 호위(z3escort) → 레드가 받침대에 오르면 계단(앞 칸 → 뒤 칸 → 받침대) → 레드 머리 → 턱 → 개구멍(방패는 등) → 꽂기 → 밧줄.
                // 계단 앞 칸은 West 화살 줄(z 101.4) 위라 화살이 없는 때 오른다 (앞 칸 상자가 화살을 막지만 혹시 몰라)
                "goto -55 99.4 0.3; waitfor arrowfree -55 101.4 2.5; face -55 103; run 0 1 0.9 0.2; wait 0.5; run 0 1 0.5 0.05; wait 0.4; run 0 1 0.7 0.05; wait 0.5; grounded; goto -55 105.2 0.3; face -55 110; wait 0.4; run 0 1 0.45 0.02; wait 0.15; run 0 1 0.6 0.05; wait 0.8; " +
                "face -55 112; prone on; wait 0.6; run 0 1 1.2; run 0 1 1.5; prone off; jump; wait 1; mark blueUp; goto -59.8 121.5 0.4; goto -60.2 125.6 0.4; goto -64.25 125.9 0.3; goto -64.25 121.5 0.3 ~3; log 문닫힘시험; goto -64.25 126.8 0.3; goto -64.25 125.9 0.3; wait 0.3; e; waitfor z3open ~5; wait 2.5; " +
                // 2026-12-09 밧줄은 문 있는 남쪽 방(x -83~-62.5, z 110~123) 안. 꽂힌 방패(x -64.25, 문 바로 앞) 동쪽 틈(x -63.1)으로 드나든다
                "goto -63.1 125.9 0.3; goto -63.1 121.5 0.3; goto -76 116.5 0.8; face -76 115.5; e; goto -63.1 121.5 0.6; goto -63.1 125.9 0.3; goto -59 126.5 0.8; goto -40 114 1; goto -36 114.2 0.8; e; waitfor rope 2 ~20; waitfor partnerLog redWaiting; wait 0.5; e; waitfor rope 3 ~40; goto -30 119.5 0.6; mark blueDone");
            Send2("red", "wait 1; cam red; look 0 14; " + S("shot Z0_start; perf Z0_hall 4; ") + "goto -0.6 8 0.4; goto -1.2 12.7 0.35; mark redAtConsole; waitfor partnerLog blueConsole; look 0 30; " + S("shot Z1_console; ") + "cam blue; mark topReq; waitfor partnerLog topOn; " + S("shot Z1_topview; ") + "mark topShot; waitfor partnerLog topOff; cam red; " + z1Red +
                "waitfor partnerLog blueCrossed; " + S("look 0 30 15; perf Z1_arrival 4; ") + "goto -1 50.5 0.5; goto -1 55 0.5; §goto -1 61 0.6; goto -8 63 0.4; look -8 82 15; " + S("shot Z2_entry; ") + "goto -8 65.3 0.3; waitfor platLow R1_Vertical 2.35; goto -8 68 0.5; mark redOnR0; waitfor y 6.25; jumpto -12.4 70.4 0.5; mark redWS1; " +
                "waitfor partnerLog blueWS2; waitfor plat R2_Horizontal -12 73 0.8; jumpto -12 73 0.6; waitfor plat R2_Horizontal -3 73 0.5; jumpto -2.1 75.4 0.5; mark redWS2; waitfor partnerLog blueWS3; jumpto -6 78 0.8; jumpto -9.3 80.4 0.5; goto -9.0 79.6 0.3; mark redWS3; " +
                "waitfor partnerLog blueWS4; waitfor platLow R4_Vertical 7.1; jumpto -10 83 0.6; waitfor y 10.8; jumpto -13.4 85.4 0.5; mark redWS4; waitfor partnerLog blueWS5; waitfor plat R5_Horizontal -12 88 0.8; jumpto -12 88 0.6; waitfor plat R5_Horizontal -3 88 0.5; jumpto -2.1 90.4 0.5; mark redWS5; " +
                "waitfor partnerLog blueB6; jumpto -6 93 0.8; goto -6 98 0.6; mark redDeck; waitfor partnerLog blueDeck; look 0 75 25; " + S("shot Z2_deck; perf Z2_deck 4; ") + "mark phaseD; ¤" +
                // 2026-12-09 Z3: 레드가 상자 3개를 날라 쌓는 자리(앞 칸 1, 뒤 칸 2)에 G → 계단으로 받침대에 올라 블루의 발판이 된다. 불화살은 켠 채, 방패 든 블루가 호위(z3escort)한다.
                // 2026-12-09 상자 놓기 = 몸 앞 미리보기 자리(몸 반지름 0.4 + 0.1 + 상자 반폭 0.7 = 1.2m 앞). 뒤 아래(z 102.8) → 같은 자리에서 그 위 → 앞(z 101.35) 순서.
                // 세 번째 상자(-75, 79.6)는 East 화살 줄(z 80) 위라 화살이 막 지나간 뒤 들어간다 (호위가 다른 줄을 막다 늦으면 기절한 채 두 번 맞음, 2026-12-09 시험).
                // 받침대에서 내려와 구조 자리로 갈 때는 호위가 없어 South 화살 줄(x -44)을 화살이 없는 때 건넌다
                "waitfor partnerLog blueShield; goto -20 98.5 0.6; goto -36 97 0.4; look -58 96 12; " + S("shot Z3_entry; perf Z3_lower 4; ") +
                "goto -40 77.6 0.4; face -40 76; e; waitfor holding ~4; goto -55 98.2 0.4; goto -55 101.6 0.15; wait 0.3; g; waitfor z3slots 1 ~8; " +
                "goto -71 96.6 0.4; face -71 95; e; waitfor holding ~4; goto -55 98.2 0.4; goto -55 101.6 0.15; wait 0.3; g; waitfor z3slots 2 ~8; " +
                "goto -62 90 0.8; waitfor arrowfree -75 79.6 5.2; goto -75 79.6 0.4; face -75 78; e; waitfor holding ~4; goto -62 90 0.8; goto -55 98.2 0.4; goto -55 100.15 0.15; wait 0.3; g; waitfor z3slots 3 ~8; look -55 104 25; " + S("shot Z3_stairs; ") +
                "goto -55 99.4 0.3; face -55 103; run 0 1 0.9 0.2; wait 0.5; run 0 1 0.5 0.05; wait 0.4; run 0 1 0.7 0.05; wait 0.5; grounded; goto -55 107.6 0.3; face -55 110; mark redReady; waitfor partnerLog blueUp; goto -55 104.5 0.4; goto -49 104.5 0.5; waitfor arrowfree -44 104.8 2.5; goto -40 105 0.5; goto -36 107.0 0.4; mark redWaiting; waitfor rope 3; " +
                "look -20 118 15; " + S("shot Z3_rescued; ") + "goto -33 118.8 0.8; goto -12 118 0.5; look 0 118 30; " + S("shot Z3_bridge; perf Z3_upper 4; ") + "goto -8 118 0.4; jumpto -4 118 0.8; wait 1.5; grounded; look -5 112 35; " + S("shot Z3_landing; ") + "mark phaseE");
            return "OK Z1경로=" + glass.Replace("SHOT", "");
        }

        // ================= Z5~Z8 (2026-12-02) =================
        // Z3 착지 발판(phaseE 뒤)에서 이어서 Z8 CLEAR까지. waitPhaseE면 Z0~Z3 경로가 끝나길 기다린다.
        // 끝나면 로그에 "표시 phaseZ8". Z6·Z7은 봇 복합 명령(z6cross·z7climb)이 실패해도 다시 시도한다.
        // Z5 (기획 v1.0, 2026-12-06): 앞마당 포털 E → 지금 상태에서 모델이 푼 경로(이동·문 전환)를 차례로 따라가며
        //   도착한 방의 열쇠를 줍고 단서를 읽는다 → 출구 방 봉인 E → 둘 다 출구 포털. 한 번에 한 사람만 움직인다(문 끼임 방지).
        // 선택:
        //  trapTest      — 입장 뒤 레드가 열린 길로 함정 방에 들어가 들어간 사람만 돌아오는지 본 뒤 이어서 푼다.
        //  fromForecourt — 둘이 이미 앞마당에 있을 때(막힘 재시작 직후 등) Z3 착지 발판으로 옮기지 않는다.
        //  z7Extra       — 둘 다 Z7 꼭대기에 오른 뒤 아래로 돌아가 블루 엎드림·레드 서 있기 24초 → 다시 올라 Z8.
        public static string RunLate(string folder, bool shots = true, bool waitPhaseE = false, bool eval = false, bool trapTest = false, bool fromForecourt = false, bool z7Extra = false, bool stopAfterZ5 = false)
        {
            DuoPlaytest.ShotFolder = folder;
            string E(string s) => eval ? s : ""; // 5단계 평가용 추가 측정 지점
            if (DuoPlaytest.Instance == null)
            {
                var r = DuoPlaytest.Begin(false, null);
                if (r != "OK") return r;
            }
            var dm = Object.FindAnyObjectByType<DoorMaze>();
            if (dm == null || dm.State == null || !dm.State.Ready) return "Z5 미로 준비 안 됨";
            string S(string s) => shots ? s : "";
            string F2(float v) => v.ToString("F1", Ci);
            string G(Vector3 v, string tol) => $"goto {F2(v.x)} {F2(v.z)} {tol}; ";

            // 앞에 @clear(예전 명령 버림)와 표시 꼬리 초기화 (Z2 재시도에서 꼬리가 붙었을 수 있음)
            // waitPhaseE(RunAll): 앞서 넣은 Z0~Z3 명령 뒤에 이어 붙인다 — @clear를 붙이면 그 명령이 지워져 둘 다 출발 자리에서 600초 기다렸다 (2026-12-09)
            string head = (waitPhaseE && !fromForecourt ? "" : "@clear; ") + "marksuffix ; ";
            var red = new StringBuilder(head + (fromForecourt ? "wait 1; " : waitPhaseE ? "waitfor partnerLog phaseE; " : "tp -2 6.3 118; wait 0.4; grounded; "));
            // waitPhaseE: Z0~Z3 경로 끝에 블루는 Z3 위층(-30,119.5)에 남는다 → 레드처럼 다리를 건너 착지 발판으로 내려온다
            var blue = new StringBuilder(head + (fromForecourt ? "wait 1; " : waitPhaseE ? "waitfor partnerLog phaseE; goto -12 118.4 0.5; goto -8 118.4 0.4; jumpto -4 118.4 0.8; wait 1.5; grounded; " : "tp 2 6.3 118; wait 0.4; grounded; "));
            string z5 = Z5Script(dm, red, blue, shots, eval, trapTest, fromForecourt);
            if (!z5.StartsWith("OK")) return z5;
            if (stopAfterZ5)
            {
                red.Append("waitfor maze cleared; waitfor cp 5; mark z5done");
                blue.Append("waitfor maze cleared; waitfor cp 5; mark blueZ5done");
                DuoPlaytest.Run("red", red.ToString());
                DuoPlaytest.Run("blue", blue.ToString());
                return z5;
            }
            // 통과 → 화면 암전 후 Z6 입구로 옮겨짐
            red.Append("waitfor maze cleared; waitfor cp 5; wait 1; " + S("look 0 270 10; shot Z6_entry; perf Z6_entry 4; ") + "z6cross; " + E("look 0 255 10; shot Z6_back; perf Z6_back 4; ") + "mark redZ6; ");
            blue.Append("waitfor maze cleared; waitfor cp 5; waitfor partnerLog redZ6; z6cross; mark blueZ6; ");
            // Z7: 레드 왼쪽, 블루 오른쪽 대피 홈을 따라
            red.Append("waitfor partnerLog blueZ6; goto -1 307.9 0.6; " + S("look 0 354.4 15; shot Z7_bottom; perf Z7_bottom 4; ") + "z7climb; " + E("look 0 334.4 20; shot Z7_top; perf Z7_top 4; ") + "mark redZ7; ");
            blue.Append("goto 1 307.9 0.6; z7climb; mark blueZ7; ");
            if (z7Extra)
            {
                // 아래로 돌아가 블루는 통로에서 엎드려(방장 PC 넘김 판정), 레드는 서서(상대 색 물건 맞기·잠깐 보이기) 24초 → 다시 오르기
                red.Append("waitfor partnerLog blueZ7; tp -1.5 10.65 307.9; wait 1.5; grounded; z7gap; goto -1.5 332.4 0.6; mark z7xr; waitfor partnerLog z7xb; log 서있기시작; wait 24; log 서있기끝; " + S("shot Z7_extra; ") + "z7climb; mark redZ7x; ");
                blue.Append("waitfor partnerLog redZ7; tp 1.5 10.65 307.9; wait 1.5; grounded; z7gap; goto 1.5 332.4 0.6; prone on; mark z7xb; waitfor partnerLog z7xr; log 엎드림시작; wait 24; prone off; log 엎드림끝; z7climb; mark blueZ7x; ");
            }
            // Z8: 둘 다 꼭대기에 서면 입구 문이 내려간다(2초, 2026-12-09) → 원형 홀 → 각자 자기 색 발판 → 선돌·마법의 돌 → CLEAR
            red.Append((z7Extra ? "waitfor partnerLog blueZ7x; " : "waitfor partnerLog blueZ7; ") + "wait 3; goto -1 384.4 0.6; " + S("look 0 400.4 10; shot Z8_hall; perf Z8_hall 4; ") + "goto -2 394.4 0.3; wait 8; " + S("shot Z8_clear; ") + "mark phaseZ8");
            blue.Append((z7Extra ? "waitfor partnerLog redZ7x; " : "waitfor partnerLog redZ7; ") + "wait 3; goto 1 384.4 0.6; goto 2 394.4 0.3; wait 8; mark blueZ8");
            DuoPlaytest.Run("red", red.ToString());
            DuoPlaytest.Run("blue", blue.ToString());
            return z5;
        }

        // Z5 봇 대본 (기획 v1.0). 배치는 시드로 정해지므로 대본을 만들 때 경로를 다 계산한다.
        static string Z5Script(DoorMaze dm, StringBuilder red, StringBuilder blue, bool shots, bool eval, bool trapTest, bool fromForecourt)
        {
            string S(string x) => shots ? x : "";
            string F2(float f) => f.ToString("F1", Ci);
            string G(Vector3 p, string tol) => $"goto {F2(p.x)} {F2(p.z)} {tol}; ";
            var st = dm.State; var sn = st.Snap;
            var m = new DoorMazeModel(st.Seed, dm.KeyCount, dm.TrapCount, dm.RedOpenFirst);
            var bots = new[] { red, blue };
            int[] room = { sn.RoomA, sn.RoomB };
            int open = sn.Open, keys = sn.Keys, clues = sn.Clues, step = 0;
            var log = new List<string>();

            // 1) 앞마당 포털 E → 각자 시작 방
            for (int a = 0; a < 2; a++)
            {
                if (sn.HasEntered(a)) continue;
                var front = dm.EntryFront(a);
                var b = bots[a];
                if (!fromForecourt) b.Append(a == 0 ? "goto -9 127 0.6; goto -9 133.4 0.6; " : "goto 9 127 0.6; goto 9 133.4 0.6; ");
                if (a == 0) b.Append(S("look 18 134 15; shot Z5_forecourt; "));
                b.Append(G(front, "0.5") + $"e; waitfor maze entered {1 << a}; wait 0.8; grounded; mark z5in{a}; ");
                bots[1 - a].Append($"waitfor partnerLog z5in{a}; ");
                room[a] = m.Starts[a];
            }
            red.Append(S($"look {F2(dm.Center(room[0]).x)} {F2(dm.Center(room[0]).z + 12f)} 10; shot Z5_startroom; perf Z5_room 4; "));

            // 방에 도착한 사람이 열쇠를 줍고 단서를 읽는다
            void Collect(int a)
            {
                var b = bots[a]; var c = dm.Center(room[a]);
                int k = m.KeyIndexIn(room[a]);
                if (k >= 0 && (keys & (1 << k)) == 0)
                {
                    var kp = dm.DebugKeyPosition(k);
                    b.Append(G(c, "1.2") + G(new Vector3(kp.x - 2.4f, 0f, kp.z + 0.4f), "0.5") + "e; wait 0.6; ");
                    keys |= 1 << k; log.Add((a == 0 ? "레드" : "블루") + "열쇠" + k);
                }
                for (int n = 0; n < m.ClueRooms.Length; n++)
                {
                    if (m.ClueRooms[n] != room[a] || (clues & (1 << n)) != 0) continue;
                    var cp = dm.DebugCluePosition(n);
                    b.Append(G(c, "1.2") + G(new Vector3(cp.x, 0f, cp.z - 2.2f), "0.5") + "e; wait 0.6; " + (n == 0 ? S("shot Z5_clue; ") : "") + "e; ");
                    clues |= 1 << n;
                }
                b.Append(G(c, "1.2"));
            }
            // 한 사람이 다음 방으로 (다른 사람은 기다림)
            void Move(int a, int dest, bool trap)
            {
                var b = bots[a]; int e = m.Edge(room[a], dest);
                var d = dm.DebugDoorPosition(e); var dir = (dm.Center(dest) - dm.Center(room[a])).normalized;
                b.Append(G(dm.Center(room[a]), "1.2") + G(d - dir * 3f, "0.7"));
                // 함정: 걸어서 목표 지점을 노리면 돌아올 때마다 다시 걸어 들어간다 → 문 안쪽으로 한 번만 옮긴다
                if (trap) { var t = d + dir * 3f; b.Append($"tp {F2(t.x)} 6.3 {F2(t.z)}; "); }
                else { b.Append(G(d + dir * 5f, "0.7")); room[a] = dest; }
            }
            void Sync(int a) { step++; bots[a].Append($"mark z5s{step}; "); bots[1 - a].Append($"waitfor partnerLog z5s{step}; "); }

            for (int a = 0; a < 2; a++) { Collect(a); Sync(a); }
            if (shots) { red.Append($"{G(dm.DebugRemainsPosition(0) + new Vector3(-1.6f, 0f, 0f), "0.5")}e; wait 0.8; shot Z5_map; e; "); }

            // 2) 함정 시험: 레드가 열린 문만으로 함정 방 옆까지 → 함정 방에 들어감 → 직전 방으로 돌아옴
            if (trapTest)
            {
                int[] best = null; int trapRoom = -1;
                var prev = new int[DoorMazeModel.Rooms];
                for (int i = 0; i < prev.Length; i++) prev[i] = -1;
                var q = new Queue<int>(); q.Enqueue(room[0]); prev[room[0]] = room[0];
                while (q.Count > 0 && best == null)
                {
                    int r = q.Dequeue();
                    for (int e = 0; e < DoorMazeModel.Edges; e++)
                    {
                        int n = m.From[e] == r ? m.To[e] : m.To[e] == r ? m.From[e] : -1;
                        if (n < 0 || m.Color[e] != open) continue;
                        if (m.Trap[n])
                        {
                            var path = new List<int>(); for (int x = r; ; x = prev[x]) { path.Add(x); if (x == room[0]) break; }
                            path.Reverse(); best = path.ToArray(); trapRoom = n; break;
                        }
                        if (prev[n] >= 0) continue;
                        prev[n] = r; q.Enqueue(n);
                    }
                }
                if (best != null)
                {
                    for (int i = 1; i < best.Length; i++) Move(0, best[i], false);
                    Move(0, trapRoom, true);
                    red.Append($"waitfor maze warp red {sn.WarpA + 2}; wait 1; grounded; " + S("shot Z5_trap_back; ") + "log Z5함정복귀; ");
                    log.Add("함정R" + (trapRoom + 1) + "(R" + (best[best.Length - 1] + 1) + "에서)");
                    Collect(0); Sync(0);
                }
                else log.Add("함정시험생략(열린 길로 닿는 함정 없음)");
            }

            // 3) 지금 상태에서 열쇠를 다 줍고 출구에 모이는 경로
            var sol = m.Solve(room[0], room[1], open, keys, sn.Spent, true) ?? m.Solve(room[0], room[1], open, keys, sn.Spent, false);
            if (sol == null) return "Z5 경로 없음 " + dm.DebugDescribe();
            bool centralDone = false;
            foreach (int cmd in sol)
            {
                if (cmd < 200)
                {
                    int a = cmd / 100, dest = cmd % 100;
                    Move(a, dest, false);
                    if (eval && !centralDone && a == 0 && (dest == 5 || dest == 6 || dest == 9 || dest == 10))
                    { centralDone = true; red.Append(S("shot Z5_central; ") + "perf Z5_central 4; "); }
                    Collect(a); Sync(a);
                }
                else
                {
                    int a = (cmd - 200) / 24, e = (cmd - 200) % 24;
                    int other = m.From[e] == room[a] ? m.To[e] : m.From[e];
                    var d = dm.DebugDoorPosition(e); var dir = (dm.Center(other) - dm.Center(room[a])).normalized;
                    bots[a].Append(G(dm.Center(room[a]), "1.2") + G(d - dir * 1.6f, "0.4") + (step < 6 ? S("shot Z5_door; ") : "") + $"e; waitfor maze open {1 - open}; wait 0.8; ");
                    open = 1 - open;
                    Sync(a);
                }
            }

            // 4) 출구 방 봉인 → 둘 다 출구 포털
            var ex = dm.Center(m.Exit);
            red.Append(G(ex + new Vector3(0f, 0f, -2.2f), "0.5") + "e; waitfor maze unlocked; wait 0.8; " + S("look " + F2(ex.x) + " " + F2(ex.z + 4.5f) + " 6; shot Z5_exit_portal; ") + "mark z5seal; ");
            blue.Append("waitfor partnerLog z5seal; ");
            var portal = dm.DebugExitPortalPosition();
            red.Append(G(portal + new Vector3(-0.6f, 0f, 0f), "0.5"));
            blue.Append(G(portal + new Vector3(0.6f, 0f, 0f), "0.5"));
            return $"OK Z5 시드={st.Seed} 시작=R{m.Starts[0] + 1}/R{m.Starts[1] + 1} 출구=R{m.Exit + 1} 경로 {sol.Count}수 {string.Join(" ", log)}";
        }

        // 5단계 평가 정지 캡처 (Z5~Z8). 지점마다 레드·블루 시점(역할별 마법 오브젝트 보임 포함) + 레드 4방향.
        // 파일: <이름>_red.png, <이름>_blue.png(블루 시점), <이름>_N/E/S/W_red.png. 끝나면 "표시 viewsDone"
        public static string RunViews(string folder)
        {
            DuoPlaytest.ShotFolder = folder;
            if (DuoPlaytest.Instance == null)
            {
                var r = DuoPlaytest.Begin(false, null);
                if (r != "OK") return r;
            }
            // 이름, 서 있을 곳(x,y,z), 바라볼 곳(x,z), 세로각
            var pts = new (string n, Vector3 p, Vector2 look, float pitch)[]
            {
                ("V_Z3Z5_link", new Vector3(0f, 6.3f, 120f), new Vector2(0f, 140f), 12f),
                ("V_Z5_forecourt", new Vector3(-9f, 6.3f, 131f), new Vector2(-18f, 150f), 10f),
                ("V_Z5_room0", new Vector3(-18f, 6.3f, 141f), new Vector2(-18f, 158f), 10f),
                ("V_Z5_room5", new Vector3(6f, 6.3f, 165f), new Vector2(6f, 180f), 10f),
                ("V_Z6_entry", new Vector3(0f, 9.3f, 244f), new Vector2(0f, 270f), 10f),
                ("V_Z6_exit", new Vector3(0f, 10.65f, 298.4f), new Vector2(0f, 314.4f), 12f),
                ("V_Z7_bottom", new Vector3(0f, 10.65f, 311.4f), new Vector2(0f, 354.4f), 15f),
                ("V_Z7_top", new Vector3(0f, 22.65f, 376.4f), new Vector2(0f, 400.4f), 10f),
                ("V_Z8_hall", new Vector3(0f, 22.65f, 386.4f), new Vector2(0f, 400.4f), 10f),
            };
            string F1(float v) => v.ToString("F1", Ci);
            var red = new StringBuilder("wait 1; ");
            var blue = new StringBuilder("wait 1; ");
            for (int i = 0; i < pts.Length; i++)
            {
                var (n, p, look, pitch) = pts[i];
                string lk = $"look {F1(look.x)} {F1(look.y)} {F1(pitch)}; ";
                red.Append($"tp {F1(p.x - 0.8f)} {F1(p.y)} {F1(p.z)}; wait 1; grounded; cam red; role red; {lk}shot {n}; mark v{i}r; waitfor partnerLog v{i}b; cam red; role red; ");
                foreach (var (d, dx, dz) in new[] { ("N", 0f, 20f), ("E", 20f, 0f), ("S", 0f, -20f), ("W", -20f, 0f) })
                    red.Append($"look {F1(p.x + dx)} {F1(p.z + dz)} 8; shot {n}_{d}; ");
                blue.Append($"waitfor partnerLog v{i}r; tp {F1(p.x + 0.8f)} {F1(p.y)} {F1(p.z)}; wait 1; grounded; cam blue; role blue; {lk}shot {n}; mark v{i}b; ");
            }
            red.Append("role red; mark viewsDone");
            DuoPlaytest.Run("red", red.ToString());
            DuoPlaytest.Run("blue", blue.ToString());
            return "OK 지점 " + pts.Length;
        }

        // Z0 → Z8 한 번에
        public static string RunAll(string folder, bool shots = true)
        {
            var r = RunFull(folder, shots);
            if (!r.StartsWith("OK")) return r;
            return r + " / " + RunLate(folder, shots, true);
        }
    }
}
#endif
