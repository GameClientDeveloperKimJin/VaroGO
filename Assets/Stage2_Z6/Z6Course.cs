using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Client;
using VaroGO.Shared;
namespace HiddenPath.Stage2Z6
{
    public sealed class Z6Course : MonoBehaviour
    {
        public GameObject playerPrefab;
        public Z6Swing[] swings;
        public Z6Bat[] bats;
        public Transform[] saws,eruptions,warnings;
        public Vector3 entry=new Vector3(0,6.1f,182);
        public PlayerController[] Actors {get;private set;}
        public bool Running=>Actors!=null;
        public int Active {get;private set;}
        public IEnumerable<PlayerController> Players=>Running?Actors.Where(p=>p&&!p.IsDead):PlayerController.All.Where(p=>p&&p.Simulated&&!p.IsDead&&p.transform.position.z>185&&p.transform.position.z<220&&Mathf.Abs(p.transform.position.x)<13);
        public double ClockNow=>GameServices.Clock!=null?GameServices.Clock.Now:0;
        readonly Dictionary<PlayerController,float> protectedUntil=new Dictionary<PlayerController,float>();
        readonly HashSet<PlayerController> respawning=new HashSet<PlayerController>();
        GameObject[] oldPlayers;Vector3[] sawHome,eruptionHome;
        Behaviour[] otherTests;
        bool quitting;
        string message="Z6 철 그네 협곡 · F9 오프라인 테스트";
        void Awake(){sawHome=saws.Select(t=>t.position).ToArray();eruptionHome=eruptions.Select(t=>t.position).ToArray();}
        public void Notify(string text){message=text;}
        public void Protect(PlayerController p,float seconds){protectedUntil[p]=Time.time+seconds;}
        public bool CanGrab(PlayerController p)=>p&&!p.IsDead&&!p.IsSeated&&!respawning.Contains(p)&&(!protectedUntil.ContainsKey(p)||Time.time>=protectedUntil[p]);
        public Z6Swing NearestSwing(Vector3 p)=>swings.OrderBy(s=>Vector3.Distance(p,s.transform.position)).First();
        public void Begin()
        {
            if(Running)return;if(GameServices.IsOnline){message="Z6 전환 테스트는 오프라인 전용입니다.";return;}
            otherTests=FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).Where(b=>b.enabled&&(b.GetType().Name=="Z5Maze"||b.GetType().Name=="Z3Puzzle")).Cast<Behaviour>().ToArray();
            foreach(var t in otherTests)t.enabled=false;
            oldPlayers=PlayerController.All.Select(p=>p.gameObject).ToArray();foreach(var p in oldPlayers)p.SetActive(false);
            Actors=new PlayerController[2];
            for(int i=0;i<2;i++)
            {
                var go=Instantiate(playerPrefab,entry+Vector3.right*(i==0?-1:1),Quaternion.identity);go.name=i==0?"Z6_Red":"Z6_Blue";
                foreach(var d in go.GetComponents<OfflinePlayerDriver>())d.enabled=false;
                foreach(var d in go.GetComponents<PlayerRespawn>())d.enabled=false;
                Actors[i]=go.GetComponent<PlayerController>();Actors[i].SetLocal(false);Actors[i].SetSimulateWithoutInput(true);Protect(Actors[i],3);
            }
            Switch(0);message="그네 6개를 연속으로 건너세요. 박쥐는 서로 보이는 종류가 다릅니다.";
        }
        public void Switch(int actor)
        {
            if(!Running)return;Active=actor;
            for(int i=0;i<2;i++){Actors[i].SetLocal(i==actor);Actors[i].SetSimulateWithoutInput(i!=actor);}
            if(GameServices.Role is OfflineRoleProvider role)role.SetRole(actor==0?PlayerRole.A_Red:PlayerRole.B_Blue);
            foreach(var b in bats)b.ViewAs(actor);
        }
        public void Fail(PlayerController p)
        {if(!p||respawning.Contains(p))return;StartCoroutine(RespawnOne(p));}
        IEnumerator RespawnOne(PlayerController p)
        {
            respawning.Add(p);foreach(var b in bats)if(b.Victim==p)b.Release();p.SetSeat(null);p.Die();
            yield return new WaitForSeconds(1.25f);
            int i=Running?System.Array.IndexOf(Actors,p):0;p.Respawn(entry+Vector3.right*(i==0?-1:1),Quaternion.identity);Protect(p,3);respawning.Remove(p);
            message="추락한 플레이어만 Z6 입구에서 다시 시작합니다.";
        }
        void Update()
        {
            var k=Keyboard.current;if(k!=null&&!PlayerInputReader.PauseOpen){if(k.f9Key.wasPressedThisFrame)Begin();if(Running&&k.tabKey.wasPressedThisFrame)Switch(1-Active);}
            for(int i=0;i<saws.Length;i++)
            {
                float t=(float)ClockNow;
                saws[i].position=sawHome[i]+Vector3.right*Mathf.Sin(t*.8f+i*2)*5;
                saws[i].rotation=Quaternion.Euler(0,0,t*130);
                foreach(var p in Players.ToArray())if(!p.IsSeated&&Vector3.Distance(p.transform.position+Vector3.up*.9f,saws[i].position)<1.5f)Fail(p);
            }
            for(int i=0;i<eruptions.Length;i++)
            {
                float phase=Mathf.Repeat((float)ClockNow+i*3.5f,8);bool fire=phase>=6;
                warnings[i].gameObject.SetActive(phase>=4.5f&&!fire);eruptions[i].gameObject.SetActive(fire);
                if(fire)foreach(var p in Players.ToArray())if(!p.IsSeated&&Vector2.Distance(new Vector2(p.transform.position.x,p.transform.position.z),new Vector2(eruptionHome[i].x,eruptionHome[i].z))<1.1f&&p.transform.position.y<11)Fail(p);
            }
            foreach(var p in Players.ToArray())if(p.transform.position.y<1.9f)Fail(p);
        }
        void LateUpdate()
        {
            if(!Running||PlayerInputReader.PauseOpen)return;
            foreach(var p in Actors){p.Simulate(Time.deltaTime);if(p.IsDead&&!respawning.Contains(p))Fail(p);}
            if(Actors.All(p=>p.transform.position.z>=220&&!p.IsDead))message="Z6 통과 · 두 플레이어가 출구에 도착했습니다.";
        }
        void OnGUI()
        {
            if(!Running)return;
            GUI.Box(new Rect(16,Screen.height-90,Mathf.Min(1000,Screen.width-32),75),message+"\nWASD / Space 이동 · Tab 레드/블루 전환 · 박쥐 운반 2초 · 중간 안전 섬 없음");
        }
        void OnApplicationQuit(){quitting=true;}
        void OnDestroy()
        {
            foreach(var b in bats)if(b)b.Release();
            if(Actors!=null)foreach(var p in Actors)if(p)Destroy(p.gameObject);
            if(!quitting&&Application.isPlaying&&oldPlayers!=null)foreach(var p in oldPlayers)if(p)p.SetActive(true);
            if(!quitting&&Application.isPlaying&&otherTests!=null)foreach(var t in otherTests)if(t)t.enabled=true;
        }
    }
}
