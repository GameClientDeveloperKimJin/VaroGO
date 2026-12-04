using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using VaroGO.Client;
using VaroGO.Shared;
namespace HiddenPath.Z5Standalone
{
    public sealed class Z5Session : MonoBehaviour
    {
        public Z5Config config;
        public GameObject playerPrefab;
        public Transform[] doors, seals, keyVisuals, clueVisuals, startProps, entryPortals;
        public Transform exitPortal, destination;
        public Material red,blue;
        public Z5Snapshot State;
        public Z5Layout Layout {get;private set;}
        public Z5Network network;
        public PlayerController[] actors=new PlayerController[2];
        int active,lastRevision=-1,lastSeed=int.MinValue,warpA=-1,warpB=-1;
        float nextSwitch; string message="E: 상호작용 · Tab: 오프라인 플레이어 교대 · F8: 퍼즐 재시작";
        bool loading,notebook;
        public int ActiveActor => active;
        public Vector3 SafePoint(int room)=>Center(room)+Vector3.back*3;
        public Vector3 Center(int room)=>transform.position+new Vector3((room%4+.5f)*config.roomSize,.08f,(3-room/4+.5f)*config.roomSize);
        public int RoomAt(Vector3 pos){var p=pos-transform.position;int c=Mathf.FloorToInt(p.x/config.roomSize),r=3-Mathf.FloorToInt(p.z/config.roomSize);return c<0||c>3||r<0||r>3?-1:r*4+c;}
        public void Initialize(int seed)
        {
            if(!config.sharedKeys)throw new InvalidOperationException("This prototype validates team-shared keys only. Enable Shared Keys.");
            Layout=new Z5Layout(seed,config.keyCount,config.trapCount,config.horizontal,config.vertical,config.initiallyRedOpen);
            int revision=State==null?1:State.revision+1;
            State=new Z5Snapshot{seed=seed,revision=revision,open=config.initiallyRedOpen?0:1,roomA=Layout.Starts[0],roomB=Layout.Starts[1],previousA=Layout.Starts[0],previousB=Layout.Starts[1]};
            lastSeed=seed;nextSwitch=0;loading=false;BuildClueArt();
        }
        void Start()
        {
            if(GameServices.IsOnline)return;
            Initialize(config.randomSeedOnPlay?Environment.TickCount:config.seed);
            for(int a=0;a<2;a++)
            {
                var go=Instantiate(playerPrefab,entryPortals[a].position+Vector3.back*2,Quaternion.identity);go.name=a==0?"Z5 Player A":"Z5 Player B";
                foreach(var d in go.GetComponents<OfflinePlayerDriver>())d.enabled=false;
                foreach(var d in go.GetComponents<PlayerRespawn>())d.enabled=false;
                actors[a]=go.GetComponent<PlayerController>();actors[a].Interacted+=OnInteract;
            }
            Switch(0);Apply();
            if(config.developerTools)gameObject.AddComponent<Z5DeveloperTools>().Initialize(this);
        }
        void OnDestroy(){foreach(var p in actors)if(p)p.Interacted-=OnInteract;}
        void Switch(int a)
        {
            active=a;for(int n=0;n<2;n++)if(actors[n]){actors[n].SetLocal(n==a);actors[n].SetSimulateWithoutInput(n!=a);}
            if(GameServices.Role is OfflineRoleProvider role)role.SetRole(a==0?PlayerRole.A_Red:PlayerRole.B_Blue);
        }
        void OnInteract(){Interact(active);}
        public void Receive(string json)
        {
            var incoming=JsonUtility.FromJson<Z5Snapshot>(json);if(incoming==null)return;
            State=incoming;
            if(lastSeed!=State.seed){Layout=new Z5Layout(State.seed,config.keyCount,config.trapCount,config.horizontal,config.vertical,config.initiallyRedOpen);lastSeed=State.seed;loading=false;BuildClueArt();}
            Apply();
        }
        public void Submit(int actor,int kind,int index)
        {
            if(State==null)return;
            if(GameServices.IsOnline){if(network)network.Request(actor,kind,index,State.revision);}
            else if(Execute(actor,kind,index,State.revision))Apply();
        }
        public bool Execute(int actor,int kind,int index,int revision)
        {
            if(actor<0||actor>1||State==null||revision!=State.revision)return false;
            var p=actors[actor];if(!p)return false;
            if(kind==7){Initialize(unchecked(State.seed+7919));message="새 퍼즐을 생성했습니다. 입구 포털에서 다시 시작하세요.";return true;}
            if(kind==8){if(p.transform.position.y>=transform.position.y-4&&!p.IsDead)return false;State.Warp(actor);return true;}
            if(State.cleared)return false;
            if(kind==0)
            {
                if((State.entered&(1<<actor))!=0||Vector3.Distance(p.transform.position,entryPortals[actor].position)>config.interactionRange)return false;
                State.entered|=1<<actor;State.Warp(actor);return true;
            }
            if((State.entered&(1<<actor))==0)return false;
            int room=State.Room(actor);
            if(kind==1)
            {
                if(index<0||index>15||RoomAt(p.transform.position)!=index)return false;
                int edge=Layout.Edge(room,index);if(edge<0||Layout.Color[edge]!=State.open)return false;
                if(config.trapOnEntry&&Layout.Traps.Contains(index)){State.Warp(actor);message="검은 달의 함정! 직전 안전방으로 돌아갑니다. 열쇠와 문 상태는 유지됩니다.";return true;}
                if(actor==0)State.previousA=room;else State.previousB=room;State.SetRoom(actor,index);return true;
            }
            if(kind==2)
            {
                if(index<0||index>=24||Layout.Color[index]<0||Layout.Color[index]==State.open||State.Inventory<=0||Time.unscaledTime<nextSwitch)return false;
                if(Layout.From[index]!=room&&Layout.To[index]!=room)return false;
                if(Vector3.Distance(p.transform.position+Vector3.up*1.5f,doors[index].position)>config.interactionRange)return false;
                // Reject a closing operation while either body occupies any open doorway.
                for(int e=0;e<24;e++)if(Layout.Color[e]==State.open)foreach(var body in actors)
                {
                    if(!body)continue;var local=doors[e].InverseTransformPoint(body.transform.position+Vector3.up);
                    if(Mathf.Abs(local.x)<.75f&&Mathf.Abs(local.z)<.8f&&Mathf.Abs(local.y)<1.2f){message="문 사이에서 한 걸음 물러난 뒤 다시 열어주세요.";return false;}
                }
                State.spent++;State.open=1-State.open;nextSwitch=Time.unscaledTime+config.switchCooldown;message="열쇠 1개 사용 · 모든 문의 상태가 반전됐습니다.";return true;
            }
            if(kind==3)
            {
                if(index<0||index>=Layout.Keys.Length||(State.keys&(1<<index))!=0||Layout.Keys[index]!=room||Vector3.Distance(p.transform.position,keyVisuals[index].position)>config.interactionRange)return false;
                State.keys|=1<<index;message="팀 공용 일회용 열쇠를 획득했습니다.";return true;
            }
            if(kind==4)
            {
                if(index<0||index>=Layout.ClueRooms.Length||Layout.ClueRooms[index]!=room||Vector3.Distance(p.transform.position,clueVisuals[index].position)>config.interactionRange)return false;
                State.clues|=1<<index;message=Clue(index);return true;
            }
            if(kind==5)
            {
                if(Vector3.Distance(p.transform.position,seals[room].position)>config.interactionRange)return false;
                if(!config.trapOnEntry&&Layout.Traps.Contains(room)){State.SetRoom(actor,actor==0?State.previousA:State.previousB);State.Warp(actor);message="봉인 함정이 발동했습니다.";return true;}
                if(room!=Layout.Exit||(config.requireBothAtSeal&&(State.entered!=3||State.roomA!=room||State.roomB!=room))){message="봉인이 응답하지 않습니다. 단서를 해독하고 두 사람이 함께 모이세요.";return false;}
                State.unlocked=true;message="마법 출구가 열렸습니다. 두 사람 모두 포털에 들어가세요.";return true;
            }
            if(kind==6)
            {
                if(!State.unlocked||room!=Layout.Exit||Vector3.Distance(p.transform.position,exitPortal.position)>2)return false;
                State.portalMask|=1<<actor;State.cleared=State.portalMask==3;return true;
            }
            return false;
        }
        string Clue(int n)
        {
            int target=n<2?Layout.Exit:Layout.Traps[(n-2)/2];string mark=n<2?"황금 태양":new string('Ⅰ',(n-2)/2+1)+" 흠집 검은 달";
            return n%2==0?mark+" — "+(target/4+1)+"번째 태양이 떠오른 날, 봉인의 방을 찾으리라.":mark+" — 벽화 속 인물 "+new string('●',target%4+1)+" ("+(target%4+1)+"명)";
        }
        void Interact(int actor)
        {
            if(State==null||actors[actor]==null)return;var pos=actors[actor].transform.position;
            if((State.entered&(1<<actor))==0){Submit(actor,0,0);return;}
            int room=State.Room(actor);
            for(int k=0;k<Layout.Keys.Length;k++)if((State.keys&(1<<k))==0&&Vector3.Distance(pos,keyVisuals[k].position)<config.interactionRange){Submit(actor,3,k);return;}
            for(int c=0;c<Layout.ClueRooms.Length;c++)if(Vector3.Distance(pos,clueVisuals[c].position)<config.interactionRange){Submit(actor,4,c);message=Clue(c);return;}
            for(int a=0;a<2;a++)if(room==Layout.Starts[a]&&Vector3.Distance(pos,startProps[a].position)<config.interactionRange)
            {message="낡은 지도 · 북(N) ↑ / 서(W) ←\n"+Map(room)+(a==0?"\n일기: 서쪽에서 창조된 문명이 비로소 빛을 발하리. 첫 번째 태양은 북쪽의 끝에서 떠올랐고, 그 빛은 동쪽으로 퍼져나갔다.":"\n벽화: 태양의 순서 = 행(N→S), 인물 수 = 열(W→E).");return;}
            if(Vector3.Distance(pos,seals[room].position)<config.interactionRange){Submit(actor,5,room);return;}
            int best=-1;float d=config.interactionRange;for(int e=0;e<24;e++)if(Layout.Color[e]>=0&&Layout.Color[e]!=State.open){float x=Vector3.Distance(pos+Vector3.up*1.5f,doors[e].position);if(x<d){d=x;best=e;}}
            if(best>=0){if(State.Inventory==0)message="열쇠가 없습니다. 탐색하거나 F8로 다시 시작하세요.";Submit(actor,2,best);}else message="문·열쇠·지도·벽화·봉인 가까이에서 E를 누르세요.";
        }
        string Map(int room){string s="    W → E\n";for(int r=0;r<4;r++){for(int c=0;c<4;c++)s+=(room==r*4+c?"[◆]":"[  ]");s+="\n";}return s+"◆ 이 지도의 위치 · 출구/함정/실시간 위치는 표시하지 않음";}
        public void Apply()
        {
            if(State==null||Layout==null)return;
            for(int e=0;e<24;e++){if(Layout.Color[e]<0)continue;bool shut=Layout.Color[e]!=State.open;doors[e].GetComponent<Renderer>().enabled=shut;doors[e].GetComponent<Collider>().enabled=shut;}
            for(int k=0;k<keyVisuals.Length;k++){bool used=k>=Layout.Keys.Length;if(!used)keyVisuals[k].position=Center(Layout.Keys[k])+new Vector3(-config.roomSize*.28f,.7f,config.roomSize*.2f);keyVisuals[k].gameObject.SetActive(!used&&(State.keys&(1<<k))==0);}
            for(int c=0;c<clueVisuals.Length;c++){bool show=c<Layout.ClueRooms.Length;clueVisuals[c].gameObject.SetActive(show);if(show)clueVisuals[c].position=Center(Layout.ClueRooms[c])+new Vector3(-4+(c/config.keyCount%5)*1.8f,1.8f,config.roomSize*.5f-.8f-(c/config.keyCount/5)*2);}
            for(int a=0;a<2;a++)startProps[a].position=Center(Layout.Starts[a])+new Vector3(-config.roomSize*.3f,0,-config.roomSize*.3f);
            exitPortal.position=Center(Layout.Exit)+new Vector3(0,1.4f,3);exitPortal.gameObject.SetActive(State.unlocked);
            for(int a=0;a<2;a++)
            {
                var p=actors[a];if(!p||GameServices.IsOnline&&!p.IsLocal)continue;
                int w=a==0?State.warpA:State.warpB,old=a==0?warpA:warpB;
                if(lastRevision!=State.revision||w!=old)p.Respawn((State.entered&(1<<a))!=0?SafePoint(State.Room(a)):entryPortals[a].position+Vector3.back*2,Quaternion.identity);
                if(State.cleared)p.Respawn(destination.position+Vector3.right*(a==0?-1:1),Quaternion.identity);
            }
            warpA=State.warpA;warpB=State.warpB;lastRevision=State.revision;
        }
        void Update()
        {
            if(State==null)return;
            if(GameServices.IsOnline)
            {
                for(int a=0;a<2;a++){var np=VaroGO.Net.NetPlayer.Find(a==0?PlayerRole.A_Red:PlayerRole.B_Blue);if(np){var body=np.GetComponent<PlayerController>();if(actors[a]!=body){actors[a]=body;lastRevision=-1;Apply();}}}
                if(Keyboard.current!=null&&Keyboard.current.eKey.wasPressedThisFrame)for(int a=0;a<2;a++)if(actors[a]&&actors[a].IsLocal)Interact(a);
            }
            else
            {
                if(Keyboard.current!=null&&Keyboard.current.tabKey.wasPressedThisFrame)Switch(1-active);
                foreach(var p in actors)if(p)p.Simulate(Time.deltaTime);
            }
            if(Keyboard.current!=null&&Keyboard.current.f8Key.wasPressedThisFrame)Submit(GameServices.IsOnline?(GameServices.Role.LocalRole==PlayerRole.A_Red?0:1):active,7,0);
            if(Keyboard.current!=null&&Keyboard.current.f9Key.wasPressedThisFrame)notebook=!notebook;
            for(int a=0;a<2;a++)
            {
                var p=actors[a];if(!p||GameServices.IsOnline&&!p.IsLocal)continue;
                if(p.transform.position.y<transform.position.y-4||p.IsDead){Submit(a,8,0);continue;}
                if((State.entered&(1<<a))==0||State.cleared)continue;
                int room=RoomAt(p.transform.position);if(room>=0&&room!=State.Room(a))Submit(a,1,room);
                if(State.unlocked&&Vector3.Distance(p.transform.position,exitPortal.position)<2)Submit(a,6,0);
            }
            if(State.cleared&&!loading){loading=true;message="Z5 클리어 · Z6 연결 대기 지점";if(!string.IsNullOrEmpty(config.nextScene))StageLoading.Load(config.nextScene);}
        }
        void BuildClueArt()
        {
            if(clueVisuals==null)return;
            for(int actor=0;actor<2;actor++)
            {
                var old=startProps[actor].Find("Map Grid");if(old)Destroy(old.gameObject);
                var grid=new GameObject("Map Grid").transform;grid.SetParent(startProps[actor],false);grid.localPosition=new Vector3(1.2f,.39f,.6f);
                for(int n=0;n<=4;n++)for(int axis=0;axis<2;axis++)
                {var bar=GameObject.CreatePrimitive(PrimitiveType.Cube);Destroy(bar.GetComponent<Collider>());bar.transform.SetParent(grid,false);bar.transform.localPosition=axis==0?new Vector3((n-2)*.25f,0,0):new Vector3(0,0,(n-2)*.2f);bar.transform.localScale=axis==0?new Vector3(.015f,.01f,.8f):new Vector3(1,.01f,.015f);bar.GetComponent<Renderer>().sharedMaterial=blue;}
                var marker=GameObject.CreatePrimitive(PrimitiveType.Sphere);Destroy(marker.GetComponent<Collider>());marker.transform.SetParent(grid,false);int room=Layout.Starts[actor];marker.transform.localPosition=new Vector3((room%4-1.5f)*.25f,.02f,(1.5f-room/4)*.2f);marker.transform.localScale=new Vector3(.11f,.04f,.11f);marker.GetComponent<Renderer>().sharedMaterial=red;
                // A distinct prop beside each map identifies the shared decoding source.
                var previous=startProps[actor].Find("Decoding Source");if(previous)Destroy(previous.gameObject);
                var source=new GameObject("Decoding Source").transform;source.SetParent(startProps[actor],false);
                source.localPosition=new Vector3(1.2f,0,1.7f);
                if(actor==0)
                {
                    for(int page=0;page<2;page++)
                    {
                        var book=GameObject.CreatePrimitive(PrimitiveType.Cube);Destroy(book.GetComponent<Collider>());book.name="Diary page";book.transform.SetParent(source,false);
                        book.transform.localPosition=new Vector3((page==0?-.22f:.22f),.3f,0);book.transform.localScale=new Vector3(.43f,.08f,.65f);book.transform.localRotation=Quaternion.Euler(0,0,page==0?-12:12);
                        book.GetComponent<Renderer>().sharedMaterial=startProps[actor].Find("Old Map").GetComponent<Renderer>().sharedMaterial;
                    }
                }
                else
                {
                    var slab=GameObject.CreatePrimitive(PrimitiveType.Cube);Destroy(slab.GetComponent<Collider>());slab.name="Ancient decoding mural";slab.transform.SetParent(source,false);slab.transform.localPosition=new Vector3(0,.9f,0);slab.transform.localScale=new Vector3(1.6f,1.6f,.12f);slab.GetComponent<Renderer>().sharedMaterial=startProps[actor].Find("Old Map").GetComponent<Renderer>().sharedMaterial;
                    for(int row=0;row<2;row++)for(int n=0;n<4;n++)
                    {
                        var symbol=GameObject.CreatePrimitive(row==0?PrimitiveType.Sphere:PrimitiveType.Capsule);Destroy(symbol.GetComponent<Collider>());symbol.transform.SetParent(source,false);symbol.name=row==0?"Sun":"Person";symbol.transform.localPosition=new Vector3((n-1.5f)*.34f,1.2f-row*.6f,-.12f);symbol.transform.localScale=row==0?new Vector3(.22f,.22f,.12f):new Vector3(.15f,.2f,.12f);symbol.GetComponent<Renderer>().sharedMaterial=row==0?red:blue;
                    }
                }
            }
            for(int n=0;n<Layout.ClueRooms.Length;n++)
            {
                var panel=clueVisuals[n];foreach(Transform child in panel)Destroy(child.gameObject);
                int target=n<2?Layout.Exit:Layout.Traps[(n-2)/2];int amount=n%2==0?target/4+1:target%4+1;
                var label=new GameObject("Paired glyph").AddComponent<TextMesh>();label.transform.SetParent(panel,false);label.transform.localPosition=new Vector3(0,.36f,-.6f);label.transform.localRotation=Quaternion.Euler(0,180,0);label.text=n<2?"SUN":"MOON "+new string('|',(n-2)/2+1);label.fontSize=32;label.characterSize=.08f;label.anchor=TextAnchor.MiddleCenter;label.color=n<2?Color.yellow:Color.black;
                for(int i=0;i<amount;i++)
                {
                    var glyph=GameObject.CreatePrimitive(n%2==0?PrimitiveType.Sphere:PrimitiveType.Capsule);glyph.name=n%2==0?"Sun order mark":"Mural person";Destroy(glyph.GetComponent<Collider>());glyph.transform.SetParent(panel,false);glyph.transform.localPosition=new Vector3((i-(amount-1)*.5f)*.21f,-.05f,-.65f);glyph.transform.localScale=n%2==0?new Vector3(.16f,.14f,.4f):new Vector3(.12f,.2f,.4f);glyph.GetComponent<Renderer>().sharedMaterial=n<2?red:blue;
                }
            }
        }
        void OnGUI()
        {
            if(State==null)return;var s=new GUIStyle(GUI.skin.box){fontSize=18,alignment=TextAnchor.UpperLeft,wordWrap=true};
            string journal="";if(notebook)for(int n=0;n<Layout.ClueRooms.Length;n++)if((State.clues&(1<<n))!=0)journal+="\n"+Clue(n);
            GUI.Box(new Rect(15,45,620,notebook?440:280),"Z5 거꾸로 문 미로 | 팀 열쇠 "+State.Inventory+" | "+(State.open==0?"빨강 열림":"파랑 열림")+"\nE 상호작용 / Tab 교대 / F8 새 퍼즐 / F9 수집 단서\n"+(notebook?"수집한 단서"+journal:message),s);
        }
    }
}
