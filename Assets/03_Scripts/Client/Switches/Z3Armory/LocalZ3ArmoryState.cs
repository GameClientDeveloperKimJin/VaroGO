using System;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>Stage2 Z3 상자 쌓기·방패 꽂기 오프라인 상태: 이 PC가 바로 정한다. 온라인은 NetZ3ArmoryState가 대신한다</summary>
    public class LocalZ3ArmoryState : MonoBehaviour, IZ3ArmoryState
    {
        readonly int[] slots = { -1, -1, -1 };
        int socket = -1;

        public bool Ready => true;
        public int SlotCrate(int slot) => slot >= 0 && slot < slots.Length ? slots[slot] : -1;
        public int SocketShield => socket;
        public event Action Changed;

        public void RequestPlace(int slot, int crate)
        {
            if (!Z3ArmoryRules.CanPlace(SlotCrate, slot, crate)) return;
            slots[slot] = crate;
            Changed?.Invoke();
        }

        public void RequestInsert(int shield, PlayerRole requester)
        {
            if (socket >= 0 || shield < 0) return;
            socket = shield;
            Changed?.Invoke();
        }
    }
}
