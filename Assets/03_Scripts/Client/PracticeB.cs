using UnityEngine;

public static class PracticeB
{
    // 웨이브 번호(1부터)를 받아 적 수를 반환. 기본 3마리 + 웨이브마다 2마리 증가.
    public static int GetEnemyCount(int wave)
    {
        if (wave < 1) return 0;
        return 3 + (wave - 1) * 2;
    }
}
