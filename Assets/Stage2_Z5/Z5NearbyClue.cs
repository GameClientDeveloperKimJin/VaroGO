using UnityEngine;
namespace HiddenPath.Stage2Z5
{
    public sealed class Z5NearbyClue : MonoBehaviour
    {
        public Z5Maze maze;
        void LateUpdate(){var r=GetComponent<Renderer>();if(!r)return;r.enabled=maze&&maze.Running&&Vector3.Distance(maze.Actors[maze.Active].transform.position+Vector3.up*1.4f,transform.position)<2.8f;}
    }
}
