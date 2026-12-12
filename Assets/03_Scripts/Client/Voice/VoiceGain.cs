using UnityEngine;

namespace VaroGO.Client.Voice
{
    /// <summary>
    /// 상대 목소리를 원본보다 크게 키운다. AudioSource.volume은 1이 최대라 따로 증폭해야 한다.
    /// 큰 소리는 찢어지지 않게 1 아래로 부드럽게 눌러 준다.
    /// VoiceSpatialAudio가 상대 AudioSource 오브젝트에 런타임에 붙인다.
    /// </summary>
    public class VoiceGain : MonoBehaviour
    {
        const float Knee = 0.7f;        // 이 크기부터 눌러 준다

        // 상대 음성 볼륨의 100% 초과분 (2 = 200%). 1 이하면 원본 그대로 통과
        public volatile float Gain = 1f;

        // 오디오 스레드에서 호출된다 (Unity API 사용 금지)
        void OnAudioFilterRead(float[] data, int channels)
        {
            float gain = Gain;
            if (gain <= 1f) return;
            for (int i = 0; i < data.Length; i++) data[i] = Amplify(data[i], gain);
        }

        public static float Amplify(float x, float gain)
        {
            x *= gain;
            float abs = x < 0f ? -x : x;
            if (abs <= Knee) return x;
            float y = Knee + (1f - Knee) * (float)System.Math.Tanh((abs - Knee) / (1f - Knee));
            return x < 0f ? -y : y;
        }
    }
}
