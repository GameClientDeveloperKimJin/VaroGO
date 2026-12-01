using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Client;
using VaroGO.Shared;

namespace HiddenPath.Stage2Z5
{
    public sealed class Z5Maze : MonoBehaviour
    {
        public GameObject playerPrefab;
        public Transform[] doors, ceilings, fallingWalls;
        public Transform clues, exitMarker;
        public GameObject[] entranceGates = new GameObject[0];
        public Material red,blue,gold,stone;
        public Vector3 origin=new Vector3(-16,6,136);
        public float cell=8f;
        public float roomWidth=8f;
        public int initialSeed=51201;
        public Z5MazeState State {get;private set;}
        public PlayerController[] Actors {get;private set;}
        public int Active {get;private set;}
        public bool Running=>Actors!=null;
        public bool Collapsing {get;private set;}
        GameObject[] previousPlayers;
        Vector3[] roofHome,wallHome;
        string status="Z5: F7로 오프라인 2인 전환 테스트 시작";
        GUIStyle style;
        bool quitting;
        readonly string[] skies={"DAWN","NOON","DUSK","NIGHT"};
        readonly string[] relics={"SEED","CUP","CROWN","FLAME"};
        public Vector3 Center(int room)=>origin+new Vector3((room%4+.5f)*roomWidth,.06f,(room/4+.5f)*cell);
        public void Preview()
        {
            State=new Z5MazeState(initialSeed);ApplyDoors();
            exitMarker.position=Center(State.Exit)+Vector3.up*.1f;
        }
        void Awake()
        {
            roofHome=ceilings.Select(t=>t.position).ToArray();wallHome=fallingWalls.Select(t=>t.position).ToArray();
            Preview();foreach(var t in ceilings)t.gameObject.SetActive(true);
            foreach(var gate in entranceGates)if(gate)gate.SetActive(false);
        }
        public void Begin()
        {
            if(GameServices.IsOnline){status="현재 Z5 배치는 오프라인 테스트용입니다. 네트워크 권한 연동은 별도 작업입니다.";return;}
            if(Running)return;
            previousPlayers=PlayerController.All.Select(p=>p.gameObject).ToArray();foreach(var p in previousPlayers)p.SetActive(false);
            Actors=new PlayerController[2];
            foreach(var gate in entranceGates)if(gate)gate.SetActive(true);
            for(int a=0;a<2;a++)
            {
                var go=Instantiate(playerPrefab,Center(a==0?0:3),Quaternion.identity);go.name=a==0?"Z5_Red":"Z5_Blue";
                foreach(var d in go.GetComponents<OfflinePlayerDriver>())d.enabled=false;
                foreach(var d in go.GetComponents<PlayerRespawn>())d.enabled=false;
                Actors[a]=go.GetComponent<PlayerController>();Actors[a].SetLocal(false);Actors[a].SetSimulateWithoutInput(true);
            }
            ResetRound(false);Switch(0);
        }
        public void Switch(int actor)
        {
            if(!Running||Collapsing)return;Active=actor;
            for(int i=0;i<2;i++){Actors[i].SetLocal(i==actor);Actors[i].SetSimulateWithoutInput(i!=actor);}
            if(GameServices.Role is OfflineRoleProvider role)role.SetRole(actor==0?PlayerRole.A_Red:PlayerRole.B_Blue);
            foreach(Transform t in clues)t.gameObject.SetActive(!t.name.StartsWith("Role")||t.name.StartsWith("Role"+actor));
        }
        public void ResetRound(bool randomize=true)
        {
            if(!Running)return;
            var old=State;int seed=randomize?unchecked(initialSeed+7919):initialSeed;
            var next=new Z5MazeState(seed);
            // Every death changes all three requested layout categories, not merely the seed.
            while(randomize && (next.Exit==old.Exit||next.Trap.SequenceEqual(old.Trap)||next.Color.SequenceEqual(old.Color)))next=new Z5MazeState(++seed);
            initialSeed=seed;State=next;Collapsing=false;
            for(int i=0;i<ceilings.Length;i++)ceilings[i].position=roofHome[i];
            for(int i=0;i<fallingWalls.Length;i++){fallingWalls[i].position=wallHome[i];fallingWalls[i].rotation=Quaternion.identity;}
            for(int a=0;a<2;a++){Actors[a].InputLocked=false;Actors[a].Respawn(Center(a==0?0:3),Quaternion.identity);}
            ApplyDoors();exitMarker.position=Center(State.Exit)+Vector3.up*.1f;BuildClues();Switch(Active);
            status="공유 문 열기 1회. 서로 다른 방에서 출발합니다. 벽의 계절과 유물 단서를 맞춰보세요.";
        }
        public bool OpenDoor(int actor,int edge)
        {
            if(!Running||Collapsing||edge<0||edge>=doors.Length)return false;
            if(Vector3.Distance(Actors[actor].transform.position+Vector3.up*1.5f,doors[edge].position)>3.4f)return false;
            if(!State.TryOpen(actor,edge)){status="자기 색의 닫힌 문만 열 수 있습니다. 공유 기회를 썼다면 두 명 모두 방을 이동해야 합니다.";return false;}
            // A closing door cannot embed a player in its collider. Return to the same room, no movement credit.
            for(int a=0;a<2;a++)for(int e=0;e<24;e++)if(!State.Open[e]&&Vector3.Distance(Actors[a].transform.position+Vector3.up*1.5f,doors[e].position)<1.8f)
                Actors[a].Respawn(Center(State.Room[a]),Quaternion.identity);
            ApplyDoors();status="같은 색 문 전체가 열리고 반대 색 문 전체가 닫혔습니다. 두 명 모두 다른 방으로 이동하면 공유 기회가 회복됩니다.";return true;
        }
        public int NearbyDoor()
        {
            if(!Running||Collapsing)return -1;
            return Enumerable.Range(0,doors.Length).Where(e=>(State.From[e]==State.Room[Active]||State.To[e]==State.Room[Active])&&Vector3.Distance(Actors[Active].transform.position+Vector3.up*1.5f,doors[e].position)<=3.4f).OrderBy(e=>Vector3.Distance(Actors[Active].transform.position,doors[e].position)).DefaultIfEmpty(-1).First();
        }
        public bool InteractDoor()
        {
            int edge=NearbyDoor();
            if(edge<0){status="문 앞으로 가까이 이동한 뒤 E를 누르세요.";return false;}
            if(State.Open[edge]){status="이미 열린 문입니다. 두 플레이어 모두 통과할 수 있습니다.";return false;}
            return OpenDoor(Active,edge);
        }
        void ApplyDoors()
        {
            for(int e=0;e<24;e++)
            {
                var render=doors[e].GetComponent<Renderer>();render.sharedMaterial=State.Color[e]==0?red:blue;
                render.enabled=!State.Open[e];doors[e].GetComponent<Collider>().enabled=!State.Open[e];
                // The colored lintel stays visible even when the door is open.
                if(doors[e].childCount>0)doors[e].GetChild(0).GetComponent<Renderer>().sharedMaterial=render.sharedMaterial;
            }
        }
        public void BuildClues()
        {
            foreach(var t in clues.Cast<Transform>().ToArray())
            {if(Application.isPlaying)Destroy(t.gameObject);else DestroyImmediate(t.gameObject);}
            int[] targets=Enumerable.Range(0,16).Where(r=>State.Trap[r]).Concat(new[]{State.Exit}).ToArray();
            // Matching seal labels pair the role-specific halves. No room numbers or direct coordinates.
            for(int a=0;a<2;a++)for(int n=0;n<4;n++)
            {
                int room=a==0?0:3;string label=n==3?"THE WAY HOME":"BROKEN SEAL "+new string('|',n+1);
                string half=a==0?skies[targets[n]/4]:relics[targets[n]%4];
                var go=new GameObject("Role"+a+"_Clue_"+n);go.transform.SetParent(clues);go.transform.position=Center(room)+new Vector3((n%2==0?-1:1)*(roomWidth*.5f-1.5f),1.45f,(n<2?1:-1)*(cell*.5f-1.1f));if(n>=2)go.transform.rotation=Quaternion.Euler(0,180,0);
                var tm=go.AddComponent<TextMesh>();tm.text=label+"\n"+half;tm.fontSize=36;tm.characterSize=.035f;tm.anchor=TextAnchor.MiddleCenter;tm.color=n==3?new Color(1,.8f,.3f):new Color(.75f,.68f,.9f);go.AddComponent<Z5NearbyClue>().maze=this;
            }
            // Repeated, partially hidden copies allow rediscovery after leaving the entrance.
            for(int a=0;a<2;a++)
            {
                var go=new GameObject("Role"+a+"_Relic_Clue");go.transform.SetParent(clues);go.transform.position=Center(a==0?5:10)+new Vector3(roomWidth*.5f-1.5f,1.4f,cell*.5f-1.1f);go.AddComponent<Z5NearbyClue>().maze=this;
                var tm=go.AddComponent<TextMesh>();tm.text="HOME REMEMBERS\n"+(a==0?skies[State.Exit/4]:relics[State.Exit%4]);tm.fontSize=36;tm.characterSize=.045f;tm.anchor=TextAnchor.MiddleCenter;tm.color=Color.yellow;
            }
        }
        IEnumerator Collapse()
        {
            Collapsing=true;status="봉인이 깨졌습니다. 던전 전체가 무너집니다!";
            foreach(var a in Actors)a.InputLocked=true;
            for(float t=0;t<2.2f;t+=Time.deltaTime)
            {
                float fall=Mathf.Max(0,t-.55f);
                for(int i=0;i<ceilings.Length;i++)ceilings[i].position=roofHome[i]+Vector3.down*(fall*fall*2.2f)+Vector3.right*(Mathf.Sin(t*42+i)*.08f);
                for(int i=0;i<fallingWalls.Length;i++){fallingWalls[i].position=wallHome[i]+Vector3.down*(fall*fall);fallingWalls[i].rotation=Quaternion.Euler(fall*20*((i%2)*2-1),0,0);}
                yield return null;
            }
            foreach(var a in Actors)a.Die();status="두 플레이어 사망 · 봉인이 다시 배열됩니다.";
            yield return new WaitForSeconds(1.2f);ResetRound();
        }
        void Update()
        {
            var k=Keyboard.current;if(k==null||PlayerInputReader.PauseOpen)return;
            if(k.f7Key.wasPressedThisFrame)Begin();if(!Running||Collapsing)return;
            if(k.tabKey.wasPressedThisFrame)Switch(1-Active);
            // Designer recovery only; the production failure path is the trap collapse.
            if(k.f8Key.wasPressedThisFrame)ResetRound();
            if(k.eKey.wasPressedThisFrame)InteractDoor();
        }
        void LateUpdate()
        {
            if(!Running||Collapsing||PlayerInputReader.PauseOpen)return;
            for(int a=0;a<2;a++)
            {
                Actors[a].Simulate(Time.deltaTime);
                var p=Actors[a].transform.position-origin;
                int x=Mathf.FloorToInt(p.x/roomWidth),z=Mathf.FloorToInt(p.z/cell),room=z*4+x;
                // Require entering the interior, not jittering on the shared threshold.
                if(x>=0&&x<4&&z>=0&&z<4&&room!=State.Room[a]&&Mathf.Abs(p.x-(x+.5f)*roomWidth)<roomWidth*.5f-.65f&&Mathf.Abs(p.z-(z+.5f)*cell)<cell*.5f-.65f)
                {
                    if(!State.TryMove(a,room))Actors[a].Respawn(Center(State.Room[a]),Quaternion.identity);
                    if(State.Failed){StartCoroutine(Collapse());return;}
                }
                if(Actors[a].IsDead||p.y< -3){StartCoroutine(Collapse());return;}
            }
            if(State.Cleared)status="Z5 CLEAR · 두 플레이어가 출구에 도착했습니다.";
        }
        void OnGUI()
        {
            if(style==null)style=new GUIStyle(GUI.skin.box){fontSize=17,wordWrap=true,alignment=TextAnchor.UpperLeft};
            string text=status;
            if(Running)text+="\nTab 역할 전환 · E 문 열기 · F8 테스트 재시작 · WASD/Space 이동 | 공유 기회 "+(State.Credit?"1":"0")+" | 이동 완료 "+((State.MovedMask&1)!=0?"레드 ":"")+((State.MovedMask&2)!=0?"블루":"");
            GUI.Box(new Rect(16,Screen.height-100,Mathf.Min(1050,Screen.width-32),88),text,style);
            int edge=NearbyDoor();
            if(edge>=0){string hint=State.Open[edge]?"열린 문 · 통과 가능":State.Color[edge]!=Active?"동료 색상의 문 · 동료가 열어야 합니다":!State.Credit?"공유 기회 없음 · 두 명 모두 방을 이동하세요":"[E] 문 열기";GUI.Box(new Rect(Screen.width*.5f-230,Screen.height*.65f,460,46),hint,style);}
        }
        void OnApplicationQuit(){quitting=true;}
        void OnDestroy()
        {
            if(Actors!=null)foreach(var a in Actors)if(a)Destroy(a.gameObject);
            if(!quitting&&Application.isPlaying&&previousPlayers!=null)foreach(var p in previousPlayers)if(p)p.SetActive(true);
        }
    }
}

