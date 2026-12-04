using System;
using System.Linq;
using UnityEngine;
namespace HiddenPath.Z5Standalone.Editor
{
    public static class Z5PlayAudit
    {
        static void Need(bool ok,string message){if(!ok)throw new Exception(message);}
        public static string DoorTraversal()
        {
            Need(Application.isPlaying,"Play mode required");
            var s=UnityEngine.Object.FindFirstObjectByType<Z5Session>();
            var player=s.actors[0];var cc=player.GetComponent<CharacterController>();
            int original=s.State.open;int checks=0;
            try
            {
                s.actors[1].Respawn(s.entryPortals[1].position,Quaternion.identity);
                for(int color=0;color<2;color++)
                {
                    s.State.open=color;s.Apply();
                    for(int edge=0;edge<24;edge++)
                    {
                        Vector3 direction=(s.Center(s.Layout.To[edge])-s.Center(s.Layout.From[edge])).normalized;
                        Vector3 middle=(s.Center(s.Layout.From[edge])+s.Center(s.Layout.To[edge]))*.5f;
                        player.Respawn(middle-direction*2.5f,Quaternion.identity);
                        Physics.SyncTransforms();
                        for(int step=0;step<60;step++)cc.Move(direction*.1f+Vector3.down*.03f);
                        float crossed=Vector3.Dot(player.transform.position-middle,direction);
                        bool shouldPass=s.Layout.Color[edge]==color;
                        Need(shouldPass?crossed>1:crossed<0,"Collider traversal mismatch at edge "+edge+", color "+color+", displacement "+crossed);
                        checks++;
                    }
                }
                return "PASS: "+checks+" CharacterController doorway/wall traversals across both global colors. Actual collider movement; not a keyboard or network test.";
            }
            finally{s.State.open=original;s.Initialize(51204);s.Apply();}
        }
        public static string Run()
        {
            Need(Application.isPlaying,"Play mode required");var s=UnityEngine.Object.FindFirstObjectByType<Z5Session>();s.Initialize(51204);s.Apply();
            float cooldown=s.config.switchCooldown;
            try
            {
                s.config.switchCooldown=0;
                for(int a=0;a<2;a++){s.actors[a].Respawn(s.entryPortals[a].position+Vector3.back,Quaternion.identity);Need(s.Execute(a,0,0,s.State.revision),"Entry failed");s.Apply();}
                Action collect=()=>{
                    for(int a=0;a<2;a++)
                    {
                        for(int k=0;k<s.Layout.Keys.Length;k++)if(s.Layout.Keys[k]==s.State.Room(a)&&(s.State.keys&(1<<k))==0){s.actors[a].Respawn(s.keyVisuals[k].position,Quaternion.identity);Need(s.Execute(a,3,k,s.State.revision),"Key failed");Need(!s.Execute(a,3,k,s.State.revision),"Duplicate pickup accepted");s.Apply();}
                        for(int c=0;c<s.Layout.ClueRooms.Length;c++)if(s.Layout.ClueRooms[c]==s.State.Room(a)){s.actors[a].Respawn(s.clueVisuals[c].position,Quaternion.identity);Need(s.Execute(a,4,c,s.State.revision),"Clue failed");}
                        s.actors[a].Respawn(s.SafePoint(s.State.Room(a)),Quaternion.identity);
                    }
                };
                collect();int switches=0;
                foreach(int command in s.Layout.Solution)
                {
                    if(command<200){int actor=command/100,room=command%100;s.actors[actor].Respawn(s.SafePoint(room),Quaternion.identity);Need(s.Execute(actor,1,room,s.State.revision),"Move failed");}
                    else
                    {
                        int actor=(command-200)/24,edge=(command-200)%24;var room=s.State.Room(actor);var toward=(s.Center(room)-s.doors[edge].position);toward.y=0;toward.Normalize();s.actors[actor].Respawn(s.doors[edge].position+toward*2.1f-Vector3.up*1.7f,Quaternion.identity);
                        int before=s.State.Inventory;Need(s.Execute(actor,2,edge,s.State.revision),"Door failed");Need(s.State.Inventory==before-1,"Key not spent once");Need(!s.Execute(actor,2,edge,s.State.revision),"Duplicate open accepted");switches++;s.actors[actor].Respawn(s.SafePoint(room),Quaternion.identity);
                    }
                    s.Apply();collect();
                }
                Need(s.State.roomA==s.Layout.Exit&&s.State.roomB==s.Layout.Exit,"No reunion");Need(s.State.clues==(1<<s.Layout.ClueRooms.Length)-1,"Clues missing");
                s.actors[0].Respawn(s.seals[s.Layout.Exit].position+Vector3.back*2,Quaternion.identity);Need(s.Execute(0,5,s.Layout.Exit,s.State.revision),"Seal failed");s.Apply();
                for(int a=0;a<2;a++){s.actors[a].Respawn(s.exitPortal.position,Quaternion.identity);Need(s.Execute(a,6,0,s.State.revision),"Exit failed");}
                Need(s.State.cleared,"Not cleared");s.Apply();
                return "PASS: both entry portals, full generated solution, key pickup deduplication, "+switches+" global flips, clue collection, seal, two-player exit. Positions scripted; not manual navigation or two-PC test.";
            }
            finally{s.config.switchCooldown=cooldown;s.Initialize(51204);s.Apply();}
        }
        public static string ReferenceExample()
        {
            var c=UnityEditor.AssetDatabase.LoadAssetAtPath<Z5Config>("Assets/Z5Standalone/Z5Config.asset");var l=new Z5Layout(1,4,2,c.horizontal,c.vertical,true);
            l.Starts=new[]{12,15};l.Exit=4;l.Traps=new[]{3,9};l.Keys=new[]{8,11,5,6};
            int[] ra={12,8,4,5},rb={15,11,7,6,2,1,0,4};
            for(int i=1;i<ra.Length;i++)if(l.Edge(ra[i-1],ra[i])<0)throw new Exception("Reference A edge missing");
            for(int i=1;i<rb.Length;i++)if(l.Edge(rb[i-1],rb[i])<0)throw new Exception("Reference B edge missing");
            int[] expected={0,1,1,0,1,0,0,1,1,0};int[] actual=ra.Skip(1).Select((r,i)=>l.Color[l.Edge(ra[i],r)]).Concat(rb.Skip(1).Select((r,i)=>l.Color[l.Edge(rb[i],r)])).ToArray();
            if(!actual.SequenceEqual(expected))throw new Exception("Reference colors differ: "+string.Join(",",actual));
            if(l.Solve(0)==null)throw new Exception("Reference unsolvable");return "Reference R13/R16 → R05, traps R04/R10, keys R09/R12/R06/R07: edges/colors and joint-state solvability verified (clue placement not specified in source example).";
        }
    }
}
