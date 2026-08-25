using System.Collections.Generic;
using UnityEngine;

namespace DuplicantStatusBar.UI
{
    internal static class RainbowBorderCache
    {
        private const int RainbowFrameCount = 120;
        private const int PaletteSize = 720;
        private const int AtlasColumns = 16;
        private const int MaxCachedSizes = 4;
        private const int RainbowCorner = 8;
        private const int CellPadding = 1;

        private sealed class AtlasSet
        {
            internal readonly int Size;
            internal readonly int CellSize;
            internal readonly int AtlasWidth;
            internal readonly int AtlasHeight;
            internal readonly Sprite[] Sprites = new Sprite[RainbowFrameCount];
            internal readonly ushort[] HueIndices;
            internal readonly byte[] AlphaValues;
            internal Texture2D AtlasTexture;
            internal Texture2D FallbackTexture;
            internal Sprite FallbackSprite;
            internal Color32[] AtlasPixels;
            internal int NextFrame;
            internal int LastUsedFrame;

            internal bool IsReady => AtlasTexture != null;

            internal AtlasSet(int size)
            {
                Size = size;
                CellSize = size + CellPadding * 2;
                AtlasWidth = CellSize * AtlasColumns;
                AtlasHeight = CellSize * Mathf.CeilToInt(RainbowFrameCount / (float)AtlasColumns);
                AtlasPixels = new Color32[AtlasWidth * AtlasHeight];
                HueIndices = new ushort[size * size];
                AlphaValues = new byte[size * size];
                BuildGeometry();
            }

            internal void Warm(int frameCount)
            {
                if (IsReady)
                    return;

                int target = Mathf.Min(RainbowFrameCount, NextFrame + Mathf.Max(1, frameCount));
                while (NextFrame < target)
                {
                    WriteFrame(NextFrame);
                    NextFrame++;
                }

                if (NextFrame >= RainbowFrameCount)
                    FinalizeAtlas();
            }

            internal Sprite GetSprite(int frameIndex)
            {
                if (!IsReady)
                    return GetFallbackSprite();

                frameIndex = Mathf.Clamp(frameIndex, 0, RainbowFrameCount - 1);
                Sprite sprite = Sprites[frameIndex];
                if (sprite != null)
                    return sprite;

                int col = frameIndex % AtlasColumns;
                int row = frameIndex / AtlasColumns;
                sprite = Sprite.Create(
                    AtlasTexture,
                    new Rect(
                        col * CellSize + CellPadding,
                        row * CellSize + CellPadding,
                        Size,
                        Size),
                    new Vector2(0.5f, 0.5f),
                    100f,
                    0,
                    SpriteMeshType.FullRect);
                sprite.hideFlags = HideFlags.HideAndDontSave;
                Sprites[frameIndex] = sprite;
                return sprite;
            }

            internal void Destroy()
            {
                for (int i = 0; i < Sprites.Length; i++)
                {
                    if (Sprites[i] != null)
                    {
                        Object.Destroy(Sprites[i]);
                        Sprites[i] = null;
                    }
                }

                if (AtlasTexture != null)
                {
                    Object.Destroy(AtlasTexture);
                    AtlasTexture = null;
                }
                if (FallbackSprite != null)
                {
                    Object.Destroy(FallbackSprite);
                    FallbackSprite = null;
                }
                if (FallbackTexture != null)
                {
                    Object.Destroy(FallbackTexture);
                    FallbackTexture = null;
                }
                AtlasPixels = null;
            }

            private void BuildGeometry()
            {
                float cx = Size * 0.5f;
                float cy = Size * 0.5f;
                for (int y = 0; y < Size; y++)
                {
                    for (int x = 0; x < Size; x++)
                    {
                        int index = y * Size + x;
                        float angle = Mathf.Atan2(x - cx, y - cy);
                        float normalizedAngle = angle / (2f * Mathf.PI) + 0.5f;
                        HueIndices[index] = (ushort)Mathf.Clamp(
                            Mathf.FloorToInt(normalizedAngle * PaletteSize),
                            0,
                            PaletteSize - 1);
                        AlphaValues[index] = CalculateAlpha(x, y);
                    }
                }
            }

