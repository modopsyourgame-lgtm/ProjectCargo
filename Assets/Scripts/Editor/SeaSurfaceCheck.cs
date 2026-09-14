using ProjectCargo.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>
    /// 수면을 잰다. 정점 예산, 실제 파고, 그리고 조명 아래에서 나오는 색.
    ///
    /// 색이 중요하다 — Unlit일 때는 지정한 hex가 화면에 그대로 나왔지만, Lit이 되면
    /// 태양·환경광·반사가 얹혀 다른 색이 된다. "조명 아래에서 #0E2A47로 보이게" 하려면
    /// albedo를 눈대중으로 낮출 게 아니라 렌더된 픽셀을 재서 역산해야 한다.
    /// </summary>
    public static class SeaSurfaceCheck
    {
        /// <summary>로그 이름표. 판정 문구는 <see cref="Verdict.Say"/>가 맺는다.</summary>
        private const string Tag = "수면검증";
        private const int Width = 640;
        private const int Height = 360;
        private const string TargetHex = "#0E2A47";

        [MenuItem("Tools/Voyage/Run Sea Surface Check")]
        public static void Run()
        {
            EditorSceneManager.OpenScene(SeaSceneBuilder.ScenePath, OpenSceneMode.Single);

            var surface = Object.FindFirstObjectByType<SeaSurface>(FindObjectsInactive.Include);
            var timeOfDay = Object.FindFirstObjectByType<TimeOfDay>(FindObjectsInactive.Include);
            var rig = Object.FindFirstObjectByType<CombatCameraRig>(FindObjectsInactive.Include);

            if (surface == null || timeOfDay == null || rig == null)
            {
                Debug.LogError("[수면검증] 컴포넌트를 찾지 못했다.");
                return;
            }

            Renderer r = surface.GetComponent<Renderer>();
            Camera cam = rig.GetComponent<Camera>();
            Debug.Log($"[수면검증] 렌더러 — 활성 {r.enabled} / 오브젝트 활성 {surface.gameObject.activeInHierarchy} / " +
                      $"레이어 {LayerMask.LayerToName(surface.gameObject.layer)}({surface.gameObject.layer}) / " +
                      $"카메라 마스크에 포함 {((cam.cullingMask & (1 << surface.gameObject.layer)) != 0)}");
            surface.Displace(12.3f);
            Bounds b = r.bounds;
            Debug.Log($"[수면검증] 격자 범위 — 중심 ({b.center.x:F0},{b.center.y:F2},{b.center.z:F0}) / " +
                      $"크기 ({b.size.x:F0},{b.size.y:F2},{b.size.z:F0}) / " +
                      $"머티리얼 {(r.sharedMaterial != null ? r.sharedMaterial.name : "없음")}");

            CheckBudget(surface);
            CheckWaves(surface);
            CalibrateColour(timeOfDay, rig.GetComponent<Camera>());
        }

        /// <summary>정점 예산. CPU에서 매 프레임 도는 구조라 정점 수가 곧 비용이다.</summary>
        private static void CheckBudget(SeaSurface surface)
        {
            int count = surface.VertexCount;
            float spacing = surface.span / (surface.verticesPerSide - 1);

            Verdict.Say(Tag,
                $"격자 — {surface.verticesPerSide}×{surface.verticesPerSide} = " +
                $"{count:N0} 정점 / 폭 {surface.span:F0} m / 간격 {spacing:F2} m",
                count <= 10000,
                count <= 10000 ? null : "1만 초과");
        }

        /// <summary>실제로 몇 미터나 출렁이는지. 지정한 파고와 맞아야 한다.</summary>
        private static void CheckWaves(SeaSurface surface)
        {
            float lowest = float.PositiveInfinity;
            float highest = float.NegativeInfinity;

            // 파도는 월드 좌표로 계산되므로 넓은 범위를 훑어야 진짜 최댓값이 나온다.
            for (int i = 0; i < 400; i++)
            {
                for (int j = 0; j < 400; j++)
                {
                    float h = surface.HeightAt(i * 3.1f, j * 3.7f, 12.3f);
                    lowest = Mathf.Min(lowest, h);
                    highest = Mathf.Max(highest, h);
                }
            }

            float peakToTrough = highest - lowest;
            Debug.Log($"[수면검증] 파고 — 골 {lowest:F2} m ~ 마루 {highest:F2} m / " +
                      $"마루-골 {peakToTrough:F2} m / 설정 진폭 {surface.amplitude:F1} m");

            // 시간이 흐르면 같은 자리의 높이가 변해야 한다. 안 변하면 파도가 정지한 것이다.
            float t0 = surface.HeightAt(100f, 100f, 0f);
            float t1 = surface.HeightAt(100f, 100f, 2f);
            Verdict.Say(Tag,
                $"파도가 흐르는가 — (100,100)에서 0초 {t0:F3} m → 2초 {t1:F3} m",
                Mathf.Abs(t0 - t1) > 0.05f);

            // 격자에 실제로 반영되는지. 메시가 평평하면 화면에는 아무것도 안 나온다.
            surface.Displace(12.3f);
            Mesh mesh = surface.GetComponent<MeshFilter>().sharedMesh;
            float meshLow = float.PositiveInfinity;
            float meshHigh = float.NegativeInfinity;
            foreach (Vector3 v in mesh.vertices)
            {
                meshLow = Mathf.Min(meshLow, v.y);
                meshHigh = Mathf.Max(meshHigh, v.y);
            }

            Verdict.Say(Tag,
                $"격자 메시 — 골 {meshLow:F2} m ~ 마루 {meshHigh:F2} m",
                meshHigh - meshLow > 1f,
                meshHigh - meshLow > 1f ? null : "평평하다");
        }

        /// <summary>
        /// 조명 아래에서 목표 색이 나오도록 albedo를 역산한다.
        ///
        /// 확산광은 albedo에 비례하고 반사·안개는 albedo와 무관하게 더해진다. 그래서
        /// 화면색 = a × albedo + b 꼴이다. 검은 물과 흰 물을 각각 한 번씩 렌더하면
        /// a와 b가 나오고, 목표색을 넣어 albedo를 풀 수 있다. 눈대중으로 조절하는 것보다 빠르고 정확하다.
        /// 색 계산은 전부 선형 공간에서 한다 — sRGB 값끼리 비례식을 세우면 틀린다.
        /// </summary>
        private static void CalibrateColour(TimeOfDay timeOfDay, Camera camera)
        {
            ColorUtility.TryParseHtmlString(TargetHex, out Color target);

            // 바닥은 여기까지가 끝이다.
            //
            // 환경광과 환경 반사를 0으로 내려도 화면은 #141414에서 더 내려가지 않는다.
            // 남은 것은 태양이 수면에 직접 만드는 반사다 — 물이 물처럼 보이는 이유라 없앨 게 아니다.
            // 그래서 붉은 채널은 목표(14)에 정확히 닿지 못하고 몇 단계 위에 남는다.
            // 눈으로 가를 수 있는 차이가 아니므로 그 잔차는 안고 간다.
            //
            // 환경광은 자동으로 찾지 않는다. 수면이 아니라 선체의 그늘 쪽을 좌우하는 값이라
            // 수면 색에 맞춰 깎으면 배가 새까매진다.
            Debug.Log($"[수면검증] 환경광 #{ColorUtility.ToHtmlStringRGB(timeOfDay.day.ambientColor)} / " +
                      $"환경 반사 {timeOfDay.day.reflectionIntensity:F2} 로 고정하고 albedo만 푼다");

            Color black = Sample(timeOfDay, camera, Color.black);
            Color white = Sample(timeOfDay, camera, Color.white);

            Debug.Log($"[수면검증] 응답 측정 — albedo 검정일 때 화면 " +
                      $"#{ColorUtility.ToHtmlStringRGB(black)} / " +
                      $"흰색일 때 #{ColorUtility.ToHtmlStringRGB(white)}");

            var solved = new Color(
                Solve(target.linear.r, black.linear.r, white.linear.r),
                Solve(target.linear.g, black.linear.g, white.linear.g),
                Solve(target.linear.b, black.linear.b, white.linear.b));

            Color solvedGamma = solved.gamma;
            string hex = ColorUtility.ToHtmlStringRGB(solvedGamma);

            Debug.Log($"[수면검증] 역산한 albedo — #{hex} " +
                      $"(선형 {solved.r:F4}, {solved.g:F4}, {solved.b:F4})");

            // 역산값을 넣고 실제로 목표에 닿는지 확인한다.
            Color check = Sample(timeOfDay, camera, solvedGamma);
            float error = Mathf.Max(
                Mathf.Abs(check.r - target.r),
                Mathf.Abs(check.g - target.g),
                Mathf.Abs(check.b - target.b)) * 255f;

            // -nographics 에서는 늘 실패다 (RenderTexture 가 안 그려져 화면이 #CDCDCD 로 읽힌다 — 엔진 몫).
            // 2026-09-14 창 있는 배치 다섯 번에서는 5.7 로 같았고(통과), -nographics 둘에서는 191.0 으로 같았다.
            // 이 줄의 수는 기준선(FailedValues)에 넘기지 않는다 — 실행 환경에 따라 통과/어긋남이 갈리는 줄이라
            // 값을 넘기면 기준선 파일이 환경 따라 왕복하고, 그건 세계가 아니라 창의 유무를 재는 것이다 (검토가 잡았다).
            Verdict.Say(Tag,
                $"확인 — albedo #{hex} → 화면 #{ColorUtility.ToHtmlStringRGB(check)} " +
                $"(목표 {TargetHex}) / 최대 오차 {error:F1}/255",
                error < 8f);
            Debug.Log($"[수면검증] ★ SeaAlbedoHex를 \"#{hex}\"로 두면 된다");
        }

        private static float Solve(float target, float atBlack, float atWhite)
        {
            float slope = atWhite - atBlack;
            if (Mathf.Abs(slope) < 1e-6f)
            {
                return 0f;
            }

            return Mathf.Clamp01((target - atBlack) / slope);
        }

        /// <summary>수면 albedo를 바꿔 한 장 렌더하고, 물이 차지한 부분의 평균색을 돌려준다.</summary>
        private static Color Sample(TimeOfDay timeOfDay, Camera camera, Color albedo)
        {
            timeOfDay.day.seaColor = albedo;
            timeOfDay.time = 0f;
            timeOfDay.Apply();

            var texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            camera.targetTexture = texture;
            camera.Render();
            camera.targetTexture = null;

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = texture;
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            image.Apply();
            RenderTexture.active = previous;

            // 배와 HUD를 피해 화면 좌측 중간의 물만 본다.
            Color sum = Color.black;
            int samples = 0;
            for (int x = Width / 12; x < Width / 4; x++)
            {
                for (int y = Height / 3; y < Height * 2 / 3; y++)
                {
                    sum += image.GetPixel(x, y);
                    samples++;
                }
            }

            Object.DestroyImmediate(image);
            Object.DestroyImmediate(texture);

            return sum / samples;
        }
    }
}
