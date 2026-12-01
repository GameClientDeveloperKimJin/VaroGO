using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace HiddenPath.Stage2Z5.Editor
{
    public static class Z5MazeBuilder
    {
        static Material floor,wall,iron,gold,red,blue;
        static Transform root;
        static readonly List<Transform> walls=new List<Transform>();
        static GameObject Shape(string name,Vector3 pos,Vector3 scale,Material mat,PrimitiveType type=PrimitiveType.Cube,Transform parent=null)
        {
            var g=GameObject.CreatePrimitive(type);g.name=name;g.transform.SetParent(parent?parent:root);g.transform.position=pos;g.transform.localScale=scale;g.GetComponent<Renderer>().sharedMaterial=mat;return g;
        }
        static Material Mat(string name,Color color,bool glow=false)
        {
            string path="Assets/Stage2_Z5/"+name+".mat";
            var m=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!m){m=new Material(Shader.Find("Universal Render Pipeline/Lit"));AssetDatabase.CreateAsset(m,path);}
            m.color=color;if(glow){m.EnableKeyword("_EMISSION");m.SetColor("_EmissionColor",color*1.2f);}EditorUtility.SetDirty(m);return m;
        }
        static void Wall(Vector3 p,Vector3 s)
        {walls.Add(Shape("Collapse_Wall",p,s,wall).transform);}
        public static string Build()
        {
            var scene=SceneManager.GetActiveScene();
            if(scene.path!="Assets/01_Scenes/MapDesign/MapDesign_Stage2.unity"||Application.isPlaying)throw new InvalidOperationException("Open MapDesign_Stage2 in edit mode");
            var stage=GameObject.Find("Stage02_Rough_20261127");
            if(!stage)throw new InvalidOperationException("Expected dungeon root missing");
            if(stage.transform.Find("Z5_Cooperative_Maze"))throw new InvalidOperationException("Z5 maze already exists; refusing to overwrite manual edits");
            var old=stage.transform.Find("Z5_16Rooms_InverseDoors");if(old){Undo.RecordObject(old.gameObject,"Preserve previous Z5");old.gameObject.SetActive(false);}
            root=new GameObject("Z5_Cooperative_Maze").transform;root.SetParent(stage.transform);Undo.RegisterCreatedObjectUndo(root.gameObject,"Build Z5 maze");
            floor=Mat("Floor",new Color(.25f,.24f,.29f));wall=Mat("Walls",new Color(.19f,.17f,.23f));iron=Mat("Iron",new Color(.09f,.10f,.14f));gold=Mat("Gold",new Color(.9f,.6f,.12f),true);red=Mat("Red",new Color(.95f,.08f,.14f),true);blue=Mat("Blue",new Color(.06f,.4f,1),true);
            var maze=root.gameObject.AddComponent<Z5Maze>();maze.playerPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/02_Prefabs/Client/Player.prefab");maze.red=red;maze.blue=blue;maze.gold=gold;maze.stone=wall;
            maze.origin=new Vector3(-16,6,136);maze.cell=8; var layout=new Z5MazeState(maze.initialSeed);walls.Clear();var roofs=new List<Transform>();var doors=new List<Transform>();
            string[] sky={"DAWN","NOON","DUSK","NIGHT"},relic={"SEED","CUP","CROWN","FLAME"};
            for(int room=0;room<16;room++)
            {
                var center=maze.Center(room);var rg=new GameObject("Room_"+room.ToString("00")+"_"+sky[room/4]+"_"+relic[room%4]).transform;rg.SetParent(root);
                Shape("Stone_Floor",center+Vector3.down*.36f,new Vector3(8f,.6f,8f),floor,parent:rg);
                // Recessed ceiling beams and stones physically prevent wall-jumping shortcuts.
                var roof=Shape("Ceiling_Falls_On_Trap",center+Vector3.up*5.15f,new Vector3(7.9f,.35f,7.9f),wall,parent:rg).transform;roofs.Add(roof);roof.gameObject.SetActive(false);
                for(int b=0;b<2;b++)Shape("Ceiling_Rib",center+new Vector3(b==0?-2:2,4.8f,0),new Vector3(.28f,.3f,7.8f),iron,parent:rg);
                var label=new GameObject("Common_Room_Relief");label.transform.SetParent(rg);label.transform.position=center+new Vector3(0,3.6f,3.01f);
                var tm=label.AddComponent<TextMesh>();tm.text=sky[room/4]+"\n"+relic[room%4];tm.characterSize=.075f;tm.fontSize=40;tm.anchor=TextAnchor.MiddleCenter;tm.color=new Color(.73f,.68f,.5f);
                // Furniture hugs corners, leaving every doorway and the room center clear.
                Shape("Broken_Column",center+new Vector3(-2.4f,1.05f,-2.35f),new Vector3(.7f,1.05f,.7f),wall,PrimitiveType.Cylinder,rg);
                Shape("Relic_Pedestal",center+new Vector3(2.25f,.6f,2.15f),new Vector3(1.2f,1.2f,1.1f),wall,parent:rg);
                Shape("Relic",center+new Vector3(2.25f,1.5f,2.15f),new Vector3(.45f,.6f,.45f),gold,room%2==0?PrimitiveType.Sphere:PrimitiveType.Cylinder,rg);
                Shape("Storage_Chest",center+new Vector3(-2.25f,.45f,2.25f),new Vector3(1.25f,.9f,.9f),iron,parent:rg);
                var lamp=new GameObject("Warm_Relic_Light");lamp.transform.SetParent(rg);lamp.transform.position=center+new Vector3(1.8f,3.6f,1.8f);var light=lamp.AddComponent<Light>();light.type=LightType.Point;light.color=new Color(1,.63f,.29f);light.intensity=2.8f;light.range=8;light.shadows=LightShadows.None;
            }
            for(int edge=0;edge<24;edge++)
            {
                var a=maze.Center(layout.From[edge]);var b=maze.Center(layout.To[edge]);var mid=(a+b)*.5f;bool alongX=Mathf.Abs(a.x-b.x)>1;
                Vector3 tangent=alongX?Vector3.forward:Vector3.right;
                for(int side=-1;side<=1;side+=2)Wall(mid+tangent*2.525f+Vector3.up*2.5f,alongX?new Vector3(.4f,5,2.95f):new Vector3(2.95f,5,.4f));
                Wall(mid+Vector3.up*4.1f,alongX?new Vector3(.4f,1.8f,2.1f):new Vector3(2.1f,1.8f,.4f));
                var door=Shape("Door_"+edge.ToString("00"),mid+Vector3.up*1.55f,alongX?new Vector3(.32f,3.1f,2.1f):new Vector3(2.1f,3.1f,.32f),red).transform;doors.Add(door);
                var trim=Shape("Persistent_Color_Rune",mid+Vector3.up*3.25f,alongX?new Vector3(.45f,.14f,2.15f):new Vector3(2.15f,.14f,.45f),red).transform;trim.SetParent(door,true);UnityEngine.Object.DestroyImmediate(trim.GetComponent<Collider>());
            }
            for(int row=0;row<4;row++)for(int side=0;side<2;side++)
            {
                Wall(maze.origin+new Vector3(side*32,2.5f,(row+.5f)*8f),new Vector3(.45f,5,8f));
                Wall(maze.origin+new Vector3((row+.5f)*8f,2.5f,side*32),new Vector3(8f,5,.45f));
            }
            var clueRoot=new GameObject("Runtime_Role_Clues").transform;clueRoot.SetParent(root);maze.clues=clueRoot;
            var marker=Shape("Exit_Seal_Both_Players",maze.Center(layout.Exit),new Vector3(1.4f,.1f,1.4f),gold,PrimitiveType.Cylinder).transform;UnityEngine.Object.DestroyImmediate(marker.GetComponent<Collider>());maze.exitMarker=marker;
            maze.doors=doors.ToArray();maze.ceilings=roofs.ToArray();maze.fallingWalls=walls.ToArray();maze.Preview();
            // Preview roofs are hidden only for editing; Awake enables all ceilings for play.
            EditorSceneManager.MarkSceneDirty(scene);AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(scene);
            Selection.activeGameObject=root.gameObject;SceneView.lastActiveSceneView?.LookAt(new Vector3(0,6,152),Quaternion.Euler(70,0,0),23);
            return "Saved MapDesign_Stage2: 16 rooms, 24 linked doors, 3 randomized traps, 2 separate starts. Existing Z5 retained inactive.";
        }
        public static string Audit(int seeds=1000)
        {
            int actions=0;
            for(int seed=0;seed<seeds;seed++)
            {
                var s=new Z5MazeState(seed);if(s.Trap.Count(t=>t)!=3||s.Room[0]==s.Room[1])throw new Exception("Invalid initial layout");
                // Witness: meet via initially open red component, then travel together along a safe path.
                var meet=s.Path(3,0,true);foreach(int room in meet.Skip(1))if(!s.TryMove(1,room))throw new Exception("Meeting failed");
                var path=s.Path(0,s.Exit,false);
                foreach(int room in path.Skip(1))
                {
                    int e=s.Edge(s.Room[0],room);
                    if(!s.Open[e])
                    {
                        if(s.TryOpen(1-s.Color[e],e))throw new Exception("Wrong role accepted");
                        if(!s.TryOpen(s.Color[e],e)||s.Credit)throw new Exception("Open/credit failure");
                        if(Enumerable.Range(0,24).Any(i=>s.Color[i]!=s.Color[e]&&s.Open[i]))throw new Exception("Global close failure");
                        if(Enumerable.Range(0,24).Any(i=>s.Color[i]==s.Color[e]&&!s.Open[i]))throw new Exception("Global same-color open failure");
                        if(!s.TryMove(0,room)||s.Credit)throw new Exception("Early credit");
                        if(!s.TryMove(1,room)||!s.Credit)throw new Exception("Shared replenishment failed");actions++;
                    }
                    else {if(!s.TryMove(0,room)||!s.TryMove(1,room))throw new Exception("Open passage failed");}
                }
                if(!s.Cleared||s.Failed)throw new Exception("Exit unreachable");
                // A fresh map is used so cleared-state rejection cannot mask the trap behavior.
                var trap=new Z5MazeState(seed);int t=Enumerable.Range(0,16).First(i=>trap.Trap[i]);int edge=Enumerable.Range(0,24).First(i=>trap.From[i]==t||trap.To[i]==t);
                trap.Room[0]=trap.From[edge]==t?trap.To[edge]:trap.From[edge];trap.Open[edge]=true;
                if(!trap.TryMove(0,t)||!trap.Failed||trap.Cleared)throw new Exception("Trap did not fail both-player round");
            }
            return seeds+" seeds passed; "+actions+" shared-credit cycles; safe meeting+exit, role restrictions, opposite closure, traps verified.";
        }
    }
}

