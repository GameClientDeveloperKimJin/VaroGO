using System.Linq;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Client;
using VaroGO.Shared;
namespace HiddenPath.Stage2Z7
{
    public sealed class Z7Course : MonoBehaviour
    {
        public Z7Debris[] pool;
        public Transform warning;
        public GameObject playerPrefab;
        public float interval=3.4f;
        public int SpawnCount {get;private set;}
        public bool forceTestSpawns;
        double next;int pending=-1,activeRole;float pendingLane,pendingSize,pendingHop;
        PlayerController[] actors;GameObject[] oldPlayers;Behaviour[] oldTests;bool quitting;
        readonly System.Collections.Generic.HashSet<PlayerController> respawning=new System.Collections.Generic.HashSet<PlayerController>();
        double Now=>GameServices.Clock!=null?GameServices.Clock.Now:0;
        void Start(){foreach(var p in pool)p.gameObject.SetActive(false);warning.gameObject.SetActive(false);next=Now+1;}
        public void Begin()
        {
            if(actors!=null||GameServices.IsOnline)return;
            oldTests=FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).Where(b=>b.enabled&&(b.GetType().Name=="Z6Course"||b.GetType().Name=="Z5Maze"||b.GetType().Name=="Z3Puzzle")).Cast<Behaviour>().ToArray();foreach(var b in oldTests)b.enabled=false;
            oldPlayers=PlayerController.All.Select(p=>p.gameObject).ToArray();foreach(var p in oldPlayers)p.SetActive(false);
            actors=new PlayerController[2];
            for(int i=0;i<2;i++){var g=Instantiate(playerPrefab,new Vector3(i==0?-1:1,9.1f,230),Quaternion.identity);g.name="Z7_Test_"+i;foreach(var b in g.GetComponents<OfflinePlayerDriver>())b.enabled=false;foreach(var b in g.GetComponents<PlayerRespawn>())b.enabled=false;actors[i]=g.GetComponent<PlayerController>();actors[i].SetSimulateWithoutInput(true);}
            Switch(0);
        }
        void Switch(int n){activeRole=n;for(int i=0;i<2;i++)actors[i].SetLocal(i==n);if(GameServices.Role is OfflineRoleProvider role)role.SetRole(n==0?PlayerRole.A_Red:PlayerRole.B_Blue);}
        void Update()
        {
            var k=Keyboard.current;if(k!=null&&!PlayerInputReader.PauseOpen){if(k.f10Key.wasPressedThisFrame)Begin();if(actors!=null&&k.tabKey.wasPressedThisFrame)Switch(1-activeRole);}
            bool occupied=forceTestSpawns||PlayerController.All.Any(p=>p&&p.Simulated&&!p.IsDead&&p.transform.position.z>=230&&p.transform.position.z<296);
            if(!occupied){pending=-1;warning.gameObject.SetActive(false);next=Now+1;return;}
            if(pending<0&&Now>=next)
            {
                var available=Enumerable.Range(0,pool.Length).Where(i=>!pool[i].gameObject.activeSelf).ToArray();
                if(available.Length>0)pending=available[Random.Range(0,available.Length)];
                if(pending>=0)
                {
                    bool giant=Random.value<.2f;
                    pendingSize=giant?Random.Range(2.5f,3f):Random.Range(.8f,1.7f);
                    pendingLane=Random.Range(-1f,1f)*Mathf.Max(.25f,3.9f-pendingSize);
                    pendingHop=Random.value<.25f?.65f:0;
                    warning.position=new Vector3(pendingLane,20.45f,291);warning.localScale=new Vector3(pendingSize*2,.04f,pendingSize*2);warning.gameObject.SetActive(true);next=Now+(giant?2.5:1.6);
                }
            }
            else if(pending>=0&&Now>=next)
            {
                pool[pending].Launch(Now,pendingLane,pendingSize,0,pendingHop);
                SpawnCount++;pending=-1;warning.gameObject.SetActive(false);next=Now+Random.Range(1.2f,3.3f);
            }
        }
        void LateUpdate(){if(actors==null||PlayerInputReader.PauseOpen)return;foreach(var p in actors){p.Simulate(Time.deltaTime);if((p.IsDead||p.transform.position.y<5)&&!respawning.Contains(p))StartCoroutine(Recover(p));}}
        IEnumerator Recover(PlayerController p){respawning.Add(p);p.Die();yield return new WaitForSeconds(1.2f);p.Respawn(new Vector3(p==actors[0]?-1:1,9.1f,230),Quaternion.identity);respawning.Remove(p);}
        void OnGUI(){if(actors!=null)GUI.Box(new Rect(16,Screen.height-70,850,54),"Z7 던전 낙석 통로 · 벽의 피신 공간을 활용하세요\nWASD / Space · Tab 역할 전환 · 위쪽의 출현 예고를 확인하세요");}
        void OnApplicationQuit(){quitting=true;}
        void OnDestroy(){if(actors!=null)foreach(var p in actors)if(p)Destroy(p.gameObject);if(!quitting&&Application.isPlaying){if(oldPlayers!=null)foreach(var p in oldPlayers)if(p)p.SetActive(true);if(oldTests!=null)foreach(var b in oldTests)if(b)b.enabled=true;}}
    }
}
