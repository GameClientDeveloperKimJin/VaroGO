using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    // Environment only: reads the shared layout, never modifies puzzle or network state.
    [DisallowMultipleComponent]
    public sealed class DoorMazeNorthLandmarks : MonoBehaviour
    {
        public const string Hint = "길을 잃은 자여, 지혜의 시선을 따라라. 모든 부엉이는 변치 않는 북을 응시한다.";
        public DoorMaze maze;
        [Tooltip("Prefab root +Z must match the face/beak direction. Replace only its Visual child.")]
        public Transform[] statues = new Transform[5];
        public Vector3[] roomOffsets = new Vector3[16];
        public int[] placedRooms = new int[5];
        int appliedSeed;
        bool applied;

        public static int[] ChooseRooms(DoorMazeModel layout)
        {
            var rooms = new List<int> { layout.Starts[0], layout.Starts[1] };
            // Junction anchors independent of exit, traps, keys and the solution.
            foreach (int room in new[] { 5, 10, 7, 8, 2, 13 })
            {
                if (!rooms.Contains(room)) rooms.Add(room);
                if (rooms.Count == 5) break;
            }
            return rooms.ToArray();
        }

        public void ApplyLayout(DoorMazeModel layout)
        {
            if (!maze || layout == null) return;
            placedRooms = ChooseRooms(layout);
            for (int i = 0; i < statues.Length && i < placedRooms.Length; i++)
            {
                if (!statues[i]) continue;
                int room = placedRooms[i];
                // DoorMaze.Center defines the northern row at world +Z, east at world +X.
                statues[i].SetPositionAndRotation(maze.Center(room) + roomOffsets[room], Quaternion.identity);
            }
            appliedSeed = layout.Seed;
            applied = true;
        }

        void LateUpdate()
        {
            if (maze && maze.View != null && (!applied || appliedSeed != maze.View.Seed)) ApplyLayout(maze.View);
        }
    }
}