            private byte CalculateAlpha(int x, int y)
            {
                float dx = 0f;
                float dy = 0f;
                if (x < RainbowCorner)
                    dx = RainbowCorner - x - 0.5f;
                else if (x >= Size - RainbowCorner)
                    dx = x - (Size - RainbowCorner) + 0.5f;
                if (y < RainbowCorner)
                    dy = RainbowCorner - y - 0.5f;
                else if (y >= Size - RainbowCorner)
                    dy = y - (Size - RainbowCorner) + 0.5f;

                if (dx <= 0f || dy <= 0f)
                    return 255;

                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                return (byte)(Mathf.Clamp01(RainbowCorner - distance + 0.5f) * 255f);
            }

            private void WriteFrame(int frameIndex)
            {
                int col = frameIndex % AtlasColumns;
                int row = frameIndex / AtlasColumns;
                int originX = col * CellSize + CellPadding;
                int originY = row * CellSize + CellPadding;
                int hueShift = frameIndex * PaletteSize / RainbowFrameCount;
                int sparkleSeed = frameIndex / 4;

                for (int y = 0; y < Size; y++)
                {
                    int sourceRow = y * Size;
                    int atlasRow = (originY + y) * AtlasWidth + originX;
                    for (int x = 0; x < Size; x++)
                    {
                        int sourceIndex = sourceRow + x;
                        int paletteIndex = HueIndices[sourceIndex] - hueShift;
                        if (paletteIndex < 0)
                            paletteIndex += PaletteSize;

                        Color32 color = Palette[paletteIndex];
                        int hash = (x * 7919 + y * 4813 + sparkleSeed * 3571) & 0x3FF;
                        if (hash < 40)
                            color = BrightenForSparkle(color);
                        color.a = AlphaValues[sourceIndex];
                        AtlasPixels[atlasRow + x] = color;
                    }
                }

                CopyPadding(originX, originY);
            }

            private void CopyPadding(int originX, int originY)
            {
                int bottomSource = originY * AtlasWidth + originX;
                int bottomTarget = (originY - 1) * AtlasWidth + originX;
                int topSource = (originY + Size - 1) * AtlasWidth + originX;
                int topTarget = (originY + Size) * AtlasWidth + originX;
                for (int x = 0; x < Size; x++)
                {
                    AtlasPixels[bottomTarget + x] = AtlasPixels[bottomSource + x];
                    AtlasPixels[topTarget + x] = AtlasPixels[topSource + x];
                }

                for (int y = -1; y <= Size; y++)
                {
                    int row = (originY + y) * AtlasWidth;
                    AtlasPixels[row + originX - 1] = AtlasPixels[row + originX];
                    AtlasPixels[row + originX + Size] = AtlasPixels[row + originX + Size - 1];
                }
            }

            private Sprite GetFallbackSprite()
            {
                if (FallbackSprite != null)
                    return FallbackSprite;

                var pixels = new Color32[Size * Size];
                int hueShift = 0;
                for (int y = 0; y < Size; y++)
                {
                    for (int x = 0; x < Size; x++)
                    {
                        int index = y * Size + x;
                        int paletteIndex = HueIndices[index] - hueShift;
                        if (paletteIndex < 0)
                            paletteIndex += PaletteSize;
                        Color32 color = Palette[paletteIndex];
                        int hash = (x * 7919 + y * 4813) & 0x3FF;
                        if (hash < 40)
                            color = BrightenForSparkle(color);
                        color.a = AlphaValues[index];
                        pixels[index] = color;
                    }
                }

                FallbackTexture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                FallbackTexture.SetPixels32(pixels);
                FallbackTexture.Apply(false, true);
                FallbackSprite = Sprite.Create(
                    FallbackTexture,
                    new Rect(0, 0, Size, Size),
                    new Vector2(0.5f, 0.5f),
                    100f,
                    0,
                    SpriteMeshType.FullRect);
                FallbackSprite.hideFlags = HideFlags.HideAndDontSave;
                return FallbackSprite;
            }

