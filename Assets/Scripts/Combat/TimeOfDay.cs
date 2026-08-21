using System;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 하루의 빛을 하나의 곡선으로 들고 있다. 낮 → 노을 → 밤을 이어 보간한다.
    ///
    /// 조명 값을 씬에 흩어 두지 않고 여기서만 뽑아 쓰는 이유는, 시간대가 바뀔 때
    /// 태양·안개·수면·하늘이 따로 놀지 않게 하기 위해서다. 노을인데 물만 한낮이면 그림이 깨진다.
    ///
    /// 선체 음영도 이 곡선을 따라 변한다. 그건 어긋난 게 아니라 시간대가 바뀐 결과다 —
    /// 밤에 일어난 전투는 밤 조명이 맞다.
    ///
    /// 지금은 진행도와 잇지 않고 낮(0)에 고정해 둔다. 3-8 시간대 단계에서 t를 항로 진행도에 물리면 된다.
    /// </summary>
    [ExecuteAlways]
    public class TimeOfDay : MonoBehaviour
    {
        /// <summary>한 시각의 빛. 곡선 위 한 점이다.</summary>
        [Serializable]
        public class Phase
        {
            public string name = "낮";

            [Tooltip("태양(달) 방향. x가 고도, y가 방위다")]
            public Vector3 sunAngles = new Vector3(50f, -30f, 0f);

            public Color sunColor = Color.white;
            public float sunIntensity = 1.2f;

            [Tooltip("하늘색. 카메라 배경이자 안개가 녹아드는 색이다")]
            public Color skyColor = new Color(0.031f, 0.102f, 0.180f);   // #081A2E

            [Tooltip("수면 albedo. 조명을 받은 결과가 목표 색이 되도록 잡은 값이다")]
            public Color seaColor = new Color(0.055f, 0.165f, 0.278f);   // #0E2A47

            [Tooltip("사방에서 오는 빛. 그림자 쪽이 새까매지지 않게 한다")]
            public Color ambientColor = new Color(0.09f, 0.13f, 0.19f);

            [Tooltip("거리 안개 밀도. 평면 가장자리를 하늘에 녹이는 값이다")]
            public float fogDensity = 0.00035f;

            [Tooltip("환경 반사 세기. 0이면 하늘 반사가 없다")]
            public float reflectionIntensity;
        }

        [Tooltip("낮. 지금 승인된 조명 값이 여기 들어 있다")]
        public Phase day = new Phase { name = "낮" };

        [Tooltip("노을. 3-8 시간대 단계에서 눈으로 보고 잡을 잠정값이다")]
        public Phase sunset = new Phase
        {
            name = "노을",
            sunAngles = new Vector3(8f, -30f, 0f),
            sunColor = new Color(1f, 0.60f, 0.35f),
            sunIntensity = 0.95f,
            skyColor = new Color(0.26f, 0.13f, 0.13f),
            seaColor = new Color(0.11f, 0.10f, 0.16f),
            ambientColor = new Color(0.16f, 0.10f, 0.10f),
            fogDensity = 0.00050f,
        };

        [Tooltip("밤. 태양이 아니라 달빛이다")]
        public Phase night = new Phase
        {
            name = "밤",
            sunAngles = new Vector3(42f, 40f, 0f),
            sunColor = new Color(0.62f, 0.71f, 1f),
            sunIntensity = 0.25f,
            skyColor = new Color(0.012f, 0.027f, 0.055f),
            seaColor = new Color(0.020f, 0.047f, 0.086f),
            ambientColor = new Color(0.03f, 0.04f, 0.07f),
            fogDensity = 0.00065f,
        };

        [Header("지금 시각")]
        [Tooltip("0이 낮, 0.5가 노을, 1이 밤. 시간대 단계에서 항로 진행도에 물린다")]
        [Range(0f, 1f)]
        public float time;

        [Header("폭풍")]
        [Tooltip("폭풍이 걸린 동안 쓸 안개 밀도. StormWeather가 켜고 끈다")]
        public float stormFogDensity = 0.006f;

        /// <summary>지금 폭풍 안개가 걸려 있는지.</summary>
        public bool StormFogActive { get; private set; }

        /// <summary>
        /// 폭풍이 없을 때의 안개 밀도. 시간대 곡선이 가진 값 그대로다.
        ///
        /// 지도 카메라가 이 값을 쓴다 — 폭풍은 바다 무대의 날씨이지 지도의 날씨가 아니다.
        /// 곡선 값을 폭풍 값으로 덮어쓰면 "평상시 값"을 물어볼 곳이 없어져,
        /// 그 값을 아는 쪽이 저마다 상수를 하나씩 들게 된다. 그러면 한쪽만 고치는 실수가 난다.
        /// </summary>
        public float CalmFogDensity => Sample(time).fogDensity;

        [Header("적용 대상")]
        public Light sun;
        public Camera seaCamera;

        [Tooltip("수면. 시간대에 따라 색이 바뀐다")]
        public Renderer[] seaRenderers = Array.Empty<Renderer>();

        private MaterialPropertyBlock block;

        /// <summary>지금 시각의 빛. 검증이 값을 직접 읽는다.</summary>
        public Phase Current => Sample(time);

        private void OnEnable()
        {
            Apply();
        }

        private void Update()
        {
            Apply();
        }

        /// <summary>
        /// 곡선 위 한 점을 뽑는다. 앞 절반이 낮→노을, 뒤 절반이 노을→밤이다.
        /// 단계로 끊지 않고 이어 보간하는 이유는, 하늘색만 봐도 얼마나 왔는지 알게 하기 위해서다.
        /// </summary>
        public Phase Sample(float t)
        {
            t = Mathf.Clamp01(t);

            Phase from = t < 0.5f ? day : sunset;
            Phase to = t < 0.5f ? sunset : night;
            float k = t < 0.5f ? t / 0.5f : (t - 0.5f) / 0.5f;

            return new Phase
            {
                name = $"{from.name}→{to.name} {k * 100f:F0}%",
                sunAngles = Vector3.Lerp(from.sunAngles, to.sunAngles, k),
                sunColor = Color.Lerp(from.sunColor, to.sunColor, k),
                sunIntensity = Mathf.Lerp(from.sunIntensity, to.sunIntensity, k),
                skyColor = Color.Lerp(from.skyColor, to.skyColor, k),
                seaColor = Color.Lerp(from.seaColor, to.seaColor, k),
                ambientColor = Color.Lerp(from.ambientColor, to.ambientColor, k),
                fogDensity = Mathf.Lerp(from.fogDensity, to.fogDensity, k),
            };
        }

        /// <summary>
        /// 폭풍 안개를 걸거나 푼다.
        ///
        /// 곡선의 낮 값을 직접 덮어쓰지 않는 이유는, 덮어쓰면 "평상시 밀도"가 사라져
        /// 지도 카메라가 참고할 값이 없어지기 때문이다. 폭풍은 곡선 위에 잠깐 얹는 덮개다.
        /// </summary>
        public void SetStormFog(bool active)
        {
            StormFogActive = active;
            Apply();
        }

        /// <summary>지금 시각을 씬에 반영한다. 재생 없이도 돌릴 수 있게 분리했다.</summary>
        public void Apply()
        {
            Phase phase = Sample(time);

            if (sun != null)
            {
                sun.transform.rotation = Quaternion.Euler(phase.sunAngles);
                sun.color = phase.sunColor;
                sun.intensity = phase.sunIntensity;
            }

            if (seaCamera != null)
            {
                seaCamera.backgroundColor = phase.skyColor;
            }

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = phase.ambientColor;

            // 씬에 하늘이 없는데도 Unity는 내장 스카이박스로 환경 반사를 먹인다.
            // 그 회색 윤기가 수면 전체에 깔려서, albedo를 검정으로 낮춰도 화면이 #1B1D22에서
            // 더 내려가지 않았다 — 목표 #0E2A47의 붉은 채널(14)보다 높아 닿을 수가 없었다.
            // 하늘을 실제로 만들 때(3-8 하늘 단계) 이 값을 곡선에서 올려 쓰면 된다.
            RenderSettings.defaultReflectionMode =
                UnityEngine.Rendering.DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = null;
            RenderSettings.reflectionIntensity = phase.reflectionIntensity;

            // 안개가 하늘색과 같아야 물이 수평선에서 하늘로 녹는다.
            // 다른 색이면 평면 가장자리가 띠로 드러난다.
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = phase.skyColor;
            RenderSettings.fogDensity = StormFogActive ? stormFogDensity : phase.fogDensity;

            ApplySeaColor(phase.seaColor);
        }

        private void ApplySeaColor(Color color)
        {
            block ??= new MaterialPropertyBlock();

            foreach (Renderer renderer in seaRenderers)
            {
                if (renderer == null)
                {
                    continue;
                }

                renderer.GetPropertyBlock(block);
                block.SetColor("_BaseColor", color);
                renderer.SetPropertyBlock(block);
            }
        }
    }
}
