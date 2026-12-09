using System;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>Stage2 Z3 상자 놓기·방패 꽂기 오프라인 상태: 이 PC가 바로 정한다. 온라인은 NetZ3ArmoryState가 대신한다</summary>
    public class LocalZ3ArmoryState : MonoBehaviour, IZ3ArmoryState
    {
        readonly Vector3[] poses = new Vector3[Z3ArmoryRules.CrateCount];
        readonly float[] yaws = new float[Z3ArmoryRules.CrateCount];
        readonly bool[] placed = new bool[Z3ArmoryRules.CrateCount];
        int socket = -1;
        readonly Vector4[] shots = new Vector4[Z3ArmoryRules.LauncherCount];
        readonly bool[] shotSet = new bool[Z3ArmoryRules.LauncherCount];
        Z3Armory armory;

        public bool Ready => true;
        public int SocketShield => socket;
        public event Action Changed;

        static bool Ok(int crate) => crate >= 0 && crate < Z3ArmoryRules.CrateCount;

        public bool CratePose(int crate, out Vector3 position, out float yaw)
        {
            position = default; yaw = 0f;
            if (!Ok(crate) || !placed[crate]) return false;
            position = poses[crate]; yaw = yaws[crate];
            return true;
        }

        public void RequestPlace(int crate, Vector3 position, float yaw)
        {
            if (!Ok(crate)) return;
            if (armory == null) armory = GetComponent<Z3Armory>();
            if (armory != null && !armory.ValidatePlace(crate, position, yaw)) return;
            poses[crate] = position; yaws[crate] = yaw; placed[crate] = true;
            Changed?.Invoke();
        }

        public void RequestLift(int crate)
        {
            if (!Ok(crate) || !placed[crate]) return;
            placed[crate] = false;
            Changed?.Invoke();
        }

        public void RequestInsert(int shield, PlayerRole requester)
        {
            if (socket >= 0 || shield < 0) return;
            socket = shield;
            Changed?.Invoke();
        }

        public bool CanDecideShots => true;

        public bool Shot(int launcher, out Vector4 shot)
        {
            shot = default;
            if (launcher < 0 || launcher >= shots.Length || !shotSet[launcher]) return false;
            shot = shots[launcher];
            return true;
        }

        public void PublishShot(int launcher, Vector4 shot)
        {
            if (launcher < 0 || launcher >= shots.Length) return;
            shots[launcher] = shot; shotSet[launcher] = true; // Changed는 안 부른다 (상자·방패 연출과 무관)
        }
    }
}
