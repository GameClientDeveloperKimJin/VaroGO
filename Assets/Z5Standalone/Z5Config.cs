using UnityEngine;
namespace HiddenPath.Z5Standalone
{
    [CreateAssetMenu(menuName="Hidden Path/Z5 Standalone Config")]
    public sealed class Z5Config : ScriptableObject
    {
        public float roomSize=18, wallHeight=7, doorWidth=3.6f;
        public int seed=51204, keyCount=4, trapCount=2;
        public bool randomSeedOnPlay=true, initiallyRedOpen=true;
        [Tooltip("Offline-only developer shortcuts. Disable for normal playtests.")]
        public bool developerTools=true;
        public bool trapOnEntry=true, requireBothAtSeal=true;
        [Tooltip("Current prototype uses a shared team inventory. Personal ownership needs a separate validated ruleset.")]
        public bool sharedKeys=true;
        public float interactionRange=3.2f, switchCooldown=.65f;
        public string nextScene="";
        public int[] horizontal={1,1,0, 1,-1,0, -1,1,-1, 1,0,1};
        public int[] vertical={0,0,0,1, 1,0,1,1, 0,-1,0,0};
    }
}
