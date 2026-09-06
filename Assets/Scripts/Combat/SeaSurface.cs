using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 배 주위의 물을 출렁이게 한다.
    ///
    /// 격자는 배를 따라다니지만 파도는 월드 좌표에서 계산한다 —
    /// 배 기준으로 계산하면 파도가 배와 함께 미끄러져서 배가 멈춰 있는 것처럼 보인다.
    /// 물을 가르고 나아가는 느낌은 "지나가는 파도"에서 나온다.
    ///
    /// 조밀한 격자는 배 주위에만 둔다. 멀리 있는 물은 어차피 화면에서 몇 픽셀이라
    /// 정점을 더 써도 보이지 않고, 정점 계산이 CPU에서 도는 구조라 정점 수가 곧 비용이다.
    /// 격자 밖은 평평한 바다 평면이 받치고, 그 경계는 거리 안개가 덮는다.
    /// </summary>
    [ExecuteAlways]
    public class SeaSurface : MonoBehaviour
    {
        [Tooltip("따라다닐 배")]
        public Transform target;

        [Header("격자")]
        [Tooltip("한 변 길이 (m)")]
        public float span = 594f;

        [Tooltip("한 변의 정점 수. 제곱이 곧 정점 총량이다")]
        public int verticesPerSide = 100;

        [Header("파도")]
        [Tooltip("마루에서 골까지의 절반 (m). 셋을 합친 값이 실제 진폭이다")]
        public float amplitude = 1.5f;

        [Tooltip("가장 큰 파도의 파장 (m)")]
        public float wavelength = 60f;

        /// <summary>
        /// 파도가 흘러가는 속도 (m/초).
        ///
        /// ── [3-8] 무대에 움직임의 단서가 이것뿐이다 ────────────────
        ///
        /// 3인칭 무대에 있는 것을 전수로 세고, 각각이 <b>배가 나아간다</b>는 것을
        /// 보여주는지 물었다 (2026-09-07):
        /// <code>
        ///  Sea (8,000 m 평면)      배 밑을 따라다닌다. 단색·무늬 없음   →  단서 아님
        ///  SeaSurface (594 m 격자)  배를 따라오되 파형은 월드 고정      →  <b>단서. 초당 7 m</b>
        ///  Coastline               지도에서 온 유일한 물체             →  단서. 초당 최대 1,000 m
        ///  CargoShip·ContainerStacks 배에 붙어 있다                    →  단서 아님
        ///  Sun                     고정                              →  단서 아님
        ///  CombatCamera            배를 따라다닌다                    →  단서 아님
        ///  PirateSquad·SecurityTeam·BoardingSystem·Ring·Tracer  전투 때만  →  항해 중엔 없음
        ///  CombatHud               숫자                              →  글자지 움직임이 아님
        /// </code>
        ///
        /// <b>항해 중 무대에서 움직이는 것은 파도와 해안선 둘뿐이고, 둘의 속도가 자릿수로 다르다.</b>
        /// 파도는 월드 기준 초당 7 m 라, 배(최대 8 m/초)에서 보면 뱃머리 방향에 따라
        /// 초당 1~15 m 로 흐른다. 해안선은 최대 초당 1,000 m다 — 67~1,000배.
        /// (화면 전체로 넓히면 미니맵의 배 아이콘도 움직이지만, 그건 무대 밖이다.) 그래서 해안이 지나갈 때
        /// "배가 빠르다"가 아니라 "육지가 움직인다"로 읽힌다 — 나머지가 전부 멈춰 있으니까.
        ///
        /// 게다가 이 격자는 594 m 뿐이라 8,000 m 평면의 <b>0.6%</b>만 덮는다.
        /// 그 밖은 단색이라 아무 단서가 없다.
        ///
        /// 해안선을 더 고쳐서 될 일이 아니다. 3-8에서 항적·물결·부유물처럼
        /// <b>배 속도에 물린</b> 단서를 넣을 자리다. 두 속도 이야기는
        /// <see cref="ProjectCargo.Voyage.MapToStage.MotionScale"/> 주석(5-8)에 있다.
        /// </summary>
        [Tooltip("파도가 흘러가는 속도 (m/초)")]
        public float speed = 7f;

        [Tooltip("주 파도의 진행 방향 (도). 0이 +Z다")]
        public float direction = 20f;

        /// <summary>지금 격자의 정점 수. 검증이 읽는다.</summary>
        public int VertexCount => verticesPerSide * verticesPerSide;

        private Mesh mesh;
        private Vector3[] baseVertices;
        private Vector3[] displaced;

        private void OnEnable()
        {
            Build();
        }

        private void LateUpdate()
        {
            Follow();
            Displace(Application.isPlaying ? Time.time : 0f);
        }

        /// <summary>격자를 새로 만든다. 정점 좌표는 로컬이고 원점이 격자 중앙이다.</summary>
        public void Build()
        {
            int side = Mathf.Max(2, verticesPerSide);
            baseVertices = new Vector3[side * side];
            displaced = new Vector3[side * side];

            var triangles = new int[(side - 1) * (side - 1) * 6];
            float step = span / (side - 1);
            float half = span * 0.5f;

            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    baseVertices[z * side + x] = new Vector3(x * step - half, 0f, z * step - half);
                }
            }

            int t = 0;
            for (int z = 0; z < side - 1; z++)
            {
                for (int x = 0; x < side - 1; x++)
                {
                    int i = z * side + x;
                    triangles[t++] = i;
                    triangles[t++] = i + side;
                    triangles[t++] = i + side + 1;
                    triangles[t++] = i;
                    triangles[t++] = i + side + 1;
                    triangles[t++] = i + 1;
                }
            }

            mesh = new Mesh { name = "SeaSurface" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = baseVertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var filter = GetComponent<MeshFilter>();
            if (filter != null)
            {
                filter.sharedMesh = mesh;
            }
        }

        private void Follow()
        {
            if (target == null)
            {
                return;
            }

            // 격자 간격의 배수로만 옮긴다. 그래야 파도 마루가 화면에서 떨지 않는다 —
            // 격자를 연속으로 끌면 정점이 파형 위를 미끄러지며 깜빡인다.
            float step = span / Mathf.Max(2, verticesPerSide - 1);
            float x = Mathf.Round(target.position.x / step) * step;
            float z = Mathf.Round(target.position.z / step) * step;
            transform.position = new Vector3(x, transform.position.y, z);
        }

        /// <summary>파도를 한 시각으로 세운다. 재생 없이 화면을 뽑을 때도 쓴다.</summary>
        public void Displace(float time)
        {
            if (mesh == null || baseVertices == null)
            {
                Build();
            }

            Vector3 origin = transform.position;
            for (int i = 0; i < baseVertices.Length; i++)
            {
                Vector3 local = baseVertices[i];
                displaced[i] = new Vector3(
                    local.x,
                    HeightAt(origin.x + local.x, origin.z + local.z, time),
                    local.z);
            }

            mesh.vertices = displaced;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        /// <summary>
        /// 월드 한 점의 수면 높이. 파장과 방향이 다른 세 파도를 겹친다.
        ///
        /// 하나만 쓰면 규칙적인 골판지가 되고, 방향이 같으면 겹쳐도 그대로 골판지다.
        /// 파장을 서로 나누어떨어지지 않게 두어야 같은 무늬가 반복되지 않는다.
        /// </summary>
        public float HeightAt(float worldX, float worldZ, float time)
        {
            float total = 0f;
            total += Wave(worldX, worldZ, time, wavelength, direction, 0.60f);
            total += Wave(worldX, worldZ, time, wavelength * 0.52f, direction + 37f, 0.27f);
            total += Wave(worldX, worldZ, time, wavelength * 0.23f, direction - 58f, 0.13f);
            return total * amplitude;
        }

        private float Wave(
            float worldX, float worldZ, float time, float length, float angle, float weight)
        {
            float radians = angle * Mathf.Deg2Rad;
            float dx = Mathf.Sin(radians);
            float dz = Mathf.Cos(radians);
            float k = 2f * Mathf.PI / Mathf.Max(1f, length);
            return Mathf.Sin((worldX * dx + worldZ * dz) * k + time * speed * k) * weight;
        }
    }
}
