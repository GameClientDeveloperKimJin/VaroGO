using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // 낙석 붙잡기: 돌이 오기 전 대기 자세(RockReady)를 AC_Player에 넣고 연결한다 (2026-12-07 아트팀장 요청).
    // RockBlockEnter → (끝나면) RockReady → RockBlockHit(트리거) / RockBlockExit(RockBlock=false) / RockPushed.
    // C2는 AOC_Player_C2에서 C1_RockReady → C2_RockReady로 바꿔 낀다. 여러 번 실행해도 같은 결과.
    public static class RockReadyAnimatorWiring
    {
        const string Dir = "Assets/04_Resources/KIMJIN_ArtWork/Player/Animations/";

        [MenuItem("VaroGO/Animator/낙석 RockReady 연결")]
        public static void Run()
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(Dir + "AC_Player.controller");
            var c1 = AssetDatabase.LoadAssetAtPath<AnimationClip>(Dir + "C1_RockReady.anim");
            var c2 = AssetDatabase.LoadAssetAtPath<AnimationClip>(Dir + "C2_RockReady.anim");
            if (ac == null || c1 == null || c2 == null) { Debug.LogError("[RockReady] AC_Player 또는 C1/C2_RockReady 클립 없음"); return; }

            int wired = 0;
            foreach (var layer in ac.layers)
            {
                var sm = FindMachineWith(layer.stateMachine, "RockBlockEnter");
                if (sm == null) continue;
                var enter = Find(sm, "RockBlockEnter");
                var block = Find(sm, "RockBlock");
                var hit = Find(sm, "RockBlockHit");
                var exit = Find(sm, "RockBlockExit");
                var pushed = Find(sm, "RockPushed");
                if (enter == null || block == null || hit == null || exit == null)
                {
                    Debug.LogError($"[RockReady] {layer.name}: RockBlockEnter/RockBlock/RockBlockHit/RockBlockExit 중 없는 상태가 있음");
                    continue;
                }

                var ready = Find(sm, "RockReady");
                if (ready == null)
                {
                    var pos = sm.states.First(s => s.state == enter).position + new Vector3(0f, 80f, 0f);
                    ready = sm.AddState("RockReady", pos);
                }
                ready.motion = c1;
                ready.writeDefaultValues = enter.writeDefaultValues;

                // Enter → RockReady (끝까지 재생 뒤)
                foreach (var t in enter.transitions.ToArray())
                    if (t.destinationState == block || t.destinationState == ready) enter.RemoveTransition(t);
                var e2r = enter.AddTransition(ready);
                e2r.hasExitTime = true; e2r.exitTime = 1f; e2r.duration = 0.1f; e2r.hasFixedDuration = true;

                // RockReady에서 나가는 전환: 다시 만든다
                foreach (var t in ready.transitions.ToArray()) ready.RemoveTransition(t);
                var toHit = ready.AddTransition(hit);
                toHit.hasExitTime = false; toHit.duration = 0.02f; toHit.hasFixedDuration = true;
                toHit.AddCondition(AnimatorConditionMode.If, 0f, "RockBlockHit");

                var toExit = ready.AddTransition(exit);
                toExit.hasExitTime = false; toExit.duration = 0.1f; toExit.hasFixedDuration = true;
                toExit.AddCondition(AnimatorConditionMode.IfNot, 0f, "RockBlock");

                if (pushed != null)
                {
                    var toPushed = ready.AddTransition(pushed);
                    toPushed.hasExitTime = false; toPushed.duration = 0.1f; toPushed.hasFixedDuration = true;
                    toPushed.AddCondition(AnimatorConditionMode.If, 0f, "RockPushed"); // Bool
                }
                else Debug.LogWarning($"[RockReady] {layer.name}: RockPushed 상태 없음 — 그 전환은 건너뜀");
                wired++;
            }
            EditorUtility.SetDirty(ac);

            var aoc = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(Dir + "AOC_Player_C2.overrideController");
            if (aoc != null)
            {
                var list = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                aoc.GetOverrides(list);
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Key == c1) list[i] = new KeyValuePair<AnimationClip, AnimationClip>(c1, c2);
                aoc.ApplyOverrides(list);
                EditorUtility.SetDirty(aoc);
            }
            else Debug.LogWarning("[RockReady] AOC_Player_C2 없음");

            AssetDatabase.SaveAssets();
            Debug.Log($"[RockReady] 연결 완료: 레이어 {wired}개, C2 오버라이드 {(aoc != null ? "적용" : "없음")}");
        }

        static AnimatorStateMachine FindMachineWith(AnimatorStateMachine sm, string stateName)
        {
            if (sm.states.Any(s => s.state.name == stateName)) return sm;
            foreach (var child in sm.stateMachines)
            {
                var found = FindMachineWith(child.stateMachine, stateName);
                if (found != null) return found;
            }
            return null;
        }

        static AnimatorState Find(AnimatorStateMachine sm, string name) =>
            sm.states.Select(s => s.state).FirstOrDefault(s => s.name == name);
    }
}
