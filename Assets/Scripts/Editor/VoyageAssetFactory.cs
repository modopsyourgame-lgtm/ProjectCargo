using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectCargo.VoyageEditor
{
    /// <summary>지도 씬과 전투 씬 빌더가 함께 쓰는 에셋 생성 도구.</summary>
    public static class VoyageAssetFactory
    {
        public static Color ParseColor(string hex)
        {
            if (ColorUtility.TryParseHtmlString(hex, out Color color))
            {
                return color;
            }

            Debug.LogError($"색 파싱 실패: {hex}");
            return Color.magenta;
        }

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            int split = path.LastIndexOf('/');
            EnsureFolder(path.Substring(0, split));
            AssetDatabase.CreateFolder(path.Substring(0, split), path.Substring(split + 1));
        }

        /// <summary>
        /// 조명 계산이 없는 머티리얼. 지정한 hex가 화면에 그대로 나온다.
        /// 절차적 평면 메시는 감는 방향이 헷갈리기 쉬워 양면으로 둔다.
        /// </summary>
        public static Material CreateUnlit(string folder, string assetName, string hex, float alpha = 1f)
        {
            Color color = ParseColor(hex);
            color.a = alpha;

            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Cull", (float)CullMode.Off);

            if (alpha < 1f)
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
            }

            return Save(material, folder, assetName);
        }

        /// <summary>
        /// 조명을 받는 머티리얼. 3인칭 전투에서는 면마다 음영이 있어야 박스의 입체가 읽힌다.
        /// 대신 지정한 hex가 화면에 그대로 나오지는 않는다.
        /// </summary>
        public static Material CreateLit(string folder, string assetName, string hex)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.SetColor("_BaseColor", ParseColor(hex));
            material.SetFloat("_Smoothness", 0.15f);
            material.SetFloat("_Metallic", 0f);
            return Save(material, folder, assetName);
        }

        /// <summary>
        /// 위를 향하는 삼각형 스프라이트를 만든다.
        /// 커스텀 Graphic으로 메시를 직접 채우는 방법도 있지만, 에디터에서 씬을 렌더할 때
        /// 리빌드가 돌지 않아 화면에 나오지 않는다. 스프라이트를 쓰면 일반 Image와 똑같이 그려진다.
        /// </summary>
        public static Sprite CreateTriangleSprite(string folder, string assetName, int size)
        {
            EnsureFolder(folder);
            string path = $"{folder}/{assetName}.png";

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                // 위로 갈수록 좁아진다. 아래변이 가장 넓다.
                float halfWidth = (1f - (y + 0.5f) / size) * size * 0.5f;
                for (int x = 0; x < size; x++)
                {
                    bool inside = Mathf.Abs(x + 0.5f - size * 0.5f) <= halfWidth;
                    pixels[y * size + x] = inside ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();

            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        /// <summary>
        /// 검정 외곽선이 있는 원 스프라이트.
        /// 굵기를 스프라이트 픽셀이 아니라 "최소 표시 크기에서의 화면 픽셀"로 받는다.
        /// 링이 화면에서 minScreenDiameter로 그려질 때 흰 띠와 외곽선이 지정한 두께가 되도록 환산한다.
        /// 배경이 밝든(컨테이너) 어둡든(바다) 항상 읽히게 하는 게 목적이다.
        /// </summary>
        public static Sprite CreateRingSprite(
            string folder, string assetName, int size, float minScreenDiameter,
            float bandPixels, float outlinePixels, float bandAlpha)
        {
            EnsureFolder(folder);
            string path = $"{folder}/{assetName}.png";

            float scale = size / Mathf.Max(1f, minScreenDiameter);
            float band = bandPixels * scale;
            float outline = outlinePixels * scale;

            float center = size * 0.5f;
            float outerEdge = center - 1f;                  // 바깥 검정 외곽선의 바깥쪽
            float bandOuter = outerEdge - outline;          // 흰 띠의 바깥쪽
            float bandInner = bandOuter - band;             // 흰 띠의 안쪽
            float innerEdge = bandInner - outline;          // 안쪽 검정 외곽선의 안쪽

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - center;
                    float dy = y + 0.5f - center;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);

                    // 가장자리를 한 픽셀 걸쳐 부드럽게 만든다. 작게 그려도 계단이 덜 보인다.
                    float ringAlpha = Mathf.Clamp01(outerEdge - distance) * Mathf.Clamp01(distance - innerEdge);
                    float whiteAmount = Mathf.Clamp01(bandOuter - distance) * Mathf.Clamp01(distance - bandInner);

                    // 외곽선은 불투명하게 굽고 흰 띠만 반투명으로 둔다.
                    // Image.color로 알파를 주면 외곽선까지 흐려져 밝은 배경에서 묻힌다.
                    float alpha = Mathf.Clamp01(ringAlpha) * Mathf.Lerp(1f, bandAlpha, Mathf.Clamp01(whiteAmount));
                    byte level = (byte)(Mathf.Clamp01(whiteAmount) * 255f);
                    pixels[y * size + x] = new Color32(level, level, level, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();

            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        public static Mesh SaveMesh(Mesh mesh, string folder, string assetName) =>
            Overwrite(mesh, $"{folder}/{assetName}.mesh");

        /// <summary>
        /// 이름으로 레이어를 찾고, 없으면 빈 슬롯에 만든다.
        /// Additive 씬은 좌표를 공유하므로 지도와 전투 무대를 갈라놓는 건 레이어뿐이다.
        /// </summary>
        public static int EnsureLayer(string layerName)
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if (assets.Length == 0)
            {
                Debug.LogError("TagManager.asset을 읽지 못했다.");
                return -1;
            }

            var tagManager = new SerializedObject(assets[0]);
            SerializedProperty layers = tagManager.FindProperty("layers");

            // 0~7은 Unity 예약 레이어라 8번부터 본다.
            for (int i = 8; i < layers.arraySize; i++)
            {
                if (layers.GetArrayElementAtIndex(i).stringValue == layerName)
                {
                    return i;
                }
            }

            for (int i = 8; i < layers.arraySize; i++)
            {
                SerializedProperty slot = layers.GetArrayElementAtIndex(i);
                if (string.IsNullOrEmpty(slot.stringValue))
                {
                    slot.stringValue = layerName;
                    tagManager.ApplyModifiedProperties();
                    AssetDatabase.SaveAssets();
                    Debug.Log($"레이어 생성: {layerName} (index {i})");
                    return i;
                }
            }

            Debug.LogError($"빈 레이어 슬롯이 없다: {layerName}");
            return -1;
        }

        /// <summary>자식까지 포함해 레이어를 지정한다.</summary>
        public static void SetLayerRecursively(GameObject target, int layer)
        {
            target.layer = layer;
            foreach (Transform child in target.transform)
            {
                SetLayerRecursively(child.gameObject, layer);
            }
        }

        /// <summary>물리를 쓰지 않으므로 기본 도형의 콜라이더는 남기지 않는다.</summary>
        public static GameObject CreateBox(string name, Vector3 size, Vector3 center, Material material, Transform parent)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = center;
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = material;
            Object.DestroyImmediate(box.GetComponent<BoxCollider>());
            return box;
        }

        private static Material Save(Material material, string folder, string assetName)
        {
            EnsureFolder(folder);
            return Overwrite(material, $"{folder}/{assetName}.mat");
        }

        /// <summary>
        /// <b>있는 애셋은 제자리에서 덮어쓴다.</b> 지우고 새로 만들지 않는다.
        ///
        /// ── 왜 (2026-09-07) ──────────────────────────────────────
        ///
        /// 예전에는 <c>DeleteAsset</c> 뒤 <c>CreateAsset</c> 이었다. 파일만 보면 결과가 같다 —
        /// 경로도 GUID 도 그대로였다(Unity 가 같은 경로의 GUID 를 되살린다).
        /// 그런데 <c>DeleteAsset</c> 은 <b>메모리에 살아 있는 객체를 파괴한다.</b>
        /// 열려 있는 씬의 렌더러가 그 객체를 잡고 있었으니, 씬은 죽은 재질을 가리키게 됐고
        /// 지도가 통째로 마젠타가 됐다. 씬을 다시 열면 낫는다 — 파일은 맞았으니까.
        ///
        /// 굽기(빌더)에서는 안 드러났다. 굽기는 렌더러에 재질을 새로 꽂으니까.
        /// 색만 바꿔 끼우는 메뉴(<see cref="VoyagePalette.Apply"/>)는 씬을 안 건드리는 게 목적이라
        /// 렌더러가 잡은 객체가 <b>그 객체인 채로</b> 색이 바뀌어야 한다.
        ///
        /// <see cref="EditorUtility.CopySerialized"/> 는 새 객체의 직렬화 내용을 있는 객체에
        /// 부어 넣는다. 객체(instance ID)는 그대로, 내용만 바뀐다. 이름도 함께 덮이므로
        /// 파일 이름을 먼저 맞춘다.
        /// 재현과 판정은 <c>MapPaletteCheck</c> 에 있다.
        /// </summary>
        private static T Overwrite<T>(T fresh, string path) where T : Object
        {
            fresh.name = Path.GetFileNameWithoutExtension(path);

            T existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(fresh, path);
                return fresh;
            }

            EditorUtility.CopySerialized(fresh, existing);
            Object.DestroyImmediate(fresh);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssets();
            return existing;
        }
    }
}
