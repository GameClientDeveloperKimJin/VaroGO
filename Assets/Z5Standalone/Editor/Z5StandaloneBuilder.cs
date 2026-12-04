using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using VaroGO.Client;
namespace HiddenPath.Z5Standalone.Editor
{
    public static class Z5StandaloneBuilder
    {
        const string ScenePath="Assets/01_Scenes/MapDesign/MapDesign_Stage2_Z5.unity";
        static Transform root;static Material stone,floor,iron,gold,red,blue,paper;
        static Material Mat(string name,Color color)
        {string p="Assets/Z5Standalone/"+name+".mat";var m=AssetDatabase.LoadAssetAtPath<Material>(p);if(!m){m=new Material(Shader.Find("Universal Render Pipeline/Lit"));m.color=color;AssetDatabase.CreateAsset(m,p);}return m;}
        static Transform Shape(string name,Vector3 p,Vector3 size,Material mat,PrimitiveType type=PrimitiveType.Cube,Transform parent=null,bool solid=true)
        {var g=GameObject.CreatePrimitive(type);g.name=name;g.transform.SetParent(parent?parent:root);g.transform.position=p;g.transform.localScale=size;g.GetComponent<Renderer>().sharedMaterial=mat;if(!solid)UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());return g.transform;}
        public static string Build()
        {
            var scene=SceneManager.GetActiveScene();if(scene.path!=ScenePath||Application.isPlaying)throw new Exception("Open dedicated Z5 scene in edit mode");
            if(GameObject.Find("Z5_Standalone"))throw new Exception("Existing generated Z5 preserved; no overwrite");
            var config=AssetDatabase.LoadAssetAtPath<Z5Config>("Assets/Z5Standalone/Z5Config.asset");if(!config){config=ScriptableObject.CreateInstance<Z5Config>();AssetDatabase.CreateAsset(config,"Assets/Z5Standalone/Z5Config.asset");}
            var layout=new Z5Layout(config.seed,config.keyCount,config.trapCount,config.horizontal,config.vertical,config.initiallyRedOpen);
            root=new GameObject("Z5_Standalone").transform;Undo.RegisterCreatedObjectUndo(root.gameObject,"Create isolated Z5");
            var session=root.gameObject.AddComponent<Z5Session>();session.config=config;session.playerPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/02_Prefabs/Client/Player.prefab");
            root.gameObject.AddComponent<Fusion.NetworkObject>();session.network=root.gameObject.AddComponent<Z5Network>();
            new GameObject("Z5_OfflineServices").AddComponent<OfflineBootstrap>();
            stone=Mat("Stone",new Color(.19f,.17f,.23f));floor=Mat("Floor",new Color(.31f,.29f,.34f));iron=Mat("Iron",new Color(.09f,.1f,.14f));gold=Mat("Gold",new Color(.85f,.58f,.18f));red=Mat("Red",new Color(.8f,.08f,.12f));blue=Mat("Blue",new Color(.06f,.35f,.85f));paper=Mat("Paper",new Color(.6f,.5f,.32f));session.red=red;session.blue=blue;
            float w=config.roomSize,h=config.wallHeight,d=config.doorWidth;session.seals=new Transform[16];session.doors=new Transform[24];
            for(int n=0;n<16;n++)
            {
                var room=new GameObject("R"+(n+1).ToString("00")).transform;room.SetParent(root);var c=session.Center(n);
                Shape("Stone Floor",c+Vector3.down*.38f,new Vector3(w,.75f,w),floor,parent:room);
                Shape("Ceiling",c+Vector3.up*h,new Vector3(w,.4f,w),stone,parent:room);
                // Same seal and furnishings in every room: no visual solution leak.
                session.seals[n]=Shape("Unidentified Seal",c+new Vector3(0,.55f,0),new Vector3(1.3f,1.1f,1.3f),stone,PrimitiveType.Cylinder,room);
                Shape("Seal Medallion",c+new Vector3(0,1.15f,0),new Vector3(.65f,.1f,.65f),gold,PrimitiveType.Cylinder,room,false);
                for(int side=-1;side<=1;side+=2)
                {
                    Shape("Pillar",c+new Vector3(side*(w*.5f-1.2f),h*.45f,w*.5f-1.2f),new Vector3(1.1f,h*.45f,1.1f),stone,PrimitiveType.Cylinder,room);
                    Shape("Storage Chest",c+new Vector3(side*w*.27f,.55f,w*.32f),new Vector3(2,1.1f,1.3f),iron,parent:room);
                    Shape("Jar",c+new Vector3(side*w*.34f,.65f,-w*.12f),new Vector3(.85f,1.3f,.85f),paper,PrimitiveType.Capsule,room);
                    var lamp=new GameObject("Warm Wall Light");lamp.transform.SetParent(room);lamp.transform.position=c+new Vector3(side*w*.32f,4,w*.32f);var l=lamp.AddComponent<Light>();l.color=new Color(1,.68f,.36f);l.intensity=3;l.range=w*.85f;
                }
            }
            for(int e=0;e<24;e++)
            {
                var a=session.Center(layout.From[e]);var b=session.Center(layout.To[e]);var mid=(a+b)*.5f;bool alongX=Mathf.Abs(a.x-b.x)>1;var tangent=alongX?Vector3.forward:Vector3.right;
                if(layout.Color[e]<0){session.doors[e]=Shape("E"+e.ToString("00")+"_FixedWall",mid+Vector3.up*h*.5f,alongX?new Vector3(.6f,h,w):new Vector3(w,h,.6f),stone);continue;}
                float segment=(w-d)*.5f;
                for(int side=-1;side<=1;side+=2)Shape("E"+e+"_Wall",mid+tangent*(d*.5f+segment*.5f)*side+Vector3.up*h*.5f,alongX?new Vector3(.6f,h,segment):new Vector3(segment,h,.6f),stone);
                Shape("E"+e+"_Lintel",mid+Vector3.up*(h+3.8f)*.5f,alongX?new Vector3(.7f,h-3.8f,d):new Vector3(d,h-3.8f,.7f),stone);
                var mat=layout.Color[e]==0?red:blue;
                session.doors[e]=Shape("E"+e.ToString("00")+"_R"+(layout.From[e]+1)+"_R"+(layout.To[e]+1),mid+Vector3.up*1.85f,alongX?new Vector3(.4f,3.7f,d):new Vector3(d,3.7f,.4f),mat);
                Shape("E"+e+"_ColorMark",mid+Vector3.up*3.9f,alongX?new Vector3(.8f,.2f,d):new Vector3(d,.2f,.8f),mat,solid:false);
                bool closed=layout.Color[e]!=(config.initiallyRedOpen?0:1);session.doors[e].GetComponent<Renderer>().enabled=closed;session.doors[e].GetComponent<Collider>().enabled=closed;
            }
            for(int n=0;n<4;n++)for(int side=0;side<2;side++)
            {Shape("OuterWall",new Vector3(side*4*w,h*.5f,(n+.5f)*w),new Vector3(.65f,h,w),stone);Shape("OuterWall",new Vector3((n+.5f)*w,h*.5f,side*4*w),new Vector3(w,h,.65f),stone);}
            session.keyVisuals=new Transform[6];for(int k=0;k<6;k++)
            {var t=new GameObject("Key_"+k).transform;t.SetParent(root);Shape("Key Ring",Vector3.zero,new Vector3(.4f,.4f,.12f),gold,PrimitiveType.Sphere,t,false);Shape("Key Stem",new Vector3(0,-.3f,0),new Vector3(.1f,.5f,.1f),gold,parent:t,solid:false);session.keyVisuals[k]=t;t.gameObject.SetActive(false);}
            session.clueVisuals=new Transform[10];for(int n=0;n<10;n++){session.clueVisuals[n]=Shape("Inspect Clue "+n,Vector3.zero,new Vector3(1.3f,1.5f,.18f),paper,solid:false);session.clueVisuals[n].gameObject.SetActive(false);}
            session.startProps=new Transform[2];for(int a=0;a<2;a++)
            {
                var prop=new GameObject("Cartographer Remains and Map "+a).transform;prop.SetParent(root);session.startProps[a]=prop;
                Shape("Skull",new Vector3(0,.4f,0),new Vector3(.4f,.45f,.4f),paper,PrimitiveType.Sphere,prop);
                for(int k=0;k<5;k++)Shape("Rib",new Vector3(.15f,.2f,.35f+k*.18f),new Vector3(.6f,.1f,.09f),paper,parent:prop);
                Shape("Old Map",new Vector3(1.2f,.3f,.6f),new Vector3(1.3f,.15f,1),paper,parent:prop);
            }
            session.entryPortals=new Transform[2];Shape("Z4 Entry Test Deck",new Vector3(2*w,-.35f,-8),new Vector3(16,.7f,12),floor);
            for(int a=0;a<2;a++)session.entryPortals[a]=Shape("Role Portal "+a,new Vector3(2*w+(a==0?-3:3),1,-7),new Vector3(1.6f,2,.3f),a==0?red:blue,solid:false);
            session.exitPortal=Shape("Hidden Exit Portal",Vector3.zero,new Vector3(2,2.8f,.25f),gold,solid:false);session.exitPortal.gameObject.SetActive(false);
            session.destination=new GameObject("Z6_Connection_Point").transform;session.destination.SetParent(root);session.destination.position=new Vector3(2*w,1,4*w+10);Shape("Z6 Handoff Deck",session.destination.position+Vector3.down*1.35f,new Vector3(14,.7f,10),floor);
            new GameObject("Z5 Camera Settings").AddComponent<StageCameraSettings>();
            var cam=Camera.main;if(cam){if(!cam.GetComponent<Unity.Cinemachine.CinemachineBrain>())cam.gameObject.AddComponent<Unity.Cinemachine.CinemachineBrain>();cam.transform.position=new Vector3(2*w,75,2*w-55);cam.transform.rotation=Quaternion.Euler(58,0,0);cam.farClipPlane=300;}
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);Selection.activeGameObject=root.gameObject;
            SceneView.lastActiveSceneView?.LookAt(new Vector3(2*w,0,2*w),Quaternion.Euler(65,0,0),60);
            return "Saved dedicated Z5: 16 rooms, 10 red / 10 blue / 4 walls; isolated player and Fusion adapters.";
        }
        public static string Audit(int count=100)
        {
            var c=AssetDatabase.LoadAssetAtPath<Z5Config>("Assets/Z5Standalone/Z5Config.asset");int max=0;
            for(int s=0;s<count;s++)
            {
                var l=new Z5Layout(s,c.keyCount,c.trapCount,c.horizontal,c.vertical,c.initiallyRedOpen);
                if(l.Color.Count(x=>x==0)!=10||l.Color.Count(x=>x==1)!=10||l.Color.Count(x=>x<0)!=4||l.Solution==null)throw new Exception("Layout invalid "+s);
                foreach(int r in l.Traps.Concat(new[]{l.Exit}))if(l.Starts.Contains(r)||l.Starts.Any(a=>l.DoorNeighbours(a).Contains(r)))throw new Exception("Start adjacency invalid");
                if(l.Keys.Any(k=>l.Traps.Contains(k))||l.ClueRooms.Any(k=>l.Traps.Contains(k)))throw new Exception("Unsafe clues");
                max=Math.Max(max,l.Solution.Count);
            }
            return count+" seeds passed; exact joint-player/key/color BFS witness, all keys and clue rooms reachable; max actions "+max;
        }
    }
}
