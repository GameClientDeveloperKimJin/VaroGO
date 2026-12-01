using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
namespace HiddenPath.Stage2Z6.Editor
{
    public static class Z6Builder
    {
        static Transform root;static Material iron,stone,lava,gold,red,blue,purple;
        static Material Mat(string name,Color color,float glow=0)
        {
            string path="Assets/Stage2_Z6/"+name+".mat";var m=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!m){m=new Material(Shader.Find("Universal Render Pipeline/Lit"));AssetDatabase.CreateAsset(m,path);}m.color=color;
            if(glow>0){m.EnableKeyword("_EMISSION");m.SetColor("_EmissionColor",color*glow);}EditorUtility.SetDirty(m);return m;
        }
        static GameObject Shape(string name,Vector3 p,Vector3 s,Material mat,PrimitiveType type=PrimitiveType.Cube,Transform parent=null,bool collision=true)
        {
            var g=GameObject.CreatePrimitive(type);g.name=name;g.transform.SetParent(parent?parent:root);g.transform.position=p;g.transform.localScale=s;g.GetComponent<Renderer>().sharedMaterial=mat;
            if(!collision)UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());return g;
        }
        static Transform Wing(Vector3 at,Transform parent,Material mat,bool left)
        {
            string path="Assets/Stage2_Z6/BatWing.asset";var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(!mesh){mesh=new Mesh();mesh.vertices=new[]{Vector3.zero,new Vector3(1.7f,.35f,0),new Vector3(1.35f,-.35f,0),new Vector3(.8f,-.15f,0),new Vector3(.4f,-.4f,0)};mesh.triangles=new[]{0,1,2,0,2,3,0,3,4,2,1,0,3,2,0,4,3,0};mesh.RecalculateNormals();mesh.RecalculateBounds();AssetDatabase.CreateAsset(mesh,path);}
            var g=new GameObject(left?"Left_Wing":"Right_Wing");g.transform.SetParent(parent);g.transform.position=at;g.transform.localScale=new Vector3(left?-1:1,1,1);g.AddComponent<MeshFilter>().sharedMesh=mesh;g.AddComponent<MeshRenderer>().sharedMaterial=mat;return g.transform;
        }
        public static string Build()
        {
            var scene=SceneManager.GetActiveScene();if(scene.path!="Assets/01_Scenes/MapDesign/MapDesign_Stage2.unity"||Application.isPlaying)throw new Exception("Target scene is not open in edit mode");
            var stage=GameObject.Find("Stage02_Rough_20261127").transform;if(stage.Find("Z6_Playable_ChainChasm"))throw new Exception("Already built; preserve manual edits");
            var old=stage.Find("Z6_Lava_IronSwings");foreach(Transform t in old)if(t.name.StartsWith("Swing_")||t.name.StartsWith("Lava_")||t.name.StartsWith("FlyingObstacle")||t.name.StartsWith("Saw_")||t.name.StartsWith("Label_Z6")){Undo.RecordObject(t.gameObject,"Replace Z6 hazard placeholder");t.gameObject.SetActive(false);}
            var dressing=stage.Find("Dungeon_Spatial_Pass/Z6_Furnace_SwingHall");if(dressing){Undo.RecordObject(dressing.gameObject,"Replace Z6 overhead dressing");dressing.gameObject.SetActive(false);}
            root=new GameObject("Z6_Playable_ChainChasm").transform;root.SetParent(stage);Undo.RegisterCreatedObjectUndo(root.gameObject,"Build Z6 traversal");
            iron=Mat("Iron",new Color(.12f,.16f,.2f));stone=Mat("Stone",new Color(.24f,.22f,.28f));lava=Mat("Lava",new Color(1,.12f,.01f),1.5f);gold=Mat("Warning",new Color(1,.65f,.05f),2);red=Mat("RedBat",new Color(.75f,.08f,.12f),.4f);blue=Mat("BlueBat",new Color(.05f,.3f,.9f),.4f);purple=Mat("CommonBat",new Color(.35f,.1f,.5f),.3f);
            var course=root.gameObject.AddComponent<Z6Course>();course.playerPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/02_Prefabs/Client/Player.prefab");
            Shape("Lava_Death_Surface",new Vector3(0,1.5f,203),new Vector3(26,.25f,34),lava,collision:false);
            var platforms=new List<Z6Swing>();
            for(int i=0;i<6;i++)
            {
                Vector3 p=new Vector3(i%2==0?-1:1,5.95f+i*.45f,188.5f+i*5.4f);
                var deck=Shape("IronSwing_"+(i+1),p,new Vector3(4.6f,.5f,4.2f),iron);
                var sw=deck.AddComponent<Z6Swing>();sw.period=2.4f+i*.14f;sw.amplitude=1.25f+i*.05f;sw.phase=i*.85f;
                platforms.Add(sw);var chains=new List<Transform>();var anchors=new List<Vector3>();
                for(int n=0;n<4;n++)
                {
                    Vector3 bottom=p+new Vector3(n%2==0?-2:2,.25f,n<2?-1.7f:1.7f);Vector3 top=new Vector3(bottom.x,17,bottom.z);
                    var ch=Shape("Chain_"+(i+1)+"_"+n,(top+bottom)*.5f,new Vector3(.09f,(top.y-bottom.y)*.5f,.09f),iron,PrimitiveType.Cylinder,collision:false).transform;chains.Add(ch);anchors.Add(top);
                }
                sw.chains=chains.ToArray();sw.anchors=anchors.ToArray();
                Shape("Overhead_Anchor_Beam",new Vector3(0,17.3f,p.z),new Vector3(26,.7f,.6f),stone);
                for(int stripe=0;stripe<5;stripe++)Shape("Deck_Grate",p+new Vector3(-1.6f+stripe*.8f,.27f,0),new Vector3(.06f,.04f,3.8f),gold,parent:deck.transform,collision:false);
            }
            course.swings=platforms.ToArray();var bats=new List<Z6Bat>();
            for(int i=0;i<3;i++)
            {
                Vector3 p=new Vector3(0,7.8f+i*.55f,199.3f+i*5.4f);var g=new GameObject(i==0?"Bat_Common":i==1?"Bat_RedOnly":"Bat_BlueOnly");g.transform.SetParent(root);g.transform.position=p;
                var mat=i==0?purple:i==1?red:blue;var bat=g.AddComponent<Z6Bat>();bat.course=course;bat.visibleRole=i-1;bat.period=7+i*.6f;bat.phase=i*2.1f;
                Shape("Bat_Body",p,new Vector3(.65f,.85f,.5f),mat,PrimitiveType.Sphere,g.transform,false);
                for(int side=-1;side<=1;side+=2){Shape("Ear",p+new Vector3(side*.2f,.45f,0),new Vector3(.16f,.4f,.15f),mat,parent:g.transform,collision:false).transform.rotation=Quaternion.Euler(0,0,side*20);Shape("Eye",p+new Vector3(side*.13f,.12f,-.24f),Vector3.one*.1f,gold,PrimitiveType.Sphere,g.transform,false);}
                bat.leftWing=Wing(p+Vector3.left*.22f,g.transform,mat,true);bat.rightWing=Wing(p+Vector3.right*.22f,g.transform,mat,false);bats.Add(bat);
            }
            course.bats=bats.ToArray();var saws=new List<Transform>();
            for(int i=0;i<2;i++)
            {
                var g=new GameObject("Moving_Saw_"+(i+1));g.transform.SetParent(root);Vector3 p=new Vector3(0,7.5f+i*.8f,202+i*8);g.transform.position=p;
                Shape("Saw_Disc",p,new Vector3(2,.12f,2),iron,PrimitiveType.Cylinder,g.transform,false).transform.rotation=Quaternion.Euler(90,0,0);
                for(int n=0;n<12;n++){float a=n*Mathf.PI/6;Shape("Tooth",p+new Vector3(Mathf.Cos(a),Mathf.Sin(a),0),new Vector3(.4f,.4f,.18f),stone,parent:g.transform,collision:false).transform.rotation=Quaternion.Euler(0,0,n*30+45);}
                saws.Add(g.transform);Shape("Saw_Travel_Rail",p+Vector3.up*1.8f,new Vector3(13,.15f,.2f),iron,collision:false);
            }
            course.saws=saws.ToArray();var eruptions=new List<Transform>();var warning=new List<Transform>();
            for(int i=0;i<2;i++)
            {
                Vector3 p=new Vector3(i==0?-2:2,6,196+i*10);
                eruptions.Add(Shape("Timed_Lava_Jet",p,new Vector3(1.6f,4.5f,1.6f),lava,PrimitiveType.Cylinder,collision:false).transform);
                warning.Add(Shape("Eruption_Warning_Ring",new Vector3(p.x,1.7f,p.z),new Vector3(2.5f,.08f,2.5f),gold,PrimitiveType.Cylinder,collision:false).transform);
            }
            course.eruptions=eruptions.ToArray();course.warnings=warning.ToArray();
            for(int i=0;i<4;i++){var l=new GameObject("Lava_Glow");l.transform.SetParent(root);l.transform.position=new Vector3(i%2==0?-8:8,4,190+i*8);var light=l.AddComponent<Light>();light.color=new Color(1,.3f,.05f);light.range=15;light.intensity=3;}
            EditorSceneManager.MarkSceneDirty(scene);AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(scene);Selection.activeGameObject=root.gameObject;SceneView.lastActiveSceneView?.LookAt(new Vector3(0,7,203),Quaternion.Euler(55,25,0),29);
            return "Saved current MapDesign_Stage2: 6 swings, 3 grab bats, 2 saws, 2 eruptions; entrance/exit retained; no middle island.";
        }
    }
}