            private void FinalizeAtlas()
            {
                AtlasTexture = new Texture2D(AtlasWidth, AtlasHeight, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                AtlasTexture.SetPixels32(AtlasPixels);
                AtlasTexture.Apply(false, true);
                AtlasPixels = null;
                ProfilerMarkers.Increment("RainbowBorderCache.AtlasReady");
            }
        }

        private static readonly Dictionary<int, AtlasSet> AtlasesBySize =
            new Dictionary<int, AtlasSet>();
        private static readonly Color32[] Palette = BuildPalette();

        public static int GetFrameIndex(float hue)
        {
            int frame = Mathf.FloorToInt(Mathf.Repeat(hue, 1f) * RainbowFrameCount);
            return Mathf.Clamp(frame, 0, RainbowFrameCount - 1);
        }

        public static Sprite GetSprite(int size, int frameIndex)
        {
            AtlasSet set = GetAtlasSet(Mathf.Max(4, size));
            set.LastUsedFrame = Time.frameCount;
            if (set.IsReady)
                return set.GetSprite(frameIndex);

            AtlasSet fallback = FindNearestReadySet(set.Size);
            return fallback != null
                ? fallback.GetSprite(frameIndex)
                : set.GetSprite(frameIndex);
        }

        public static void Warm(int size, int frameBudget = 2)
        {
            size = Mathf.Max(4, size);
            AtlasSet set = GetAtlasSet(size);
            set.LastUsedFrame = Time.frameCount;
            if (set.IsReady)
                return;

            long marker = ProfilerMarkers.Begin("RainbowBorderCache.Warm");
            try
            {
                set.Warm(frameBudget);
            }
            finally
            {
                ProfilerMarkers.End("RainbowBorderCache.Warm", marker);
            }
        }

        public static void Clear()
        {
            foreach (AtlasSet set in AtlasesBySize.Values)
                set.Destroy();
            AtlasesBySize.Clear();
        }

        private static AtlasSet GetAtlasSet(int size)
        {
            if (AtlasesBySize.TryGetValue(size, out AtlasSet set))
                return set;

            if (AtlasesBySize.Count >= MaxCachedSizes)
                EvictLeastRecentlyUsedSize();

            set = new AtlasSet(size)
            {
                LastUsedFrame = Time.frameCount
            };
            AtlasesBySize[size] = set;
            ProfilerMarkers.Increment("RainbowBorderCache.SizeCreated");
            return set;
        }

        private static AtlasSet FindNearestReadySet(int requestedSize)
        {
            AtlasSet nearest = null;
            int nearestDistance = int.MaxValue;
            foreach (AtlasSet set in AtlasesBySize.Values)
            {
                if (!set.IsReady)
                    continue;
                int distance = Mathf.Abs(set.Size - requestedSize);
                if (distance < nearestDistance)
                {
                    nearest = set;
                    nearestDistance = distance;
                }
            }
            return nearest;
        }

        private static void EvictLeastRecentlyUsedSize()
        {
            int evictSize = -1;
            int oldestFrame = int.MaxValue;
            foreach (KeyValuePair<int, AtlasSet> pair in AtlasesBySize)
            {
                if (pair.Value.LastUsedFrame < oldestFrame)
                {
                    oldestFrame = pair.Value.LastUsedFrame;
                    evictSize = pair.Key;
                }
            }

            if (evictSize >= 0 && AtlasesBySize.TryGetValue(evictSize, out AtlasSet set))
            {
                set.Destroy();
                AtlasesBySize.Remove(evictSize);
            }
        }

        private static Color32[] BuildPalette()
        {
            var palette = new Color32[PaletteSize];
            for (int i = 0; i < palette.Length; i++)
                palette[i] = Color.HSVToRGB(i / (float)PaletteSize, 1f, 1f);
            return palette;
        }

        private static Color32 BrightenForSparkle(Color32 color)
        {
            return new Color32(
                (byte)(color.r + (255 - color.r) * 7 / 10),
                (byte)(color.g + (255 - color.g) * 7 / 10),
                (byte)(color.b + (255 - color.b) * 7 / 10),
                color.a);
        }
    }
}
