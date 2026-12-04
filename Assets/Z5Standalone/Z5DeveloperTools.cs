using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Shared;

namespace HiddenPath.Z5Standalone
{
    // Offline only: never writes to a Fusion session or shared production scenes.
    public sealed class Z5DeveloperTools : MonoBehaviour
    {
        Z5Session session;
        bool help=true,answers;
        public void Initialize(Z5Session value){session=value;}
        public bool Available => session && session.State!=null && !GameServices.IsOnline && session.config.developerTools;
        public bool Command(int key)
        {
            if(!Available)return false;
            var s=session;int active=s.ActiveActor;
            if(key==1){help=!help;return true;}
            if(key==5){answers=!answers;return true;}
            if(s.actors.Any(p=>!p))return false;
            if(key==2)
            {
                s.State.cleared=false;s.State.portalMask=0;s.State.entered=3;
                for(int a=0;a<2;a++){s.State.SetRoom(a,s.Layout.Starts[a]);s.State.Warp(a);}
                s.State.previousA=s.Layout.Starts[0];s.State.previousB=s.Layout.Starts[1];
            }
            else if(key==3){s.State.keys=(1<<s.Layout.Keys.Length)-1;s.State.spent=0;}
            else if(key==4)
            {
                // Move both bodies clear of doorways before forcing a global switch.
                for(int a=0;a<2;a++)s.actors[a].Respawn((s.State.entered&(1<<a))!=0?s.SafePoint(s.State.Room(a))+Vector3.right*(a==0?-1:1):s.entryPortals[a].position+Vector3.back*2,Quaternion.identity);
                s.State.open=1-s.State.open;
            }
            else if(key==6)
            {
                if((s.State.entered&(1<<active))==0)return false;
                int partner=1-active,room=s.State.Room(active);s.State.entered|=1<<partner;s.State.SetRoom(partner,room);
                if(partner==0)s.State.previousA=room;else s.State.previousB=room;
                s.State.Warp(partner);
            }
            else if(key==7)
            {
                s.State.cleared=false;s.State.portalMask=0;s.State.entered=3;
                for(int a=0;a<2;a++){s.State.SetRoom(a,s.Layout.Exit);s.State.Warp(a);}
                s.State.previousA=s.Layout.Exit;s.State.previousB=s.Layout.Exit;
            }
            else return false;
            s.Apply();
            // Avoid overlapping the two CharacterControllers in the same room.
            if(key==2||key==6||key==7)for(int a=0;a<2;a++)if((s.State.entered&(1<<a))!=0)
                s.actors[a].Respawn(s.SafePoint(s.State.Room(a))+Vector3.right*(a==0?-1:1),Quaternion.identity);
            return true;
        }
        void Update()
        {
            if(!Available||Keyboard.current==null)return;
            var k=Keyboard.current;
            if(k.f1Key.wasPressedThisFrame)Command(1);
            if(k.f2Key.wasPressedThisFrame)Command(2);
            if(k.f3Key.wasPressedThisFrame)Command(3);
            if(k.f4Key.wasPressedThisFrame)Command(4);
            if(k.f5Key.wasPressedThisFrame)Command(5);
            if(k.f6Key.wasPressedThisFrame)Command(6);
            if(k.f7Key.wasPressedThisFrame)Command(7);
        }
        void OnGUI()
        {
            if(!Available)return;
            var s=session;float width=Mathf.Min(420,Screen.width-30);
            var style=new GUIStyle(GUI.skin.box){fontSize=16,alignment=TextAnchor.UpperLeft,wordWrap=true};
            string text="오프라인 개발자 모드 · 조작 "+(s.ActiveActor==0?"A (레드)":"B (블루)")+"\nTab 플레이어 교대 / F1 치트 안내";
            if(help)text+="\nF2 두 플레이어 시작방 입장\nF3 공용 열쇠 충전\nF4 문 전체 전환 (열쇠 미소모)\nF5 정답 표시/숨김\nF6 파트너를 현재 방으로 소환\nF7 둘 다 출구방으로 이동\nF8 새 퍼즐 / F9 수집 단서\nE 상호작용 · 기존 이동/점프 조작 사용";
            if(answers)text+="\n[치트 정답] 출구 R"+(s.Layout.Exit+1).ToString("00")+" / 함정 "+string.Join(", ",s.Layout.Traps.Select(r=>"R"+(r+1).ToString("00")))+"\nA: R"+(s.State.roomA+1).ToString("00")+" / B: R"+(s.State.roomB+1).ToString("00")+" / seed "+s.State.seed;
            GUI.Box(new Rect(Screen.width-width-15,Mathf.Max(10,Screen.height-(help?335:100)-(answers?70:0)),width,(help?320:85)+(answers?70:0)),text,style);
        }
    }
}
