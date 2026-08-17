using System.Collections.Generic;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 해적 보트 편대. 스폰 위치와 붙을 자리를 배분하고 매 프레임 보트를 움직인다.
    ///
    /// 6척을 한꺼번에 보내면 다 붙은 뒤로는 쏠 표적이 없다. 그래서 2척씩 세 파로 나눠
    /// 20초 간격으로 보낸다. 파마다 오는 방향이 달라, 보안관을 어디로 옮길지가 계속 생긴다.
    /// </summary>
    public class PirateSquad : MonoBehaviour
    {
        public CombatShipController ship;
        public List<PirateBoat> boats = new List<PirateBoat>();

        [Header("파상 스폰")]
        [Tooltip("이번 전투에 실제로 투입할 척수. 목록보다 적으면 나머지는 쓰지 않는다")]
        public int boatCount = 6;

        [Tooltip("한 파에 보낼 척수")]
        public int boatsPerWave = 2;

        [Tooltip("파 사이 간격 (초)")]
        public float waveInterval = 20f;

        [Tooltip("좌현·우현 스폰 거리 범위 (m). 보안관 사거리 400 m 경계에 맞춘다")]
        public float spawnDistanceMin = 400f;
        public float spawnDistanceMax = 450f;

        [Tooltip("선미 스폰 거리 (m). 순수 추격이라 실효 접근속도가 15에서 7 m/s로 떨어지므로 " +
                 "같은 거리를 주면 좌우보다 두 배 가까이 오래 걸린다")]
        public float sternSpawnDistance = 200f;

        [Tooltip("한 파 안에서 방위각을 벌리는 각도 (도)")]
        public float spawnSpread = 15f;

        [Tooltip("0 이상이면 방향 순서를 고정한다. 음수면 전투마다 무작위")]
        public int sectorSeed = -1;

        [Header("붙을 자리")]
        [Tooltip("선체 반폭 + 접근 정지 거리")]
        public float slotLateralOffset = 31f;

        [Tooltip("선체 길이 방향으로 나눠 앉을 위치 (m)")]
        public float[] slotAlong = { 60f, 0f, -60f };

        [Tooltip("보트 중심 높이. 수면 위로 절반만 올라온다")]
        public float slotHeight = 0.75f;

        [Header("선체 충돌")]
        [Tooltip("선체 반길이 (m)")]
        public float hullHalfLength = 130f;

        [Tooltip("선체 반폭 (m)")]
        public float hullHalfWidth = 16f;

        [Tooltip("보트의 외접 반지름. 물리를 쓰지 않으므로 배 로컬 좌표에서 이만큼 부풀려 검사한다")]
        public float boatContactRadius = 4.19f;

        [Tooltip("닿아 있는 동안 보트가 받는 초당 손상. 내구 22이므로 약 2.75초면 무력화된다")]
        public float contactDamageToBoat = 8f;

        [Tooltip("닿아 있는 동안 화물선이 받는 초당 손상. 보트의 약 3/8이라 한 척을 눌러 없애면 " +
                 "8.25가 깎인다. 수리비는 항구에서야 나타나므로 판 안에서도 대가가 보여야 한다")]
        public float contactDamageToShip = 3f;

        [Tooltip("닿는 순간 화물선이 한 번에 받는 충격. 지속 손상만으로는 언제 깎이는지 알 수 없어, " +
                 "접촉이 시작되는 지점을 이 값으로 찍는다. 끊겼다 다시 붙으면 또 들어간다")]
        public float contactImpactToShip = 6f;

        /// <summary>이번 전투에서 접촉이 새로 시작된 횟수. 충격이 들어간 횟수와 같다.</summary>
        public int ImpactCount { get; private set; }

        /// <summary>이번 전투에서 선체에 받혀 무력화된 척수.</summary>
        public int RammedCount { get; private set; }

        [Header("간격 유지")]
        public float minSeparation = 12f;
        public int separationIterations = 4;
        public float separationPadding = 0.1f;

        // 좌현 / 우현 / 선미
        private static readonly float[] SectorBearings = { -90f, 90f, 180f };
        private static readonly string[] SectorNames = { "좌현", "우현", "선미" };

        private readonly int[] sectorOrder = { 0, 1, 2 };

        /// <summary>이번 전투에서 정해진 파별 방향 순서.</summary>
        public IReadOnlyList<int> SectorOrder => sectorOrder;

        public string SectorName(int sector) => SectorNames[Mathf.Clamp(sector, 0, SectorNames.Length - 1)];

        /// <summary>지금까지 내보낸 파의 수.</summary>
        public int WavesSpawned { get; private set; }

        /// <summary>전투 시작 후 흐른 시간 (초).</summary>
        public float ElapsedSinceStart { get; private set; }

        /// <summary>이번 전투에 쓰는 척수. 목록 길이를 넘지 않는다.</summary>
        public int ActiveCount => Mathf.Clamp(boatCount <= 0 ? boats.Count : boatCount, 0, boats.Count);

        public int WaveCount => boatsPerWave <= 0 ? 0 : Mathf.CeilToInt(ActiveCount / (float)boatsPerWave);

        /// <summary>
        /// 조준 대상이 되는 보트. 이탈 중인 보트는 목적을 이뤘거나 물러나는 중이라 제외한다.
        /// 움직임은 계속돼야 하므로 Advance는 이 목록을 쓰지 않는다.
        /// </summary>
        public IEnumerable<PirateBoat> AliveBoats
        {
            get
            {
                int limit = ActiveCount;
                for (int i = 0; i < limit; i++)
                {
                    PirateBoat boat = boats[i];
                    if (boat != null && boat.gameObject.activeSelf && !boat.IsDestroyed && !boat.IsLeaving)
                    {
                        yield return boat;
                    }
                }
            }
        }

        /// <summary>아직 결판이 나지 않은 보트 수. 격파·이탈 완료를 뺀 값이다.</summary>
        public int EngagedCount
        {
            get
            {
                int count = 0;
                int limit = ActiveCount;
                for (int i = 0; i < limit; i++)
                {
                    // 이탈을 시작한 순간 결판난 것으로 본다. 멀어지는 데 걸리는 시간까지
                    // 전투에 넣으면, 이미 화면 밖으로 나간 보트를 기다리느라 늘어진다.
                    PirateBoat boat = boats[i];
                    if (boat != null && !boat.IsDestroyed && !boat.IsLeaving && !boat.HasLeft)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        private void Start()
        {
            Spawn();
        }

        private void Update()
        {
            Advance(Time.deltaTime);
        }

        /// <summary>전투를 처음부터 준비한다. 방향 순서를 정하고 첫 파를 내보낸다.</summary>
        public void Spawn()
        {
            if (ship == null)
            {
                return;
            }

            ShuffleSectors();
            AssignSlots();

            foreach (PirateBoat boat in boats)
            {
                if (boat != null)
                {
                    boat.targetShip = ship;
                    boat.ResetState();
                    boat.gameObject.SetActive(false);
                }
            }

            ElapsedSinceStart = 0f;
            WavesSpawned = 0;
            RammedCount = 0;
            ImpactCount = 0;
            SpawnWave(0);

            Debug.Log($"[해적] 방향 순서 {SectorName(sectorOrder[0])} → {SectorName(sectorOrder[1])} → " +
                      $"{SectorName(sectorOrder[2])} / {WaveCount}파, {waveInterval:F0}초 간격");
        }

        /// <summary>편대 전체를 한 스텝 움직이고, 때가 되면 다음 파를 내보낸다.</summary>
        public void Advance(float deltaTime)
        {
            ElapsedSinceStart += deltaTime;

            while (WavesSpawned < WaveCount && ElapsedSinceStart >= WavesSpawned * waveInterval)
            {
                SpawnWave(WavesSpawned);
            }

            for (int i = 0; i < boats.Count; i++)
            {
                PirateBoat boat = boats[i];
                if (boat != null && boat.gameObject.activeSelf && !boat.IsDestroyed)
                {
                    boat.Advance(deltaTime, boats);
                }
            }

            ResolveOverlaps();
            CheckHullContact(deltaTime);
        }

        /// <summary>
        /// 선체와 닿은 보트를 무력화한다.
        /// 물리를 쓰지 않으므로 배 로컬 좌표에서 선체 상자를 보트 외접 반지름만큼 부풀려 검사한다.
        /// </summary>
        private void CheckHullContact(float deltaTime)
        {
            if (ship == null)
            {
                return;
            }

            for (int i = 0; i < ActiveCount; i++)
            {
                PirateBoat boat = boats[i];
                if (!IsEngaged(boat))
                {
                    continue;
                }

                bool touching = IsInsideHull(boat.transform.position);
                bool wasTouching = boat.IsTouchingHull;
                boat.IsTouchingHull = touching;
                if (!touching)
                {
                    continue;
                }

                // 닿기 시작하는 프레임에만 충격이 들어간다.
                // 눌러 붙이는 것과 툭툭 치는 것이 이 한 번으로 갈린다.
                if (!wasTouching)
                {
                    ImpactCount++;
                    ship.TakeHullDamage(contactImpactToShip);
                    Debug.Log($"[충돌] {boat.name} 충격 -{contactImpactToShip:F0} — " +
                              $"선체 내구도 {ship.HullIntegrity:F0} ({ElapsedSinceStart:F0}초)");
                }

                boat.ApplyContactDamage(contactDamageToBoat * deltaTime);
                ship.TakeHullDamage(contactDamageToShip * deltaTime);

                if (boat.IsDestroyed)
                {
                    RammedCount++;
                    Vector3 local = ship.transform.InverseTransformPoint(boat.transform.position);
                    Debug.Log($"[충돌] {boat.name} 선체에 눌려 무력화 — 배 기준 {local.x:F1}, {local.z:F1} / " +
                              $"선체 내구도 {ship.HullIntegrity:F1} ({ElapsedSinceStart:F0}초)");
                }
            }
        }

        /// <summary>선체 상자 안에 들어왔는지. 보트는 외접 반지름만큼 부풀려 본다.</summary>
        public bool IsInsideHull(Vector3 worldPosition)
        {
            Vector3 local = ship.transform.InverseTransformPoint(worldPosition);
            return Mathf.Abs(local.x) <= hullHalfWidth + boatContactRadius
                   && Mathf.Abs(local.z) <= hullHalfLength + boatContactRadius;
        }

        /// <summary>
        /// 선체 표면까지의 거리 (m). 상자 안이면 0이다.
        /// 슬롯까지의 거리와 다르다 — 슬롯은 배와 함께 돌기 때문에, 배가 반대로 틀어
        /// 선체가 멀어져도 슬롯은 따라와 가까이 남는다. 갈고리는 선체 기준으로 판단해야 한다.
        /// </summary>
        public float DistanceToHull(Vector3 worldPosition)
        {
            Vector3 local = ship.transform.InverseTransformPoint(worldPosition);
            float outX = Mathf.Max(0f, Mathf.Abs(local.x) - hullHalfWidth);
            float outZ = Mathf.Max(0f, Mathf.Abs(local.z) - hullHalfLength);
            return new Vector2(outX, outZ).magnitude;
        }

        /// <summary>지정한 파의 보트를 배 주변에 놓고 활성화한다.</summary>
        public void SpawnWave(int wave)
        {
            if (ship == null || wave >= WaveCount)
            {
                return;
            }

            int sector = sectorOrder[wave % sectorOrder.Length];
            float sectorBearing = SectorBearings[sector];

            Vector3 shipPosition = ship.transform.position;
            float shipHeading = ship.transform.eulerAngles.y;

            for (int index = 0; index < boatsPerWave; index++)
            {
                int boatIndex = wave * boatsPerWave + index;
                if (boatIndex >= ActiveCount || boats[boatIndex] == null)
                {
                    continue;
                }

                PirateBoat boat = boats[boatIndex];

                // 한 파 안에서 좌우로 벌리고, 거리도 최소·최대를 번갈아 쓴다.
                float offsetSign = boatsPerWave <= 1 ? 0f : index * 2f / (boatsPerWave - 1) - 1f;
                float bearing = sectorBearing + offsetSign * spawnSpread;
                float distance = sector == 2
                    ? sternSpawnDistance
                    : Mathf.Lerp(spawnDistanceMin, spawnDistanceMax,
                        boatsPerWave <= 1 ? 0.5f : index / (float)(boatsPerWave - 1));

                float worldAngle = (shipHeading + bearing) * Mathf.Deg2Rad;
                Vector3 offset = new Vector3(Mathf.Sin(worldAngle), 0f, Mathf.Cos(worldAngle)) * distance;

                boat.transform.position = new Vector3(
                    shipPosition.x + offset.x, slotHeight, shipPosition.z + offset.z);
                boat.transform.rotation = Quaternion.LookRotation(
                    (shipPosition - boat.transform.position).normalized, Vector3.up);
                boat.gameObject.SetActive(true);
            }

            WavesSpawned = wave + 1;
            Debug.Log($"[해적] {wave + 1}파 출현 — {SectorName(sector)} 방향, {boatsPerWave}척 " +
                      $"({ElapsedSinceStart:F0}초)");
        }

        /// <summary>파가 오는 방향 순서를 섞는다. 시드를 주면 검증이 같은 결과를 낸다.</summary>
        private void ShuffleSectors()
        {
            for (int i = 0; i < sectorOrder.Length; i++)
            {
                sectorOrder[i] = i;
            }

            var random = sectorSeed >= 0 ? new System.Random(sectorSeed) : new System.Random();
            for (int i = sectorOrder.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (sectorOrder[i], sectorOrder[j]) = (sectorOrder[j], sectorOrder[i]);
            }
        }

        /// <summary>
        /// 붙을 자리를 배분한다. 온 방향 쪽 현측에 붙이되, 선미에서 온 파는 좌우로 나눈다.
        /// 그래야 좌현 3자리·우현 3자리가 정확히 채워진다.
        /// </summary>
        private void AssignSlots()
        {
            int portUsed = 0;
            int starboardUsed = 0;

            for (int wave = 0; wave < WaveCount; wave++)
            {
                int sector = sectorOrder[wave % sectorOrder.Length];

                for (int index = 0; index < boatsPerWave; index++)
                {
                    int boatIndex = wave * boatsPerWave + index;
                    if (boatIndex >= ActiveCount || boats[boatIndex] == null)
                    {
                        continue;
                    }

                    bool port = sector switch
                    {
                        0 => true,                  // 좌현에서 온 파는 좌현에 붙는다
                        1 => false,                 // 우현
                        _ => index % 2 == 0,        // 선미는 좌우로 나눈다
                    };

                    float along = port
                        ? slotAlong[portUsed++ % slotAlong.Length]
                        : slotAlong[starboardUsed++ % slotAlong.Length];

                    boats[boatIndex].slotLocal = new Vector3(
                        port ? -slotLateralOffset : slotLateralOffset, slotHeight, along);
                }
            }
        }

        /// <summary>
        /// 이동이 끝난 뒤 겹친 쌍을 직접 떼어놓는다.
        /// 조향에 분리력을 섞는 것만으로는 최소 간격이 보장되지 않는다 — 목표로 곧장 가려는 힘이
        /// 더 클 때 그대로 파고들기 때문이다. 붙어 있는 보트는 대열이 흐트러지므로 밀지 않는다.
        /// </summary>
        private void ResolveOverlaps()
        {
            float goal = minSeparation + separationPadding;

            for (int pass = 0; pass < separationIterations; pass++)
            {
                for (int i = 0; i < boats.Count; i++)
                {
                    for (int j = i + 1; j < boats.Count; j++)
                    {
                        PirateBoat a = boats[i];
                        PirateBoat b = boats[j];
                        if (!IsEngaged(a) || !IsEngaged(b))
                        {
                            continue;
                        }

                        Vector3 offset = a.transform.position - b.transform.position;
                        float distance = offset.magnitude;
                        if (distance >= goal)
                        {
                            continue;
                        }

                        Vector3 direction = distance < 1e-4f ? Vector3.right : offset / distance;
                        float overlap = goal - distance;

                        bool movableA = !a.IsAlongside;
                        bool movableB = !b.IsAlongside;

                        if (movableA && movableB)
                        {
                            a.transform.position += direction * (overlap * 0.5f);
                            b.transform.position -= direction * (overlap * 0.5f);
                        }
                        else if (movableA)
                        {
                            a.transform.position += direction * overlap;
                        }
                        else if (movableB)
                        {
                            b.transform.position -= direction * overlap;
                        }
                    }
                }
            }
        }

        private static bool IsEngaged(PirateBoat boat)
        {
            return boat != null && boat.gameObject.activeSelf && !boat.IsDestroyed;
        }

        /// <summary>지금 가장 가까운 두 보트 사이의 거리. 최소 간격이 지켜지는지 재는 데 쓴다.</summary>
        public float MinimumPairDistance()
        {
            float minimum = float.PositiveInfinity;
            for (int i = 0; i < boats.Count; i++)
            {
                for (int j = i + 1; j < boats.Count; j++)
                {
                    if (!IsEngaged(boats[i]) || !IsEngaged(boats[j]))
                    {
                        continue;
                    }

                    minimum = Mathf.Min(minimum, Vector3.Distance(
                        boats[i].transform.position, boats[j].transform.position));
                }
            }

            return minimum;
        }
    }
}
