#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEngine;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍 전 미니맵과 폭풍 중 미니맵에 그려지는 것을 대조한다. 차이가 0이어야 한다.
    ///
    /// 미니맵을 켜 두고도 안이 빈 네모였다. 처음에는 "전투 진입이 지도 요소를 끈다"고 봤지만
    /// 오브젝트를 끄는 코드는 어디에도 없었다 — 폭풍 안개(0.006)가 RenderSettings에 걸리는
    /// 전역 설정이라, 2,096 unit 높이에서 내려다보는 지도 카메라까지 통째로 삼킨 것이었다.
    ///
    /// 그래서 두 가지를 함께 잰다. 오브젝트 목록만 보면 "차이 0"이 나오는데도 화면은 비어 있고,
    /// 그림만 보면 무엇이 사라졌는지 알 수 없다.
    ///   1. 지도 카메라가 볼 수 있는 렌더러 목록 — 폭풍 전/후가 같은가
    ///   2. 실제로 그려진 화면 — 배경색 한 장으로 덮이지 않았는가
    ///
    /// 환경변수 VOYAGE_MINIMAP_CHECK=1 일 때만 동작한다.
    /// </summary>
    [PlayModeCheck("VOYAGE_MINIMAP_CHECK")]
    public static class MinimapContentCheck
    {
        /// <summary>이 검사를 켜는 환경변수 이름. 진입점이 같은 이름을 켜야 짝이 맞는다.</summary>
        public const string Flag = "VOYAGE_MINIMAP_CHECK";

        private const int CaptureSize = 256;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Environment.GetEnvironmentVariable(Flag) != "1")
            {
                return;
            }

            var host = new GameObject("MinimapContentCheck");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        /// <summary>한 시점의 미니맵. 무엇이 보였고 실제로 얼마나 그려졌는지.</summary>
        private class Snapshot
        {
            public List<string> Names = new List<string>();
            public float ContentRatio;
            public string DominantColor;
        }

        private class Runner : MonoBehaviour
        {
            private int failures;

            private IEnumerator Start()
            {
                float waited = 0f;
                SeaStageLoader loader = null;
                while (waited < 20f)
                {
                    loader = FindFirstObjectByType<SeaStageLoader>();
                    if (loader != null && loader.IsReady)
                    {
                        break;
                    }

                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                var shortcuts = FindFirstObjectByType<VoyageTestShortcuts>();
                var minimap = FindFirstObjectByType<MinimapView>();
                var session = FindFirstObjectByType<CombatSession>();
                var guard = FindFirstObjectByType<MapFogGuard>();
                SeaStage stage = loader != null ? loader.Stage : null;
                Camera camera = minimap != null && minimap.mapController != null
                    ? minimap.mapController.targetCamera : null;

                if (shortcuts == null || minimap == null || session == null
                    || stage == null || camera == null || guard == null)
                {
                    Debug.LogError($"[미니맵내용] 컴포넌트 누락 — 단축키 {shortcuts != null} / " +
                                   $"미니맵 {minimap != null} / 세션 {session != null} / " +
                                   $"무대 {stage != null} / 카메라 {camera != null} / " +
                                   $"안개가드 {guard != null}");
                    failures++;
                    Finish();
                    yield break;
                }

                // 항해 중 미니맵이 자리를 잡을 때까지 몇 프레임 돌린다.
                for (int i = 0; i < 5; i++)
                {
                    yield return null;
                }

                Snapshot before = Capture(camera);
                Debug.Log($"[미니맵내용] 폭풍 전 — 보이는 것 {before.Names.Count}개 / " +
                          $"그려진 비율 {before.ContentRatio * 100f:F1}% / 바탕 {before.DominantColor}");
                foreach (string name in before.Names)
                {
                    Debug.Log($"[미니맵내용]   폭풍 전: {name}");
                }

                // 폭풍으로 들어간다.
                shortcuts.SkipToNextEncounter();
                waited = 0f;
                while (stage.Mode != SeaMode.Storm && waited < 60f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                if (stage.Mode != SeaMode.Storm)
                {
                    Debug.LogError($"[미니맵내용] 폭풍에 들어가지 못했다 — 무대 {stage.Mode} / " +
                                   $"단계 {session.Phase}");
                    failures++;
                    Finish();
                    yield break;
                }

                for (int i = 0; i < 5; i++)
                {
                    yield return null;
                }

                Snapshot during = Capture(camera);
                Debug.Log($"[미니맵내용] 폭풍 중 — 보이는 것 {during.Names.Count}개 / " +
                          $"그려진 비율 {during.ContentRatio * 100f:F1}% / 바탕 {during.DominantColor} / " +
                          $"지도 안개 {guard.LastMapFogDensity:F5} (전역 {RenderSettings.fogDensity:F5})");
                foreach (string name in during.Names)
                {
                    Debug.Log($"[미니맵내용]   폭풍 중: {name}");
                }

                // 1. 목록 대조 — 차이가 0이어야 한다.
                var missing = before.Names.Except(during.Names).ToList();
                var added = during.Names.Except(before.Names).ToList();
                Report($"목록 차이 — 사라진 것 {missing.Count}개" +
                       (missing.Count > 0 ? $" ({string.Join(", ", missing)})" : string.Empty) +
                       $" / 새로 생긴 것 {added.Count}개" +
                       (added.Count > 0 ? $" ({string.Join(", ", added)})" : string.Empty),
                       missing.Count == 0 && added.Count == 0);

                // 2. 사용자가 짚은 다섯 가지가 실제로 폭풍 중에 보이는지 이름으로 확인한다.
                yield return CheckRequired(during.Names, camera);

                // 3. 화면 대조 — 목록이 같아도 안개 한 장으로 덮이면 빈 네모다.
                //    폭풍 전 대비 절반 아래로 떨어지면 뭔가가 화면을 삼킨 것이다.
                bool drawn = during.ContentRatio > before.ContentRatio * 0.5f;
                Report($"그려진 양 — 폭풍 전 {before.ContentRatio * 100f:F1}% → " +
                       $"폭풍 중 {during.ContentRatio * 100f:F1}%", drawn);

                // 4. 안개가 원인이었다는 것을 같은 화면에서 직접 보인다.
                //    가드를 끄면(= 전역 폭풍 안개를 그대로 먹으면) 화면이 비어야 한다.
                yield return CheckFogWasTheCause(camera, guard, during);

                Finish();
            }

            /// <summary>
            /// 사용자가 폭풍 중에 보여야 한다고 짚은 것들이 실제로 보이는지.
            ///
            /// 기대 수를 상수로 적지 않는다. 전에는 항구 4곳·위험 구역 6개·폭풍 1개로 못 박혀
            /// 있었는데, 5-3에서 항구가 5곳·위험 11개·폭풍 3개로 늘어도 판정은 계속 통과했다.
            /// found >= 기대라서 바닥이 실제의 절반 아래로 내려가 있었던 것이다 —
            /// 위험 구역 다섯 개가 지도에서 사라져도 이 검사는 아무 말도 안 했다.
            ///
            /// 상수를 새 숫자로 바꾸면 5-4에서 구역이 또 바뀔 때 같은 자리가 다시 낡는다.
            /// 그래서 씬에서 끌어온다. 지도가 아니라 세계에서 끌어와야 한다 —
            /// 지도에서 세면 지도를 지도와 견주는 것이라 무엇이 빠져도 늘 맞는다.
            /// </summary>
            private IEnumerator CheckRequired(List<string> names, Camera camera)
            {
                var zone = FindFirstObjectByType<DangerZone>();
                var storm = FindFirstObjectByType<StormZone>();
                var ports = FindObjectsByType<PortMarker>(FindObjectsSortMode.None);
                int ships = FindObjectsByType<ShipController>(FindObjectsSortMode.None).Length;
                int routes = FindObjectsByType<VoyageRoute>(FindObjectsSortMode.None).Length;

                Count("배 마커", names, "Ship", ships);
                Count("항로 지나온 구간", names, "Route/Traveled", routes);
                Count("항로 남은 구간", names, "Route/Remaining", routes);
                // 구역은 씬 전체가 아니라 화각 안에 있는 것만 요구한다.
                // 계약마다 지도 배율이 달라지면 화각 밖 구역이 생기고, 그때 "씬 개수와 같다"는
                // 판정은 세계가 아니라 배율을 재는 판정이 된다.
                CountInView("위험 구역 원판", names, "Danger Zone", camera,
                    zone != null ? zone.circles : null);
                CountInView("폭풍 구역 원판", names, "Storm Zone", camera,
                    storm != null ? storm.circles : null);

                // 항구는 씬 전체가 아니라 **고른 계약의 두 항구**를 본다.
                //
                // 전에는 "화각 안 항구가 전부 보이는가"였는데, 그건 지도가 무엇을 담고 있든
                // 담고 있는 것만 확인하는 판정이다. 지도가 엉뚱한 데를 비추고 있어도 통과한다.
                // 플레이어에게 필요한 것은 "지금 가는 계약의 출발항·도착항과 그 항로가
                // 화면 안에 있는가" 하나다.
                var route = FindFirstObjectByType<VoyageRoute>();
                if (route == null || route.origin == null || route.destination == null)
                {
                    Report("계약의 두 항구가 화각 안에 있다 — 항로를 찾지 못해 확인할 수 없다", false);
                    yield break;
                }

                bool originIn = InView(camera, route.origin.transform.position);
                bool destinationIn = InView(camera, route.destination.transform.position);

                bool originDrawn = Drawn(names, route.origin.portName);
                bool destinationDrawn = Drawn(names, route.destination.portName);

                Debug.Log($"[미니맵내용] 계약 — {route.origin.portName} → {route.destination.portName} / " +
                          $"씬 항구 {ports.Length}곳 / 지도 배율 {camera.orthographicSize:F0}");

                Report($"계약의 두 항구가 화각 안에 있고 그려진다 — " +
                       $"{route.origin.portName} 화각 {originIn}·그려짐 {originDrawn} / " +
                       $"{route.destination.portName} 화각 {destinationIn}·그려짐 {destinationDrawn}",
                       originIn && destinationIn && originDrawn && destinationDrawn);

                // 두 끝만 보면 크게 우회한 구간이 화면 밖으로 나가도 통과한다.
                int outsidePoints = 0;
                IReadOnlyList<Vector3> line = route.Points;
                foreach (Vector3 point in line)
                {
                    if (!InView(camera, point))
                    {
                        outsidePoints++;
                    }
                }

                Report($"항로가 통째로 화각 안에 있다 — 폴리라인 {line.Count}점 중 밖 {outsidePoints}점 " +
                       $"(경유점 {route.waypoints.Count}개)", outsidePoints == 0);

                yield break;
            }

            /// <summary>세계의 한 점이 지도 화각 안인지. 렌더러 경계로 재는 Capture와 다른 계산이다.</summary>
            private static bool InView(Camera camera, Vector3 world)
            {
                Vector3 viewport = camera.WorldToViewportPoint(world);
                return viewport.z > 0f
                       && viewport.x >= 0f && viewport.x <= 1f
                       && viewport.y >= 0f && viewport.y <= 1f;
            }

            private static bool Drawn(List<string> names, string portName) =>
                names.Any(n => n.IndexOf($"Port_{portName}", StringComparison.OrdinalIgnoreCase) >= 0);

            /// <summary>
            /// 화각 안에 있는 구역이 전부 그려지는지.
            ///
            /// 원은 중심이 화각 밖이어도 가장자리가 걸쳐 들어올 수 있다. 그래서 "그려진 수 ==
            /// 화각 안 수"로 못 박지 않고 "화각 안 것은 전부 그려진다"만 판정한다.
            /// 걸쳐 들어온 것은 값으로만 남긴다 — 판정으로 삼으면 맞는 것을 틀렸다고 하게 된다.
            /// </summary>
            private void CountInView(
                string label, List<string> names, string match, Camera camera,
                List<DangerZone.Circle> circles)
            {
                if (circles == null)
                {
                    Report($"폭풍 중 {label} — 구역을 씬에서 찾지 못해 확인할 수 없다", false);
                    return;
                }

                int inView = 0;
                foreach (DangerZone.Circle circle in circles)
                {
                    if (InView(camera, circle.center))
                    {
                        inView++;
                    }
                }

                int found = names.Count(n => n.IndexOf(match, StringComparison.OrdinalIgnoreCase) >= 0);

                Report($"폭풍 중 {label} — 그려진 것 {found}개 / 화각 안 {inView}개 " +
                       $"(씬 {circles.Count}개, 차이 {found - inView}개는 가장자리만 걸친 것이라 판정하지 않는다)",
                       found >= inView);
            }

            /// <summary>
            /// 지도에 보이는 수가 씬의 수와 <b>정확히</b> 맞는지.
            ///
            /// 많아도 실패다. 남는 쪽은 지도가 겹쳐 그렸거나 안 치운 것이고, 그것도 알아야 한다.
            /// 씬에서 셀 수 없으면(구성 누락) 통과가 아니라 실패다 — 못 센 것과 0은 다르다.
            /// </summary>
            private void Count(string label, List<string> names, string match, int expected)
            {
                int found = names.Count(n => n.IndexOf(match, StringComparison.OrdinalIgnoreCase) >= 0);

                Report($"폭풍 중 {label} — {found}개 " +
                       $"(씬 {(expected < 0 ? "못 셈" : expected.ToString())}개)",
                       expected >= 0 && found == expected);
            }

            /// <summary>가드를 껐을 때 화면이 실제로 비는지. 원인 지목을 값으로 남긴다.</summary>
            private IEnumerator CheckFogWasTheCause(Camera camera, MapFogGuard guard, Snapshot guarded)
            {
                guard.enabled = false;
                yield return null;

                Snapshot bare = Capture(camera);
                guard.enabled = true;
                yield return null;

                Debug.Log($"[미니맵내용] 원인 확인 — 가드를 끄면 그려진 비율 " +
                          $"{bare.ContentRatio * 100f:F1}% / 바탕 {bare.DominantColor} " +
                          $"(전역 안개 {RenderSettings.fogDensity:F5})");

                Report($"안개가 원인 — 가드 끔 {bare.ContentRatio * 100f:F1}% vs " +
                       $"가드 켬 {guarded.ContentRatio * 100f:F1}%",
                       bare.ContentRatio < guarded.ContentRatio * 0.5f);
            }

            /// <summary>지금 지도 카메라가 보는 것과 실제로 그리는 것을 한 번에 뜬다.</summary>
            private Snapshot Capture(Camera camera)
            {
                var snapshot = new Snapshot();

                Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera);
                foreach (Renderer renderer in FindObjectsByType<Renderer>(
                             FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (!renderer.gameObject.activeInHierarchy || !renderer.enabled)
                    {
                        continue;
                    }

                    if ((camera.cullingMask & (1 << renderer.gameObject.layer)) == 0)
                    {
                        continue;
                    }

                    // 메시가 비어 있으면 그려질 것이 없다 — 항로는 매 프레임 다시 굽는다.
                    if (renderer.bounds.size.sqrMagnitude <= 0f)
                    {
                        continue;
                    }

                    if (!GeometryUtility.TestPlanesAABB(planes, renderer.bounds))
                    {
                        continue;
                    }

                    snapshot.Names.Add(Path(renderer.transform));
                }

                snapshot.Names.Sort();
                Measure(camera, snapshot);
                return snapshot;
            }

            /// <summary>카메라를 텍스처에 한 번 그려, 화면이 한 색으로 덮였는지 잰다.</summary>
            private void Measure(Camera camera, Snapshot snapshot)
            {
                RenderTexture texture = RenderTexture.GetTemporary(
                    CaptureSize, CaptureSize, 24, RenderTextureFormat.ARGB32);

                Rect savedRect = camera.rect;
                RenderTexture savedTarget = camera.targetTexture;
                bool savedEnabled = camera.enabled;

                camera.rect = new Rect(0f, 0f, 1f, 1f);
                camera.targetTexture = texture;
                camera.enabled = true;
                camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = texture;

                var readback = new Texture2D(CaptureSize, CaptureSize, TextureFormat.RGB24, false);
                readback.ReadPixels(new Rect(0f, 0f, CaptureSize, CaptureSize), 0, 0);
                readback.Apply();

                RenderTexture.active = previous;
                camera.targetTexture = savedTarget;
                camera.rect = savedRect;
                camera.enabled = savedEnabled;
                RenderTexture.ReleaseTemporary(texture);

                // 가장 많이 쓰인 색을 바탕으로 보고, 거기서 벗어난 픽셀을 "그려진 것"으로 센다.
                // 안개가 삼키면 화면 전체가 한 색이 되어 이 비율이 0에 붙는다.
                Color32[] pixels = readback.GetPixels32();
                var histogram = new Dictionary<int, int>();
                foreach (Color32 pixel in pixels)
                {
                    int key = Quantise(pixel);
                    histogram.TryGetValue(key, out int count);
                    histogram[key] = count + 1;
                }

                int dominantKey = 0;
                int dominantCount = 0;
                foreach (var pair in histogram)
                {
                    if (pair.Value > dominantCount)
                    {
                        dominantCount = pair.Value;
                        dominantKey = pair.Key;
                    }
                }

                snapshot.ContentRatio = 1f - dominantCount / (float)pixels.Length;
                snapshot.DominantColor =
                    $"#{(dominantKey >> 16) * 8:X2}{((dominantKey >> 8) & 31) * 8:X2}{(dominantKey & 31) * 8:X2}";

                Destroy(readback);
            }

            private static int Quantise(Color32 pixel) =>
                ((pixel.r >> 3) << 16) | ((pixel.g >> 3) << 8) | (pixel.b >> 3);

            private static string Path(Transform transform)
            {
                string name = transform.name;
                Transform parent = transform.parent;
                return parent != null ? $"{parent.name}/{name}" : name;
            }

            private void Report(string message, bool passed)
            {
                if (!passed)
                {
                    failures++;
                }

                Debug.Log($"[미니맵내용] {message} / {(passed ? "통과" : "실패")}");
            }

            private void Finish()
            {
                Debug.Log($"[미니맵내용] 끝 — 실패 {failures}건");
                PlayCheckExit.Finish("미니맵내용", Flag, failures);
            }
        }
    }
}
#endif
