using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace VaroGO.Client.EditorTools
{
    // G 놓기 (2026-12-07 KJ): 줍기 애니(C1/C2_PickUp)를 거꾸로 구운 C1/C2_PutDown 클립을 만들고,
    // AC_Player에 줍기 상태(PickUpFull)를 본뜬 PutDown 상태(트리거 PutDown)를 넣는다. C2는 AOC_Player_C2에서 바꿔 낀다.
    // 여러 번 실행해도 같은 결과 (클립은 다시 굽고, 상태·전환은 지우고 다시 만든다).
    public static class PutDownAnimatorWiring
    {
        const string Dir = "Assets/04_Resources/KIMJIN_ArtWork/Player/Animations/";
        const string Trigger = "PutDown";

        [MenuItem("VaroGO/Animator/돌 놓기(PutDown) 만들기")]
        public static void Run()
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(Dir + "AC_Player.controller");
            var pick1 = AssetDatabase.LoadAssetAtPath<AnimationClip>(Dir + "C1_PickUp.anim");
            var pick2 = AssetDatabase.LoadAssetAtPath<AnimationClip>(Dir + "C2_PickUp.anim");
            if (ac == null || pick1 == null || pick2 == null) { Debug.LogError("[PutDown] AC_Player 또는 C1/C2_PickUp 클립 없음"); return; }

            var put1 = BakeReversed(pick1, Dir + "C1_PutDown.anim");
            var put2 = BakeReversed(pick2, Dir + "C2_PutDown.anim");

            if (!ac.parameters.Any(p => p.name == Trigger))
                ac.AddParameter(Trigger, AnimatorControllerParameterType.Trigger);

            int wired = 0;
            foreach (var layer in ac.layers)
            {
                var sm = FindMachineWithMotion(layer.stateMachine, pick1);
                if (sm == null) continue;
                var pick = sm.states.Select(s => s.state).First(s => s.motion == pick1);

                var old = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "PutDown");
                if (old != null) sm.RemoveState(old);
                var pos = sm.states.First(s => s.state == pick).position + new Vector3(0f, 70f, 0f);
                var put = sm.AddState("PutDown", pos);
                put.motion = put1;
                put.speed = pick.speed;
                put.writeDefaultValues = pick.writeDefaultValues;

                // 들어오는 전환: 줍기로 들어가는 전환(조건 PickUp)을 PutDown 조건으로 복사
                foreach (var t in sm.anyStateTransitions.Where(t => t.destinationState == pick && HasPickUp(t)).ToArray())
                    CopyIncoming(t, sm.AddAnyStateTransition(put));
                foreach (var cs in sm.states)
                    foreach (var t in cs.state.transitions.Where(t => t.destinationState == pick && HasPickUp(t)).ToArray())
                        CopyIncoming(t, cs.state.AddTransition(put));

                // 나가는 전환: 줍기 상태의 것을 그대로 복사
                foreach (var t in pick.transitions)
                {
                    AnimatorStateTransition n;
                    if (t.isExit) n = put.AddExitTransition();
                    else if (t.destinationState != null) n = put.AddTransition(t.destinationState);
                    else if (t.destinationStateMachine != null) n = put.AddTransition(t.destinationStateMachine);
                    else continue;
                    CopyTiming(t, n);
                    foreach (var c in t.conditions) n.AddCondition(c.mode, c.threshold, c.parameter);
                }
                wired++;
            }
            EditorUtility.SetDirty(ac);

            var aoc = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(Dir + "AOC_Player_C2.overrideController");
            if (aoc != null)
            {
                var list = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                aoc.GetOverrides(list);
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Key == put1) list[i] = new KeyValuePair<AnimationClip, AnimationClip>(put1, put2);
                aoc.ApplyOverrides(list);
                EditorUtility.SetDirty(aoc);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[PutDown] 완료: 역재생 클립 2개, 레이어 {wired}개 연결, C2 오버라이드 {(aoc != null ? "적용" : "없음")}");
        }

        static bool HasPickUp(AnimatorStateTransition t) => t.conditions.Any(c => c.parameter == "PickUp");

        static void CopyIncoming(AnimatorStateTransition src, AnimatorStateTransition dst)
        {
            CopyTiming(src, dst);
            dst.canTransitionToSelf = src.canTransitionToSelf;
            foreach (var c in src.conditions)
                dst.AddCondition(c.mode, c.threshold, c.parameter == "PickUp" ? Trigger : c.parameter);
        }

        static void CopyTiming(AnimatorStateTransition src, AnimatorStateTransition dst)
        {
            dst.hasExitTime = src.hasExitTime;
            dst.exitTime = src.exitTime;
            dst.hasFixedDuration = src.hasFixedDuration;
            dst.duration = src.duration;
            dst.offset = src.offset;
            dst.interruptionSource = src.interruptionSource;
            dst.orderedInterruption = src.orderedInterruption;
        }

        // 모든 커브를 시간축으로 뒤집은 새 클립 (기존 파일이 있으면 내용을 덮어써 GUID 유지)
        static AnimationClip BakeReversed(AnimationClip src, string path)
        {
            float len = src.length;
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            bool isNew = clip == null;
            if (isNew) clip = new AnimationClip();
            clip.ClearCurves();
            clip.frameRate = src.frameRate;
            foreach (var b in AnimationUtility.GetCurveBindings(src))
            {
                var c = AnimationUtility.GetEditorCurve(src, b);
                var keys = c.keys;
                var rev = new Keyframe[keys.Length];
                for (int i = 0; i < keys.Length; i++)
                {
                    var k = keys[keys.Length - 1 - i];
                    rev[i] = new Keyframe(len - k.time, k.value, -k.outTangent, -k.inTangent, k.outWeight, k.inWeight)
                    { weightedMode = Swap(k.weightedMode) };
                }
                AnimationUtility.SetEditorCurve(clip, b, new AnimationCurve(rev));
            }
            var settings = AnimationUtility.GetAnimationClipSettings(src);
            settings.loopTime = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            if (isNew) AssetDatabase.CreateAsset(clip, path);
            else EditorUtility.SetDirty(clip);
            return clip;
        }

        static WeightedMode Swap(WeightedMode m) =>
            m == WeightedMode.In ? WeightedMode.Out : m == WeightedMode.Out ? WeightedMode.In : m;

        static AnimatorStateMachine FindMachineWithMotion(AnimatorStateMachine sm, Motion motion)
        {
            if (sm.states.Any(s => s.state.motion == motion)) return sm;
            foreach (var child in sm.stateMachines)
            {
                var found = FindMachineWithMotion(child.stateMachine, motion);
                if (found != null) return found;
            }
            return null;
        }
    }
}
