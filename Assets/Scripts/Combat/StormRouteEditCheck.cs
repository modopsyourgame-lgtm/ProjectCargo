#if UNITY_EDITOR
using System;
using System.Collections;
using ProjectCargo.Voyage;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 폭풍 안에서 지도를 열고 탈출 경로를 그리는 것이 실제로 되는지 확인한다.
    ///
    /// 폭풍의 그림은 "앞이 안 보인다 → 지도를 본다 → 탈출 경로를 그린다 → 빠져나온다"이다.
    /// 마지막 두 칸이 비어 있었다. 편집이 전투와 같이 막혀 있었고, 손상 총량이 진입 순간에
    /// 못 박혀 있어 지도에서 무엇을 그리든 결과가 같았다.
    ///
    /// 조작이 필요한 기능이라 배치 검증으로는 증명이 안 된다. 그래서 여기서는 가상 마우스를
    /// 붙여 실제로 누르고 끌고 뗀다 — 메서드를 직접 부르면 "눌러도 아무 일이 없다"를 놓친다.
    ///
    /// 환경변수 VOYAGE_STORMEDIT_CHECK=1 일 때만 동작한다.
    /// </summary>
    [PlayModeCheck("VOYAGE_STORMEDIT_CHECK", windowOnly: true)]
    public static class StormRouteEditCheck
    {
        /// <summary>이 검사를 켜는 환경변수 이름. 진입점이 같은 이름을 켜야 짝이 맞는다.</summary>
        public const string Flag = "VOYAGE_STORMEDIT_CHECK";

        /// <summary>
        /// 이 검사가 닿는 파일들. 하나라도 바뀌면 창에서 다시 돌려야 한다.
        ///
        /// 배치에서는 건너뛰므로, 이 목록과 도장이 "언제 재 봤는지"를 대신 답한다.
        /// 목록이 좁으면 바뀌었는데도 도장이 멀쩡해 보이고, 넓으면 상관없는 수정마다
        /// 창을 켜게 된다. 판정이 실제로 무는 것들만 든다 — 폭풍 중 지도를 가상 클릭으로 펼치고 경유점을 찍는다.
        /// </summary>
        public static readonly string[] WatchedFiles =
        {
            "Assets/Scripts/Combat/StormRouteEditCheck.cs",
            "Assets/Scripts/Combat/StormTrigger.cs",
            "Assets/Scripts/MinimapView.cs",
            "Assets/Scripts/RouteEditor.cs",
            "Assets/Scripts/StormZone.cs",
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Environment.GetEnvironmentVariable(Flag) != "1")
            {
                return;
            }

            var host = new GameObject("StormRouteEditCheck");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>();
        }

        private class Runner : MonoBehaviour
        {
            private int failures;
            private int verdicts;
            private Mouse mouse;

            private VoyageTestShortcuts shortcuts;
            private MinimapView minimap;
            private RouteEditor editor;
            private VoyageRoute route;
            private ShipController ship;
            private StormTrigger trigger;
            private CombatSession session;
            private SeaStage stage;
            private ContractLedger ledger;
            private DangerZone dangerZone;
            private Camera mapCamera;

            private IEnumerator Start()
            {
                // 배치에서는 가상 클릭이 지도에 닿지 않는다. 돌리면 거짓 실패만 쌓인다 —
                // 실제로 여기서 실패 7건이 났는데, 창에서 같은 코드가 실패 0건이었다.
                if (Application.isBatchMode)
                {
                    PlayCheckExit.Skip("폭풍편집", Flag,
                        "배치에서는 Input System이 재생용 이벤트를 처리하지 않는다 — " +
                        "창 있는 에디터에서 Tools/Voyage/Run Storm Route Edit Check (Play)로 돌릴 것");
                    yield break;
                }

                yield return RunAll();
            }

            private IEnumerator RunAll()
            {
                yield return WaitForStage();
                if (stage == null)
                {
                    Finish();
                    yield break;
                }

                yield return EnterStorm();
                if (stage.Mode != SeaMode.Storm)
                {
                    Fail($"폭풍에 들어가지 못했다 — 무대 {stage.Mode} / 단계 {session.Phase}");
                    Finish();
                    yield break;
                }

                float entryInsideKm = trigger.RemainingInsideKm();
                float entryTotal = stage.storm.totalDamage;
                float entryCrossing = stage.storm.crossingDistance;
                Debug.Log($"[폭풍편집] 진입 시점 — 구역 안 {entryInsideKm:F0} km / " +
                          $"통과 거리 {entryCrossing:F0} m / 손상 총량 {entryTotal:F2}");

                // 미니맵만 떠 있는 동안에는 편집이 열리면 안 된다.
                Report($"미니맵만 떠 있을 때 편집 — CanEdit {editor.CanEdit} (기대 False)", !editor.CanEdit);

                yield return CrossPartly();

                yield return OpenMap();
                Report($"폭풍 중 전체 지도에서 편집 — CanEdit {editor.CanEdit} / " +
                       $"전체 화면 {minimap.IsFullScreen} / 단계 {session.Phase} / 폭풍 {session.IsStorm}",
                       editor.CanEdit);

                yield return AddOne();
                yield return DragToEscape(entryInsideKm, entryTotal);
                yield return DeleteOne();
                yield return MarkersOnMinimap();
                yield return RunToExit(entryTotal);

                Finish();
            }

            private IEnumerator WaitForStage()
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

                shortcuts = FindFirstObjectByType<VoyageTestShortcuts>();
                minimap = FindFirstObjectByType<MinimapView>();
                editor = FindFirstObjectByType<RouteEditor>();
                route = FindFirstObjectByType<VoyageRoute>();
                ship = FindFirstObjectByType<ShipController>();
                trigger = FindFirstObjectByType<StormTrigger>();
                session = FindFirstObjectByType<CombatSession>();
                ledger = FindFirstObjectByType<ContractLedger>();
                dangerZone = FindFirstObjectByType<DangerZone>();
                stage = loader != null ? loader.Stage : null;
                mapCamera = minimap != null && minimap.mapController != null
                    ? minimap.mapController.targetCamera : null;

                if (shortcuts == null || minimap == null || editor == null || route == null
                    || ship == null || trigger == null || session == null || stage == null
                    || ledger == null || dangerZone == null || mapCamera == null)
                {
                    Fail($"컴포넌트 누락 — 단축키 {shortcuts != null} / 미니맵 {minimap != null} / " +
                         $"편집기 {editor != null} / 항로 {route != null} / 배 {ship != null} / " +
                         $"폭풍발동 {trigger != null} / 세션 {session != null} / " +
                         $"무대 {stage != null} / 수지 {ledger != null} / " +
                         $"위험구역 {dangerZone != null} / 지도카메라 {mapCamera != null}");
                    stage = null;
                    yield break;
                }

                // 실제 클릭 경로를 타려면 마우스가 있어야 한다. 배치 재생에는 없다.
                mouse = InputSystem.AddDevice<Mouse>();
                yield return null;
            }

            private IEnumerator EnterStorm()
            {
                shortcuts.SkipToNextEncounter();

                float waited = 0f;
                while (stage.Mode != SeaMode.Storm && waited < 60f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                for (int i = 0; i < 5; i++)
                {
                    yield return null;
                }
            }

            /// <summary>
            /// 먼저 얼마쯤 건너 둔다.
            ///
            /// "이미 치른 몫은 되돌아오지 않는다"를 확인하려면 치른 것이 있어야 한다.
            /// 진입하자마자 그리는 경우만 재면 그 규칙이 통째로 검증되지 않고 넘어간다.
            /// </summary>
            private IEnumerator CrossPartly()
            {
                float scale = Time.timeScale;
                Time.timeScale = 30f;

                float waited = 0f;
                while (stage.storm.Progress < 0.4f && waited < 20f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Time.timeScale = scale;

                Debug.Log($"[폭풍편집] 먼저 건넌 몫 — 통과 {stage.storm.Progress * 100f:F0}% / " +
                          $"손상 {stage.storm.Damage:F2} / 선체 {stage.helm.HullIntegrity:F1}");
            }

            private IEnumerator OpenMap()
            {
                // 미니맵을 눌러 편다. 폭풍 중에도 이 클릭이 살아 있어야 한다.
                Rect pixels = minimap.MinimapPixelRect;
                Vector2 center = new Vector2(pixels.x + pixels.width * 0.5f,
                                             pixels.y + pixels.height * 0.5f);

                yield return Press(center);
                yield return Release(center);

                for (int i = 0; i < 3; i++)
                {
                    yield return null;
                }

                Report($"폭풍 중 미니맵 클릭으로 전체 지도 — 펼침 {minimap.IsExpanded}", minimap.IsExpanded);
            }

            /// <summary>빈 자리를 눌러 경유점을 찍는다.</summary>
            private IEnumerator AddOne()
            {
                int before = route.waypoints.Count;

                // 배 앞쪽 아무 자리. 정확한 위치는 다음 단계에서 끌어 옮긴다.
                Vector3 target = ship.transform.position
                                 + (route.EndPoint - ship.transform.position).normalized * 200f;
                Vector2 screen = ToScreen(target);

                yield return Press(screen);
                yield return Release(screen);

                int after = route.waypoints.Count;
                Report($"폭풍 중 경유점 찍기 — {before} → {after}개", after == before + 1);

                string readout = editor.BuildReadout();
                Debug.Log($"[폭풍편집] 지도 문구 — {readout}");
                Report("지도 문구에 폭풍 손상이 있다", readout.Contains("폭풍 손상"));

                // 항목이 하나 늘었다. 한 줄로 들어가는지는 재 보면 알 수 있는 값이다.
                //
                // 캔버스가 ConstantPixelSize(배율 1)라 글자 크기가 해상도와 무관하다.
                // 그러니 배치 창(640 px)이 아니라 지원 해상도 중 가장 좁은 쪽에 대고 재야 한다.
                if (editor.readoutText != null)
                {
                    const float narrowest = 1024f;
                    float width = editor.readoutText.GetPreferredValues(readout).x;
                    Report($"지도 문구 한 줄 폭 — {width:F0} px / 가장 좁은 화면 {narrowest:F0} px",
                           width <= narrowest);
                }
            }

            /// <summary>찍은 점을 구역 밖으로 끌어 옮긴다. 손상이 줄어야 한다.</summary>
            private IEnumerator DragToEscape(float entryInsideKm, float entryTotal)
            {
                if (route.waypoints.Count == 0)
                {
                    Report("끌어 옮길 경유점이 없다", false);
                    yield break;
                }

                Vector3 escape = FindEscapePoint();
                Vector3 before = route.waypoints[0];

                Vector2 from = ToScreen(before);
                Vector2 to = ToScreen(escape);

                yield return Press(from);
                yield return Move(Vector2.Lerp(from, to, 0.5f));
                yield return Move(to);
                yield return Release(to);
                yield return null;

                Vector3 after = route.waypoints[0];
                float moved = Vector3.Distance(
                    new Vector3(before.x, 0f, before.z), new Vector3(after.x, 0f, after.z));
                Report($"폭풍 중 경유점 옮기기 — {moved:F0} unit 이동", moved > 1f);

                // 다시 잰 값이 반영될 프레임을 준다.
                for (int i = 0; i < 3; i++)
                {
                    yield return null;
                }

                float insideKm = trigger.RemainingInsideKm();

                // 살아 있는 값은 남은 몫이다. 진입 때 정한 totalDamage/crossingDistance는
                // 그 자리에 그대로 남아 있어, 그걸 읽으면 아무것도 확인되지 않는다.
                float remainingDamage = stage.storm.RemainingDamage;
                float remainingCrossing = stage.storm.RemainingCrossing;
                float willTake = stage.storm.ProjectedDamage;

                Debug.Log($"[폭풍편집] 탈출 경로 — 구역 안 {entryInsideKm:F0} → {insideKm:F0} km / " +
                          $"남은 거리 {remainingCrossing:F0} m / 남은 손상 {remainingDamage:F2} / " +
                          $"이미 입은 손상 {stage.storm.Damage:F2} / " +
                          $"이번 폭풍 총액 {entryTotal:F2} → {willTake:F2}");

                Report($"탈출 경로가 구역 통과를 줄였다 — {entryInsideKm:F0} → {insideKm:F0} km",
                       insideKm < entryInsideKm - 1f);
                Report($"이번 폭풍에서 입을 손상이 줄었다 — {entryTotal:F2} → {willTake:F2}",
                       willTake < entryTotal - 0.01f);

                // 늦게 그릴수록 덜 줄어든다. 이미 건넌 몫과 이미 입은 손상은 환불되지 않는다.
                Report($"이미 입은 손상은 되돌아오지 않는다 — 이미 {stage.storm.Damage:F2}",
                       stage.storm.Damage > 0.1f);

                // 그렸다고 폭풍이 끝나면 안 된다. 구역 밖으로 실제로 나가야 끝난다.
                Report($"그렸지만 아직 나가는 중 — 폭풍 진행 {stage.storm.IsRunning} / " +
                       $"남은 거리 {stage.storm.RemainingCrossing:F0} m / " +
                       $"무대 모드 {stage.Mode} / 날씨 {stage.weather.IsActive} / " +
                       $"속도 상한 {stage.helm.SpeedCap:0.##}",
                       stage.storm.IsRunning && stage.storm.RemainingCrossing > 1f
                       && stage.Mode == SeaMode.Storm && stage.weather.IsActive
                       && stage.helm.SpeedCap < 0.99f);
            }

            /// <summary>
            /// 하나 더 찍었다가 눌렀다 떼서 지운다.
            ///
            /// 찍는 자리는 폭풍 구역에서 먼 쪽으로 잡는다. 한 번은 배 앞쪽에 찍었다가
            /// 그 점이 항로를 폭풍 안으로 되돌려, 지우기가 실패한 김에 손상이 10.0에서 12.74로
            /// 늘어 버렸다 — 삭제를 시험하려다 폭풍 결과를 망친 것이다.
            /// 지운 뒤에는 경유점 수가 시험 전으로 돌아와 있어야 한다.
            /// </summary>
            private IEnumerator DeleteOne()
            {
                int before = route.waypoints.Count;

                // 도착지 쪽으로 크게 벗어난 자리. 폭풍 구역과 멀어 항로를 되돌리지 않는다.
                Vector3 axis = (route.EndPoint - ship.transform.position).normalized;
                Vector3 side = new Vector3(-axis.z, 0f, axis.x);
                Vector3 spot = route.EndPoint - axis * 300f + side * 600f;
                Vector2 screen = ToScreen(spot);

                yield return Press(screen);
                yield return Release(screen);

                int added = route.waypoints.Count;
                if (added != before + 1)
                {
                    Report($"지우기 시험용 경유점을 찍지 못했다 — {before} → {added}개", false);
                    yield break;
                }

                int index = NearestWaypoint(spot);
                if (index < 0)
                {
                    Report("지울 경유점을 찾지 못했다", false);
                    yield break;
                }

                // 편집기가 그 자리에서 실제로 점을 집는지 먼저 본다.
                // 이걸 확인하지 않으면 "안 지워졌다"가 클릭이 빗나간 것인지
                // 지우기가 고장 난 것인지 구분되지 않는다.
                Vector2 markerScreen = ToScreen(route.waypoints[index]);
                int hit = editor.FindWaypointAt(markerScreen);
                Report($"경유점을 집는다 — 자리 ({markerScreen.x:F0},{markerScreen.y:F0}) / " +
                       $"집힌 index {hit} (기대 {index})", hit == index);

                yield return Press(markerScreen);
                yield return Release(markerScreen);

                int afterDelete = route.waypoints.Count;
                Report($"폭풍 중 경유점 지우기 — {added} → {afterDelete}개", afterDelete == before);
            }

            /// <summary>지도를 접고 미니맵에 원판이 남아 있는지 본다.</summary>
            private IEnumerator MarkersOnMinimap()
            {
                minimap.Collapse(instant: true);

                // 접는 데는 페이드가 걸린다. 몇 프레임만 기다리면 ViewDirector.Mode가 아직 Map이라
                // 전체 화면 상태에서 재게 된다 — 그러면 "미니맵에서 얼마나 보이나"를 잰 게 아니다.
                float waited = 0f;
                while (minimap.IsFullScreen && waited < 5f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                if (minimap.IsFullScreen)
                {
                    Report($"지도가 접히지 않아 미니맵을 재지 못했다 ({waited:F1}초)", false);
                    yield break;
                }

                yield return null;

                int shown = 0;
                foreach (Transform marker in editor.markers)
                {
                    if (marker != null && marker.gameObject.activeSelf)
                    {
                        shown++;
                    }
                }

                bool inFrustum = false;
                if (route.waypoints.Count > 0)
                {
                    Vector3 viewport = mapCamera.WorldToViewportPoint(route.waypoints[0]);
                    inFrustum = viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f
                                && viewport.y >= 0f && viewport.y <= 1f;
                }

                Debug.Log($"[폭풍편집] 미니맵 — 전체 화면 {minimap.IsFullScreen} / " +
                          $"지도 그려짐 {minimap.IsMapOnScreen} / 편집 가능 {editor.CanEdit}");

                Report($"미니맵에 경유점 원판 — 켜진 것 {shown}개 (경유점 {route.waypoints.Count}개) / " +
                       $"미니맵 안 {inFrustum}",
                       shown == route.waypoints.Count && route.waypoints.Count > 0 && inFrustum);

                // 화면 최소 크기가 실제로 걸리는지. 배율이 아니라 픽셀로 확인해야 뜻이 있다.
                float unitsPerPixel = mapCamera.orthographicSize * 2f / mapCamera.pixelHeight;
                float pixels = editor.markerMeshDiameter * editor.MarkerScale() / unitsPerPixel;
                float bare = editor.markerMeshDiameter / unitsPerPixel;
                Report($"미니맵 원판 지름 — 보정 없이 {bare:F1} px → {pixels:F1} px " +
                       $"(최소 {editor.markerMinPixels:F0} px / 배율 {editor.MarkerScale():F1}배)",
                       pixels >= editor.markerMinPixels - 0.5f);
            }

            /// <summary>폭풍을 끝까지 돌려, 실제로 덜 맞고 나오는지 본다.</summary>
            private IEnumerator RunToExit(float entryTotal)
            {
                float scale = Time.timeScale;
                Time.timeScale = 30f;

                float waited = 0f;
                while (!stage.storm.IsFinished && waited < 30f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Time.timeScale = scale;

                float damage = stage.storm.Damage;
                Debug.Log($"[폭풍편집] 통과 — 끝남 {stage.storm.IsFinished} / " +
                          $"입은 손상 {damage:F2} / 그냥 지났을 때 {entryTotal:F2} / " +
                          $"선체 {stage.helm.HullIntegrity:F1}");

                Report($"폭풍 통과 완료 — {waited:F0}초 (30배속)", stage.storm.IsFinished);
                Report($"덜 맞고 나왔다 — {damage:F2} < {entryTotal:F2}", damage < entryTotal - 0.01f);
            }

            /// <summary>
            /// 폭풍 한가운데에서 빠져나갈 자리를 찾고, 그게 얼마짜리 선택인지 함께 잰다.
            ///
            /// 손상만 줄이는 자리를 고르면 "손상 0, 연료 폭탄"이 나온다 — 그건 플레이어가 할 선택이 아니다.
            /// 균형을 재는 값은 언제나 낼 수 있는 최저 비용이므로 여기서도 총비용으로 고른다.
            /// 그냥 지날 때의 비용도 같은 자에서 재서 나란히 남긴다.
            /// </summary>
            private Vector3 FindEscapePoint()
            {
                var saved = new System.Collections.Generic.List<Vector3>(route.waypoints);

                float perKm = ledger.fuelPerKm + ledger.crewPerKm;
                float repair = ledger.repairPerHullDamage;

                // 기준 — 지금 자리에서 항로를 건드리지 않고 그냥 지날 때.
                route.waypoints.Clear();
                route.Invalidate();
                float baseDistance = route.Distance;
                float baseInside = trigger.RemainingInsideKm();
                float baseDamage = StormDamage.ForInsideKm(baseInside, trigger.damagePerInsideKm);
                float baseCost = baseDamage * repair;
                int baseEvents = dangerZone != null ? dangerZone.ExpectedEvents : 0;

                Vector3 best = saved.Count > 0 ? saved[0] : route.EndPoint;
                float bestCost = float.PositiveInfinity;
                float bestInside = 0f;
                float bestExtraKm = 0f;
                int bestEvents = baseEvents;

                DangerZone.Circle circle = trigger.stormZone.circles[0];
                route.waypoints.Add(Vector3.zero);

                for (int i = 0; i < 36; i++)
                {
                    float angle = i / 36f * Mathf.PI * 2f;
                    for (float scale = 1.1f; scale <= 2.4f; scale += 0.1f)
                    {
                        route.waypoints[0] = circle.center + new Vector3(
                            Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (circle.radius * scale);
                        route.Invalidate();

                        float inside = trigger.RemainingInsideKm();
                        float extraKm = route.Distance - baseDistance;
                        float cost = StormDamage.ForInsideKm(inside, trigger.damagePerInsideKm) * repair
                                     + extraKm * perKm;

                        if (cost < bestCost)
                        {
                            bestCost = cost;
                            bestInside = inside;
                            bestExtraKm = extraKm;
                            best = route.waypoints[0];
                            bestEvents = dangerZone != null ? dangerZone.ExpectedEvents : 0;
                        }
                    }
                }

                Debug.Log($"[폭풍편집] 중도 탈출의 값 — 그냥 통과 {ContractLedger.FormatAmount(-baseCost)} " +
                          $"(구역 {baseInside:F0} km · 손상 {baseDamage:F1} · " +
                          $"조우 {baseEvents}회) / " +
                          $"최선의 탈출 {ContractLedger.FormatAmount(-bestCost)} " +
                          $"(구역 {bestInside:F0} km · 손상 {StormDamage.ForInsideKm(bestInside, trigger.damagePerInsideKm):F1} · " +
                          $"거리 +{bestExtraKm:F0} km · 조우 {bestEvents}회)");

                route.waypoints.Clear();
                route.waypoints.AddRange(saved);
                route.Invalidate();
                return best;
            }

            private int NearestWaypoint(Vector3 world)
            {
                int index = -1;
                float best = float.PositiveInfinity;
                for (int i = 0; i < route.waypoints.Count; i++)
                {
                    float distance = Vector3.Distance(
                        new Vector3(route.waypoints[i].x, 0f, route.waypoints[i].z),
                        new Vector3(world.x, 0f, world.z));
                    if (distance < best)
                    {
                        best = distance;
                        index = i;
                    }
                }

                return best < 60f ? index : -1;
            }

            private Vector2 ToScreen(Vector3 world)
            {
                Vector3 screen = mapCamera.WorldToScreenPoint(
                    new Vector3(world.x, route.lineHeight, world.z));
                return new Vector2(screen.x, screen.y);
            }

            private IEnumerator Press(Vector2 position) => Send(position, true);

            private IEnumerator Move(Vector2 position) => Send(position, true);

            private IEnumerator Release(Vector2 position) => Send(position, false);

            private IEnumerator Send(Vector2 position, bool pressed)
            {
                InputSystem.QueueStateEvent(mouse,
                    new MouseState { position = position }.WithButton(MouseButton.Left, pressed));
                yield return null;
            }

            private void Report(string message, bool passed)
            {
                verdicts++;
                if (!passed)
                {
                    failures++;
                }

                Debug.Log($"[폭풍편집] {message} / {(passed ? "통과" : "실패")}");
            }

            private void Fail(string message)
            {
                failures++;
                Debug.LogError($"[폭풍편집] {message}");
            }

            private void Finish()
            {
                // 한 줄도 안 찍고 끝난 경로는 통과가 아니라 실패다 — 대상에 닿지 않았다는 뜻이다.
                if (verdicts == 0)
                {
                    Debug.LogError("[폭풍편집] 판정을 한 줄도 남기지 않았다 — 대상에 닿지 않았다 / 실패");
                    failures++;
                }

                Debug.Log($"[폭풍편집] 끝 — 판정 {verdicts}줄 / 실패 {failures}건");

                PlayCheckStamp.Write(nameof(StormRouteEditCheck), WatchedFiles, verdicts, failures);
                Debug.Log($"[폭풍편집] 도장을 찍었다 — {PlayCheckStamp.PathFor(nameof(StormRouteEditCheck))}");

                PlayCheckExit.Finish("폭풍편집", Flag, failures);
            }
        }
    }
}
#endif
