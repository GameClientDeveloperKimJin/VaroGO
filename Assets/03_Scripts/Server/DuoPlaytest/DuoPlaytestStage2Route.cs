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
            var prev = new int[30]; for (int i = 0; i < 30; i++) prev[i] = -2;
            var q = new Queue<int>();
            for (int c = 0; c < 5; c++) if (g.KindOf(c) != 0) { prev[c] = -1; q.Enqueue(c); }
            int end = -1;
            while (q.Count > 0)
            {
                int cur = q.Dequeue(), r = cur / 5, cc = cur % 5;
                if (r == 5) { end = cur; break; }
                for (int dc = -1; dc <= 1; dc++)
                {
                    int nc = cc + dc; if (nc < 0 || nc > 4) continue;
                    int ni = (r + 1) * 5 + nc;
                    if (g.KindOf(ni) != 0 && prev[ni] == -2) { prev[ni] = cur; q.Enqueue(ni); }
                }
            }
            var list = new List<Vector2>();
            for (int i = end; i >= 0; i = prev[i]) list.Insert(0, new Vector2(-7.2f + 3.6f * (i % 5), 23.8f + 3.6f * (i / 5)));
            return list;
        }

        public static string RunFull(string folder, bool shots = true)
        {
            DuoPlaytest.ShotFolder = folder;
            var r = DuoPlaytest.Begin(false, null);
            if (r != "OK") return r;
            var path = GlassPath();
            if (path.Count == 0) return "Z1 경로 없음";
            string S(string s) => shots ? s : "";
            var sb = new StringBuilder();
            for (int i = 0; i < path.Count; i++) { sb.Append(string.Format(Ci, "goto {0:F1} {1:F1} 0.5; ", path[i].x, path[i].y)); if (i == 2) sb.Append("SHOT"); }
            sb.Append(string.Format(Ci, "goto {0:F1} 46.5 0.6", path[path.Count - 1].x));
            string glass = sb.ToString(), sx = path[0].x.ToString("F1", Ci);
            string z1Red = $"goto {sx} 21 0.4; look {sx} 40 20; " + glass.Replace("SHOT", S("shot Z1_bridge; ")) + "; goto -4 47.5 0.6; mark redCrossed; ";
            string z1Blue = $"waitfor partnerLog redCrossed; goto {sx} 21 0.4; " + glass.Replace("SHOT", "") + "; goto 2 47 0.6; mark blueCrossed; ";

            DuoPlaytest.Run("blue", "wait 0.5; goto 1.6 8 0.4; waitfor partnerLog redAtConsole; goto 1.0 16.4 0.35; mark blueConsole; waitfor partnerLog topReq; e; wait 2.5; mark topOn; waitfor partnerLog topShot; wait 0.5; e; wait 2; mark topOff; " + z1Blue +
                "goto 1 50.5 0.5; goto 1 55 0.5; goto 1 61 0.6; goto 14 63 0.4; waitfor partnerLog redOnR0; goto 14 65.3 0.3; waitfor platLow Neutral_Entry_Lift 2.25; goto 14 68 0.5; waitfor y 6.2; jumpto 12.4 70.4 0.5; mark blueWS1; " +
                "waitfor partnerLog redWS1; waitfor plat B2_Horizontal 12 73 0.8; jumpto 12 73 0.6; waitfor plat B2_Horizontal 3 73 0.5; jumpto 2.1 75.4 0.5; mark blueWS2; waitfor partnerLog redWS2; jumpto 6 78 0.8; jumpto 9.3 80.4 0.5; mark blueWS3; " +
                "waitfor partnerLog redWS3; waitfor platLow B4_Vertical 7.1; jumpto 10 83 0.6; waitfor y 10.8; jumpto 13.4 85.4 0.5; mark blueWS4; waitfor partnerLog redWS4; waitfor plat B5_Horizontal 12 88 0.8; jumpto 12 88 0.6; waitfor plat B5_Horizontal 3 88 0.5; jumpto 2.1 90.4 0.5; mark blueWS5; " +
                "waitfor partnerLog redWS5; jumpto 6 93 0.8; mark blueB6; goto 6 98 0.6; mark blueDeck; waitfor partnerLog phaseD; goto -20 99.5 0.6; goto -36 99 0.4; goto -54.2 84.5 0.4; goto -54.2 85.6 0.25; face -54.2 90; mark blueAt2; waitfor partnerLog redAt2; e; wait 0.3; run 0 1 9; e; goto -52 97 0.5; waitfor partnerLog redReady; " +
                "goto -55.3 96.6 0.3; jumpto -55.3 99.3 0.5; jumpto -55.2 102 0.5; jumpto -55 104.6 0.5; jumpto -55 107.5 0.5; wait 0.3; jumpto -55 109 0.45; wait 0.8; prone on; wait 0.5; goto -55 112.8 0.3; prone off; jump; wait 1; mark blueUp; " +
                "goto -64 126.5 0.8; goto -76 126.5 1.2; e; goto -64 126.5 0.8; goto -59 126.5 0.8; goto -40 114 1; goto -36 114.2 0.8; e; waitfor partnerLog redWaiting; e; waitfor rope 3; goto -30 119.5 0.6; mark blueDone");
            DuoPlaytest.Run("red", "wait 1; cam red; look 0 14; " + S("shot Z0_start; perf Z0_hall 4; ") + "goto -0.6 8 0.4; goto -1.2 16.2 0.35; mark redAtConsole; waitfor partnerLog blueConsole; look 0 30; " + S("shot Z1_console; ") + "cam blue; mark topReq; waitfor partnerLog topOn; " + S("shot Z1_topview; ") + "mark topShot; waitfor partnerLog topOff; cam red; " + z1Red +
                "waitfor partnerLog blueCrossed; " + S("look 0 30 15; perf Z1_arrival 4; ") + "goto -1 50.5 0.5; goto -1 55 0.5; goto -1 61 0.6; goto -8 63 0.4; look -8 82 15; " + S("shot Z2_entry; ") + "goto -8 65.3 0.3; waitfor platLow R1_Vertical 2.35; goto -8 68 0.5; mark redOnR0; waitfor y 6.1; jumpto -12.4 70.4 0.5; mark redWS1; " +
                "waitfor partnerLog blueWS2; waitfor plat R2_Horizontal -12 73 0.8; jumpto -12 73 0.6; waitfor plat R2_Horizontal -3 73 0.5; jumpto -2.1 75.4 0.5; mark redWS2; waitfor partnerLog blueWS3; jumpto -6 78 0.8; jumpto -9.3 80.4 0.5; mark redWS3; " +
                "waitfor partnerLog blueWS4; waitfor platLow R4_Vertical 7.1; jumpto -10 83 0.6; waitfor y 10.8; jumpto -13.4 85.4 0.5; mark redWS4; waitfor partnerLog blueWS5; waitfor plat R5_Horizontal -12 88 0.8; jumpto -12 88 0.6; waitfor plat R5_Horizontal -3 88 0.5; jumpto -2.1 90.4 0.5; mark redWS5; " +
                "waitfor partnerLog blueB6; jumpto -6 93 0.8; goto -6 98 0.6; mark redDeck; waitfor partnerLog blueDeck; look 0 75 25; " + S("shot Z2_deck; perf Z2_deck 4; ") + "mark phaseD; " +
                "goto -20 98.5 0.6; goto -36 97 0.4; look -58 96 12; " + S("shot Z3_entry; perf Z3_lower 4; ") + "goto -55.8 84.5 0.4; goto -55.8 85.6 0.25; face -55.8 90; mark redAt2; waitfor partnerLog blueAt2; e; wait 0.3; run 0 1 9; e; " +
                "goto -50 84 0.5; goto -41 84 0.5; goto -41 86 0.3; goto -41.9 86 0.2; face -50 86; e; wait 0.3; run -1 0 6.9; e; goto -52 83.4 0.4; goto -55 83.4 0.3; goto -55 84.2 0.2; face -55 90; e; wait 0.3; run 0 1 9.5; e; look -55 104 25; " + S("shot Z3_stairs; ") +
                "goto -55.3 96.6 0.3; jumpto -55.3 99.3 0.5; jumpto -55.2 102 0.5; jumpto -55 105 0.5; goto -55 107.5 0.3; face -55 112; mark redReady; waitfor partnerLog blueUp; goto -55 104.5 0.4; goto -49 104.5 0.5; goto -40 105 0.5; goto -36 107.6 0.4; mark redWaiting; waitfor rope 3; " +
                "look -20 118 15; " + S("shot Z3_rescued; ") + "goto -33 118.8 0.8; goto -12 118 0.5; look 0 118 30; " + S("shot Z3_bridge; perf Z3_upper 4; ") + "goto -8 118 0.4; jumpto -4 118 0.8; wait 1.5; grounded; look -5 112 35; " + S("shot Z3_landing; ") + "mark phaseE");
            return "OK Z1경로=" + glass.Replace("SHOT", "");
        }

        // ================= Z5~Z8 (2026-12-02) =================
        // Z3 착지 발판(phaseE 뒤)에서 이어서 Z8 CLEAR까지. waitPhaseE면 Z0~Z3 경로가 끝나길 기다린다.
        // 끝나면 로그에 "표시 phaseZ8". Z6·Z7은 봇 복합 명령(z6cross·z7climb)이 실패해도 다시 시도한다.
        public static string RunLate(string folder, bool shots = true, bool waitPhaseE = false)
        {
            DuoPlaytest.ShotFolder = folder;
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

            var red = new StringBuilder(waitPhaseE ? "waitfor partnerLog phaseE; " : "tp -2 6.3 118; wait 0.4; grounded; ");
            var blue = new StringBuilder(waitPhaseE ? "waitfor partnerLog phaseE; " : "tp 2 6.3 118; wait 0.4; grounded; ");
            // Z3 착지 → 앞마당 → 각자 시작 방
            red.Append("goto -9 127 0.6; goto -9 134 0.6; " + S("look 20 134 15; shot Z5_forecourt; ") + "goto -18 134 0.6; goto -18 145 0.8; mark redIn5; waitfor partnerLog blueIn5; " + S("look -18 157 10; shot Z5_startroom; perf Z5_room 4; "));
            blue.Append("goto 9 127 0.6; goto 9 134 0.6; goto 54 134 0.6; goto 54 145 0.8; mark blueIn5; ");

            // 미로: 블루가 열린 빨강 문으로 레드에게 합류 → 둘이 출구까지 (닫힌 문은 그 색 담당이 연다)
            var v = new DoorMazeModel(dm.State.Seed);
            v.Restore(dm.State.OpenMask, dm.State.Credit, dm.State.MovedMask, 0, 3);
            var meet = v.Path(3, 0, true);
            int cur = 3;
            for (int i = 1; i < meet.Length; i++)
            {
                int nx = meet[i], e = v.Edge(cur, nx); var d = dm.DebugDoorPosition(e);
                var dir = (dm.Center(nx) - dm.Center(cur)).normalized;
                blue.Append(G(d - dir * 3f, "0.7") + G(d + dir * 4f, "0.7"));
                v.TryMove(1, nx); cur = nx;
            }
            var c0 = dm.Center(0);
            blue.Append($"goto {F2(c0.x + 3f)} {F2(c0.z)} 1.0; mark met5; ");
            red.Append("waitfor partnerLog met5; ");
            var path = v.Path(0, v.Exit, false);
            cur = 0;
            for (int i = 1; i < path.Length; i++)
            {
                int nx = path[i], e = v.Edge(cur, nx); var d = dm.DebugDoorPosition(e);
                var dir = (dm.Center(nx) - dm.Center(cur)).normalized; var lat = new Vector3(-dir.z, 0f, dir.x);
                if (!v.Open[e])
                {
                    int opener = v.Color[e];
                    var o = opener == 0 ? red : blue; var w = opener == 0 ? blue : red;
                    o.Append(G(d - dir * 1.6f, "0.4") + (i == 1 ? S("look " + F2(d.x) + " " + F2(d.z) + " 10; shot Z5_door; ") : "") + $"e; wait 1.0; mark z5open{i}; ");
                    w.Append($"waitfor partnerLog z5open{i}; ");
                    if (!v.TryOpen(opener, e)) return "Z5 경로 계산 실패 (문 " + e + ")";
                }
                red.Append(G(d - dir * 3f + lat * 0.8f, "0.7") + G(d + dir * 5f + lat * 1.2f, "0.8") + $"mark z5r{i}; waitfor partnerLog z5b{i}; ");
                blue.Append($"waitfor partnerLog z5r{i}; " + G(d - dir * 3f - lat * 0.8f, "0.7") + G(d + dir * 5f - lat * 1.2f, "0.8") + $"mark z5b{i}; ");
                v.TryMove(0, nx); v.TryMove(1, nx); cur = nx;
            }
            // 통과 → 화면 암전 후 Z6 입구로 옮겨짐
            red.Append("waitfor maze cleared; waitfor cp 5; wait 1; " + S("look 0 270 10; shot Z6_entry; perf Z6_entry 4; ") + "z6cross; mark redZ6; ");
            blue.Append("waitfor maze cleared; waitfor cp 5; waitfor partnerLog redZ6; z6cross; mark blueZ6; ");
            // Z7: 레드 왼쪽, 블루 오른쪽 대피 홈을 따라
            red.Append("waitfor partnerLog blueZ6; goto -1 296 0.6; " + S("look 0 340 15; shot Z7_bottom; perf Z7_bottom 4; ") + "z7climb; mark redZ7; ");
            blue.Append("goto 1 296 0.6; z7climb; mark blueZ7; ");
            // Z8: 원형 홀 → 둘 다 도착 → 마법의 돌 → CLEAR
            red.Append("waitfor partnerLog blueZ7; goto -1 370 0.6; " + S("look 0 386 10; shot Z8_hall; perf Z8_hall 4; ") + "goto -2 381 0.6; wait 5; " + S("shot Z8_clear; ") + "mark phaseZ8");
            blue.Append("waitfor partnerLog redZ7; goto 1 370 0.6; goto 2 381 0.6; wait 5; mark blueZ8");
            DuoPlaytest.Run("red", red.ToString());
            DuoPlaytest.Run("blue", blue.ToString());
            return $"OK Z5 합류={string.Join(",", meet)} 경로={string.Join(",", path)} 출구={v.Exit}";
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
