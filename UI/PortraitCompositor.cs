using System.Diagnostics;
using System.Collections.Generic;
using Database;
using DuplicantStatusBar.Data;
using UnityEngine;

namespace DuplicantStatusBar.UI
{
    /// <summary>
    /// Composites dupe accessory symbols from KAnim texture atlases into a
    /// static Texture2D/Sprite. Bypasses the KAnim batch rendering pipeline
    /// entirely — works in any Canvas render mode.
    ///
    /// Eyes and mouth use edge-anchored positioning: eye bottom edge and mouth
    /// top edge are fixed at absolute y-coordinates, so the gap is constant
    /// regardless of sprite dimensions. Hair and hats use center+offset with
    /// pivot from their KAnim bbox data for vertical alignment.
    /// </summary>
    public static class PortraitCompositor
    {
        /// <summary>Shift all layers down to give tall hats more headroom above center.</summary>
        private const int PORTRAIT_Y_SHIFT = -8;

        // Portrait feature offsets (pixels relative to canvas center + PORTRAIT_Y_SHIFT)
        private const int EYE_X = 4;
        private const int EYE_Y = -16;
        private const int MOUTH_X = 6;
        private const int MOUTH_Y = -12;
        private const int HAIR_X = 8;
        private const int HAIR_Y = 28;
        private const int HATHAIR_X = 8;
        private const int HATHAIR_Y = 30;
        private const int HAT_X = 6;
        private const int HAT_Y = 30;
        private const float EYE_ROTATION = 3f; // degrees CCW to level 3/4 perspective tilt

        // Cache readable copies of GPU textures to avoid repeated readbacks
        private static readonly Dictionary<Texture2D, Texture2D> readableCache
            = new Dictionary<Texture2D, Texture2D>();

        // Cache extracted sprite pixel regions by (symbol hash, frame index)
        private static readonly Dictionary<long, SymbolPixels> spriteCache
            = new Dictionary<long, SymbolPixels>();
        private static readonly Dictionary<ScaledSymbolCacheKey, SymbolPixels> scaledSpriteCache
            = new Dictionary<ScaledSymbolCacheKey, SymbolPixels>();

        // Cache composited base layers (head+eyes+mouth) per dupe, validated by expression frames
        private struct BaseCacheEntry
        {
            public Color32[] Pixels;
            public int EyeFrame;
            public int MouthFrame;
        }
        private static readonly Dictionary<int, BaseCacheEntry> baseCache
            = new Dictionary<int, BaseCacheEntry>();
        private static readonly HashSet<int> liveBaseCacheIds = new HashSet<int>();
        private static readonly List<int> staleBaseCacheIds = new List<int>();
        private static readonly Dictionary<PortraitCacheKey, Sprite> portraitSpriteCache
            = new Dictionary<PortraitCacheKey, Sprite>();
        private static readonly List<PortraitCacheKey> stalePortraitKeys
            = new List<PortraitCacheKey>();
        private const int VISIBLE_PORTRAIT_WARMUPS_PER_TICK = 4;
        private const int BACKGROUND_PORTRAIT_WARMUPS_PER_TICK = 1;
        private const double PORTRAIT_WARMUP_BUDGET_MS = 8.0;
        private const byte ALPHA_THRESHOLD_32 = 25;
        private static readonly Queue<PortraitWarmRequest> visiblePortraitWarmQueue
            = new Queue<PortraitWarmRequest>();
        private static readonly Queue<PortraitWarmRequest> backgroundPortraitWarmQueue
            = new Queue<PortraitWarmRequest>();
        private static readonly HashSet<PortraitCacheKey> queuedPortraitKeys
            = new HashSet<PortraitCacheKey>();
        private const int PORTRAIT_SIZE = 125;
        private const int PORTRAIT_PIXELS = PORTRAIT_SIZE * PORTRAIT_SIZE;
        private static readonly Color32[] outputScratchPixels = new Color32[PORTRAIT_PIXELS];

        private sealed class SymbolPixels
        {
            public readonly int Width;
            public readonly int Height;
            public readonly Color32[] Pixels;

            public SymbolPixels(int width, int height, Color32[] pixels)
            {
                Width = width;
                Height = height;
                Pixels = pixels;
            }
        }

        // IEquatable is required, not optional: without it Dictionary falls back to
        // EqualityComparer<T>.Default -> ObjectEqualityComparer, which boxes the struct on
        // every comparison. That is a heap allocation per cache lookup on the hot path.
        private struct ScaledSymbolCacheKey : System.IEquatable<ScaledSymbolCacheKey>
        {
            public readonly long SourceKey;
            public readonly int Width;
            public readonly int Height;

            public ScaledSymbolCacheKey(long sourceKey, int width, int height)
            {
                SourceKey = sourceKey;
                Width = width;
                Height = height;
            }

            public bool Equals(ScaledSymbolCacheKey other)
            {
                return SourceKey == other.SourceKey
                    && Width == other.Width
                    && Height == other.Height;
            }

            public override bool Equals(object obj)
            {
                return obj is ScaledSymbolCacheKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = SourceKey.GetHashCode();
                    hash = (hash * 397) ^ Width;
                    hash = (hash * 397) ^ Height;
                    return hash;
                }
            }
        }

        private struct PortraitCacheKey : System.IEquatable<PortraitCacheKey>
        {
            public readonly int InstanceId;
            public readonly string HatId;
            public readonly int EyeFrame;
            public readonly int MouthFrame;

            public PortraitCacheKey(int instanceId, string hatId, int eyeFrame, int mouthFrame)
            {
                InstanceId = instanceId;
                HatId = hatId ?? string.Empty;
                EyeFrame = eyeFrame;
                MouthFrame = mouthFrame;
            }

            public bool Equals(PortraitCacheKey other)
            {
                return InstanceId == other.InstanceId
                    && EyeFrame == other.EyeFrame
                    && MouthFrame == other.MouthFrame
                    && string.Equals(HatId, other.HatId, System.StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is PortraitCacheKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = InstanceId;
                    hash = (hash * 397) ^ EyeFrame;
                    hash = (hash * 397) ^ MouthFrame;
                    hash = (hash * 397) ^ HatId.GetHashCode();
                    return hash;
                }
            }
        }

        private struct PortraitWarmRequest
        {
            public readonly MinionIdentity Identity;
            public readonly string HatId;
            public readonly ExpressionResolver.ExpressionFrames Frames;
            public readonly PortraitCacheKey Key;

            public PortraitWarmRequest(
                MinionIdentity identity,
                string hatId,
                ExpressionResolver.ExpressionFrames frames,
                PortraitCacheKey key)
            {
                Identity = identity;
                HatId = hatId ?? string.Empty;
                Frames = frames;
                Key = key;
            }
        }

        /// <summary>Alpha at or below this is treated as fully transparent (anti-aliasing fringe filter).</summary>
        private const float ALPHA_THRESHOLD = 0.1f;

        // Max pixel dimensions for expression sprites (proportional clamping).
        // Oversized frames (e.g., Sparkle mouth ~50×30) get scaled down uniformly
        // to prevent clipping into adjacent features. Head is ~81×80 px.
        private const int MAX_EYE_W   = 68; // ~84% of head width
        private const int MAX_EYE_H   = 40; // ~50% of head height
        private const int MAX_MOUTH_W = 45; // ~55% of head width
        private const int MAX_MOUTH_H = 22; // ~27% of head height

        /// <summary>
        /// Composites a dupe's accessories from KAnim atlas textures into a single Sprite.
        /// Layers: headshape -> eyes (transform-positioned) -> mouth (transform-positioned) -> hair/hat.
        /// </summary>
        public static Sprite ComposePortrait(MinionIdentity identity,
            ExpressionResolver.ExpressionFrames frames = default)
        {
            if (identity == null) return null;
            DiagnosticDump.RunOnce(identity);

            var accessorizer = identity.GetComponent<Accessorizer>();
            if (accessorizer == null) return null;

            var slots = Db.Get().AccessorySlots;
            var resume = identity.GetComponent<MinionResume>();
            string hatId = resume?.CurrentHat;
            bool hasHat = !string.IsNullOrEmpty(hatId);

            var headAcc = accessorizer.GetAccessory(slots.HeadShape);
            if (headAcc == null) return null;

            int instanceId = identity.GetInstanceID();
            int eyeFrame = frames.EyeFrame;
            int mouthFrame = frames.MouthFrame;
            var key = new PortraitCacheKey(instanceId, hatId, eyeFrame, mouthFrame);
            long profilerMarker = ProfilerMarkers.Begin("PortraitCompositor.ComposePortrait");
            try
            {
                if (portraitSpriteCache.TryGetValue(key, out var cachedSprite) && cachedSprite != null)
                {
                    ProfilerMarkers.Increment("PortraitCompositor.CacheHit");
                    return cachedSprite;
                }
                ProfilerMarkers.Increment("PortraitCompositor.CacheMiss");

                // Base cache: head+eyes+mouth - rebuild when expression changes
                bool needsRebuild = !baseCache.TryGetValue(instanceId, out var entry)
                    || entry.Pixels == null
                    || entry.EyeFrame != eyeFrame || entry.MouthFrame != mouthFrame;

                if (needsRebuild)
                {
                    ProfilerMarkers.Increment("PortraitCompositor.BaseRebuild");
                    long baseMarker = ProfilerMarkers.Begin("PortraitCompositor.ComposePortrait.BaseRebuild");
                    try
                    {
                        var headSymbol = headAcc.symbol;
                        var basePixels = GetBasePixelBuffer(ref entry);

                        WriteSymbolDirect(basePixels, PORTRAIT_SIZE, PORTRAIT_SIZE, headSymbol, yOffset: PORTRAIT_Y_SHIFT);

                        // Eyes - center-offset, NO flipX (sprite has both eyes)
                        var eyeAcc = accessorizer.GetAccessory(slots.Eyes);
                        if (eyeAcc != null)
                        {
                            int ef = eyeFrame;
                            if (ef >= eyeAcc.symbol.frameLookup.Length) ef = 0;
                            WriteSymbolDirect(basePixels, PORTRAIT_SIZE, PORTRAIT_SIZE, eyeAcc.symbol,
                                xOffset: EYE_X, yOffset: EYE_Y + PORTRAIT_Y_SHIFT, frameOverride: ef,
                                maxWidth: MAX_EYE_W, maxHeight: MAX_EYE_H,
                                anchor: VerticalAnchor.Bottom, rotation: EYE_ROTATION);
                        }

                        // Mouth - center-offset, shifted down
                        var mouthAcc = accessorizer.GetAccessory(slots.Mouth);
                        if (mouthAcc != null)
                        {
                            int mf = mouthFrame;
                            if (mf >= mouthAcc.symbol.frameLookup.Length) mf = 0;
                            WriteSymbolDirect(basePixels, PORTRAIT_SIZE, PORTRAIT_SIZE, mouthAcc.symbol,
                                xOffset: MOUTH_X, yOffset: MOUTH_Y + PORTRAIT_Y_SHIFT, frameOverride: mf,
                                maxWidth: MAX_MOUTH_W, maxHeight: MAX_MOUTH_H,
                                anchor: VerticalAnchor.Top);
                        }

                        entry = new BaseCacheEntry
                        {
                            Pixels = basePixels,
                            EyeFrame = eyeFrame,
                            MouthFrame = mouthFrame
                        };
                        baseCache[instanceId] = entry;
                    }
                    finally
                    {
                        ProfilerMarkers.End("PortraitCompositor.ComposePortrait.BaseRebuild", baseMarker);
                    }
                }

                var outputPixels = outputScratchPixels;
                long cloneMarker = ProfilerMarkers.Begin("PortraitCompositor.ComposePortrait.CloneBase");
                try
                {
                    System.Array.Copy(entry.Pixels, outputPixels, PORTRAIT_PIXELS);
                }
                finally
                {
                    ProfilerMarkers.End("PortraitCompositor.ComposePortrait.CloneBase", cloneMarker);
                }

                long accessoryMarker = ProfilerMarkers.Begin("PortraitCompositor.ComposePortrait.Accessories");
                try
                {
                    if (hasHat)
                    {
                        WriteSymbol(outputPixels, PORTRAIT_SIZE, PORTRAIT_SIZE, accessorizer, slots.HatHair,
                            xOffset: HATHAIR_X, yOffset: HATHAIR_Y + PORTRAIT_Y_SHIFT, usePivot: true);
                        var hatAcc = slots.Hat.Lookup(hatId);
                        if (hatAcc != null)
                            WriteSymbolDirect(outputPixels, PORTRAIT_SIZE, PORTRAIT_SIZE, hatAcc.symbol,
                                xOffset: HAT_X, yOffset: HAT_Y + PORTRAIT_Y_SHIFT, usePivot: true);
                    }
                    else
                    {
                        WriteSymbol(outputPixels, PORTRAIT_SIZE, PORTRAIT_SIZE, accessorizer, slots.Hair,
                            xOffset: HAIR_X, yOffset: HAIR_Y + PORTRAIT_Y_SHIFT, usePivot: true);
                    }
                }
                finally
                {
                    ProfilerMarkers.End("PortraitCompositor.ComposePortrait.Accessories", accessoryMarker);
                }

                var output = new Texture2D(PORTRAIT_SIZE, PORTRAIT_SIZE, TextureFormat.RGBA32, false);
                output.filterMode = FilterMode.Bilinear;
                output.wrapMode = TextureWrapMode.Clamp;
                output.hideFlags = HideFlags.HideAndDontSave;
                long applyMarker = ProfilerMarkers.Begin("PortraitCompositor.ComposePortrait.OutputApply");
                try
                {
                    output.SetPixels32(outputPixels);
                    output.Apply(false, true);
                }
                finally
                {
                    ProfilerMarkers.End("PortraitCompositor.ComposePortrait.OutputApply", applyMarker);
                }

                Sprite sprite;
                long spriteMarker = ProfilerMarkers.Begin("PortraitCompositor.ComposePortrait.SpriteCreate");
                try
                {
                    sprite = Sprite.Create(
                        output,
                        new Rect(0, 0, PORTRAIT_SIZE, PORTRAIT_SIZE),
                        new Vector2(0.5f, 0.5f));
                    sprite.hideFlags = HideFlags.HideAndDontSave;
                }
                finally
                {
                    ProfilerMarkers.End("PortraitCompositor.ComposePortrait.SpriteCreate", spriteMarker);
                }
                portraitSpriteCache[key] = sprite;
                return sprite;
            }
            finally
            {
                ProfilerMarkers.End("PortraitCompositor.ComposePortrait", profilerMarker);
            }
        }

        internal static bool TryGetCachedPortrait(MinionIdentity identity, ExpressionResolver.ExpressionFrames frames, out Sprite sprite)
        {
            sprite = null;
            if (identity == null)
                return false;

            var resume = identity.GetComponent<MinionResume>();
            string hatId = resume?.CurrentHat;
            var key = new PortraitCacheKey(
                identity.GetInstanceID(),
                hatId,
                frames.EyeFrame,
                frames.MouthFrame);

            if (portraitSpriteCache.TryGetValue(key, out sprite) && sprite != null)
            {
                ProfilerMarkers.Increment("PortraitCompositor.CacheHit");
                return true;
            }

            sprite = null;
            ProfilerMarkers.Increment("PortraitCompositor.DeferredCacheMiss");
            return false;
        }

        private static Color32[] GetBasePixelBuffer(ref BaseCacheEntry entry)
        {
            if (entry.Pixels == null || entry.Pixels.Length != PORTRAIT_PIXELS)
            {
                long allocateMarker = ProfilerMarkers.Begin("PortraitCompositor.ComposePortrait.BaseBufferAllocate");
                try
                {
                    ProfilerMarkers.Increment("PortraitCompositor.BaseBufferAllocated");
                    return new Color32[PORTRAIT_PIXELS];
                }
                finally
                {
                    ProfilerMarkers.End("PortraitCompositor.ComposePortrait.BaseBufferAllocate", allocateMarker);
                }
            }

            long clearMarker = ProfilerMarkers.Begin("PortraitCompositor.ComposePortrait.BaseBufferClear");
            try
            {
                ProfilerMarkers.Increment("PortraitCompositor.BaseBufferReused");
                System.Array.Clear(entry.Pixels, 0, PORTRAIT_PIXELS);
                return entry.Pixels;
            }
            finally
            {
                ProfilerMarkers.End("PortraitCompositor.ComposePortrait.BaseBufferClear", clearMarker);
            }
        }

        internal static void QueuePortraitAnimationWarmup(MinionIdentity identity, ExpressionResolver.ExpressionFrames frames)
        {
            if (identity == null)
                return;

            var resume = identity.GetComponent<MinionResume>();
            string hatId = resume?.CurrentHat ?? string.Empty;
            int blinkFrame = ExpressionResolver.GetBlinkFrame();

            QueueWarmPortrait(identity, hatId, frames, visiblePortraitWarmQueue);

            if (blinkFrame >= 0 && blinkFrame != frames.EyeFrame)
            {
                var blinkFrames = frames;
                blinkFrames.EyeFrame = blinkFrame;
                QueueWarmPortrait(identity, hatId, blinkFrames, backgroundPortraitWarmQueue);
            }
        }

        private static void QueueWarmPortrait(
            MinionIdentity identity,
            string hatId,
            ExpressionResolver.ExpressionFrames frames,
            Queue<PortraitWarmRequest> queue)
        {
            if (identity == null)
                return;

            var key = new PortraitCacheKey(
                identity.GetInstanceID(),
                hatId,
                frames.EyeFrame,
                frames.MouthFrame);
            if (portraitSpriteCache.ContainsKey(key) || queuedPortraitKeys.Contains(key))
                return;

            queue.Enqueue(new PortraitWarmRequest(identity, hatId, frames, key));
            queuedPortraitKeys.Add(key);
            ProfilerMarkers.Increment("PortraitCompositor.WarmQueued");
            RecordWarmQueueDepth();
        }

        internal static void WarmQueuedPortraitAnimations()
        {
            if (visiblePortraitWarmQueue.Count == 0 && backgroundPortraitWarmQueue.Count == 0)
                return;

            long warmupStart = Stopwatch.GetTimestamp();
            long profilerMarker = ProfilerMarkers.Begin("PortraitCompositor.WarmQueuedPortraitAnimations");
            try
            {
                int warmed = 0;
                for (int i = 0; i < VISIBLE_PORTRAIT_WARMUPS_PER_TICK; i++)
                {
                    if (WarmOneFromQueue(visiblePortraitWarmQueue))
                        warmed++;
                    else
                        break;
                    if (PortraitWarmupBudgetExceeded(warmupStart))
                        break;
                }

                if (!PortraitWarmupBudgetExceeded(warmupStart))
                {
                    for (int i = 0; i < BACKGROUND_PORTRAIT_WARMUPS_PER_TICK; i++)
                    {
                        if (WarmOneFromQueue(backgroundPortraitWarmQueue))
                            warmed++;
                        else
                            break;
                        if (PortraitWarmupBudgetExceeded(warmupStart))
                            break;
                    }
                }

                if (warmed > 0)
                    ProfilerMarkers.AddValue("PortraitCompositor.WarmedThisTick", warmed);
                RecordWarmQueueDepth();
            }
            finally
            {
                ProfilerMarkers.End("PortraitCompositor.WarmQueuedPortraitAnimations", profilerMarker);
            }
        }

        private static bool WarmOneFromQueue(Queue<PortraitWarmRequest> queue)
        {
            while (queue.Count > 0)
            {
                var request = queue.Dequeue();
                queuedPortraitKeys.Remove(request.Key);

                if (request.Identity == null || request.Identity.gameObject == null)
                {
                    ProfilerMarkers.Increment("PortraitCompositor.WarmSkippedDead");
                    continue;
                }
                if (!CurrentHatMatches(request.Identity, request.HatId))
                {
                    ProfilerMarkers.Increment("PortraitCompositor.WarmSkippedHat");
                    continue;
                }
                if (portraitSpriteCache.ContainsKey(request.Key))
                {
                    ProfilerMarkers.Increment("PortraitCompositor.WarmSkippedCached");
                    continue;
                }

                ProfilerMarkers.Increment("PortraitCompositor.WarmProcessed");
                ComposePortrait(request.Identity, request.Frames);
                return true;
            }

            return false;
        }

        private static bool PortraitWarmupBudgetExceeded(long startTimestamp)
        {
            double elapsedMs = (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;
            return elapsedMs >= PORTRAIT_WARMUP_BUDGET_MS;
        }

        private static void RecordWarmQueueDepth()
        {
            ProfilerMarkers.AddValue(
                "PortraitCompositor.WarmQueueDepth",
                visiblePortraitWarmQueue.Count + backgroundPortraitWarmQueue.Count);
            ProfilerMarkers.AddValue("PortraitCompositor.VisibleWarmQueueDepth", visiblePortraitWarmQueue.Count);
            ProfilerMarkers.AddValue("PortraitCompositor.BackgroundWarmQueueDepth", backgroundPortraitWarmQueue.Count);
        }

        private static bool CurrentHatMatches(MinionIdentity identity, string hatId)
        {
            if (identity == null)
                return false;

            var resume = identity.GetComponent<MinionResume>();
            string currentHat = resume?.CurrentHat ?? string.Empty;
            return string.Equals(currentHat, hatId ?? string.Empty, System.StringComparison.Ordinal);
        }

        private static void WriteSymbol(
            Color32[] outputPixels,
            int outputWidth,
            int outputHeight,
            Accessorizer accessorizer,
            AccessorySlot slot, int xOffset = 0, int yOffset = 0,
            bool usePivot = false, bool flipX = false, int frameOverride = -1)
        {
            var acc = accessorizer.GetAccessory(slot);
            if (acc == null) return;
            WriteSymbolDirect(outputPixels, outputWidth, outputHeight, acc.symbol, xOffset, yOffset, usePivot, flipX, frameOverride);
        }

        private enum VerticalAnchor { Center, Bottom, Top }

        private static void WriteSymbolDirect(
            Color32[] outputPixels,
            int outputWidth,
            int outputHeight,
            KAnim.Build.Symbol symbol,
            int xOffset = 0, int yOffset = 0,
            bool usePivot = false, bool flipX = false, int frameOverride = -1,
            int maxWidth = 0, int maxHeight = 0,
            VerticalAnchor anchor = VerticalAnchor.Center,
            float rotation = 0f)
        {
            if (symbol == null || symbol.build == null || symbol.frameLookup == null || symbol.frameLookup.Length == 0)
                return;

            int frameIdx = frameOverride >= 0 ? frameOverride : 0;
            if (frameIdx >= symbol.frameLookup.Length)
                frameIdx = 0;
            long cacheKey = ((long)symbol.hash.HashValue << 32) | (uint)frameIdx;

            var symbolPixels = GetSymbolPixels(cacheKey, symbol, frameIdx);
            if (symbolPixels == null || symbolPixels.Pixels == null) return;

            // Proportional size clamping: scale down oversized expression sprites
            var pixels = symbolPixels.Pixels;
            int width = symbolPixels.Width;
            int height = symbolPixels.Height;
            if (maxWidth > 0 && maxHeight > 0
                && (width > maxWidth || height > maxHeight))
            {
                float scale = Mathf.Min((float)maxWidth / width,
                                        (float)maxHeight / height);
                int newW = Mathf.Max(1, Mathf.RoundToInt(width * scale));
                int newH = Mathf.Max(1, Mathf.RoundToInt(height * scale));
                var scaled = GetScaledSymbolPixels(cacheKey, pixels, width, height, newW, newH);
                pixels = scaled.Pixels;
                width = scaled.Width;
                height = scaled.Height;
            }

            int pivotX = 0, pivotY = 0;
            if (usePivot)
            {
                var frame = symbol.GetFrame(frameIdx);
                if (!frame.Equals(default(KAnim.Build.SymbolFrameInstance)))
                {
                    pivotX = Mathf.RoundToInt(frame.bboxMin.x + width);
                    pivotY = Mathf.RoundToInt(frame.bboxMin.y + height);
                }
            }
            int xStart = (outputWidth / 2) - (width / 2) + xOffset;
            int yStart;
            switch (anchor)
            {
                case VerticalAnchor.Bottom:
                    yStart = (outputHeight / 2) + yOffset;
                    break;
                case VerticalAnchor.Top:
                    yStart = (outputHeight / 2) + yOffset - height;
                    break;
                default:
                    yStart = (outputHeight / 2) - (height / 2) + yOffset;
                    break;
            }
            if (usePivot)
            {
                xStart += pivotX / 2;
                yStart -= pivotY / 2;
            }

            if (rotation != 0f)
            {
                // Inverse-mapped rotation: iterate output pixels, sample rotated source
                float rad = rotation * Mathf.Deg2Rad;
                float cos = Mathf.Cos(rad);
                float sin = Mathf.Sin(rad);
                float cx = width * 0.5f;
                float cy = height * 0.5f;

                for (int oy = yStart; oy < yStart + height; oy++)
                {
                    if (oy < 0 || oy >= outputHeight) continue;
                    for (int ox = xStart; ox < xStart + width; ox++)
                    {
                        if (ox < 0 || ox >= outputWidth) continue;
                        float lx = (ox - xStart) - cx;
                        float ly = (oy - yStart) - cy;
                        int sx = Mathf.RoundToInt(cos * lx + sin * ly + cx);
                        int sy = Mathf.RoundToInt(-sin * lx + cos * ly + cy);
                        if (sx < 0 || sx >= width || sy < 0 || sy >= height) continue;
                        var px = pixels[sy * width + sx];
                        if (px.a <= ALPHA_THRESHOLD_32) continue;
                        int outIndex = oy * outputWidth + ox;
                        outputPixels[outIndex] = AlphaBlend(outputPixels[outIndex], px);
                    }
                }
            }
            else
            {
                for (int x = 0; x < width; x++)
                {
                    for (int y = 0; y < height; y++)
                    {
                        var px = pixels[y * width + x];
                        if (px.a <= ALPHA_THRESHOLD_32) continue;

                        int outX = flipX ? (width - 1 - x) + xStart : x + xStart;
                        int outY = y + yStart;

                        if (outX >= 0 && outX < outputWidth &&
                            outY >= 0 && outY < outputHeight)
                        {
                            int outIndex = outY * outputWidth + outX;
                            outputPixels[outIndex] = AlphaBlend(outputPixels[outIndex], px);
                        }
                    }
                }
            }
        }

        private static SymbolPixels GetSymbolPixels(long cacheKey, KAnim.Build.Symbol symbol, int frameIdx)
        {
            if (spriteCache.TryGetValue(cacheKey, out var cached))
                return cached;

            var frame = symbol.GetFrame(frameIdx);
            if (frame.Equals(default(KAnim.Build.SymbolFrameInstance)))
                return null;

            Texture2D atlas;
            try
            {
                atlas = symbol.build.GetTexture(0);
            }
            catch
            {
                return null;
            }
            if (atlas == null) return null;

            float x = frame.uvMin.x;
            float x2 = frame.uvMax.x;
            float y = frame.uvMax.y;
            float y2 = frame.uvMin.y;
            int width = (int)(atlas.width * Mathf.Abs(x2 - x));
            int height = (int)(atlas.height * Mathf.Abs(y2 - y));
            if (width <= 0 || height <= 0) return null;

            int rectX = (int)(atlas.width * Mathf.Min(x, x2));
            int rectY = (int)(atlas.height * Mathf.Min(y, y2));

            var readable = GetReadableCopy(atlas);
            if (readable == null) return null;

            Color[] pixels;
            long marker = ProfilerMarkers.Begin("PortraitCompositor.GetSymbolPixels.Extract");
            try
            {
                pixels = readable.GetPixels(rectX, rectY, width, height);
            }
            finally
            {
                ProfilerMarkers.End("PortraitCompositor.GetSymbolPixels.Extract", marker);
            }

            var result = new SymbolPixels(width, height, ToColor32Pixels(pixels));
            spriteCache[cacheKey] = result;
            return result;
        }

        private static SymbolPixels GetScaledSymbolPixels(
            long sourceKey,
            Color32[] pixels,
            int width,
            int height,
            int targetW,
            int targetH)
        {
            var key = new ScaledSymbolCacheKey(sourceKey, targetW, targetH);
            if (scaledSpriteCache.TryGetValue(key, out var cached))
                return cached;

            var result = new SymbolPixels(targetW, targetH, ScalePixels(pixels, width, height, targetW, targetH));
            scaledSpriteCache[key] = result;
            return result;
        }

        private static Color32[] ToColor32Pixels(Color[] pixels)
        {
            if (pixels == null)
                return null;

            var result = new Color32[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
                result[i] = pixels[i];
            return result;
        }

        private static Color32[] ScalePixels(Color32[] pixels, int width, int height, int targetW, int targetH)
        {
            long marker = ProfilerMarkers.Begin("PortraitCompositor.ScalePixels");
            try
            {
                var result = new Color32[targetW * targetH];
                float scaleX = width / (float)targetW;
                float scaleY = height / (float)targetH;

                for (int y = 0; y < targetH; y++)
                {
                    float srcY = (y + 0.5f) * scaleY - 0.5f;
                    int y0 = Mathf.Clamp(Mathf.FloorToInt(srcY), 0, height - 1);
                    int y1 = Mathf.Clamp(y0 + 1, 0, height - 1);
                    float ty = Mathf.Clamp01(srcY - y0);

                    for (int x = 0; x < targetW; x++)
                    {
                        float srcX = (x + 0.5f) * scaleX - 0.5f;
                        int x0 = Mathf.Clamp(Mathf.FloorToInt(srcX), 0, width - 1);
                        int x1 = Mathf.Clamp(x0 + 1, 0, width - 1);
                        float tx = Mathf.Clamp01(srcX - x0);

                        Color32 top = LerpColor32(pixels[y0 * width + x0], pixels[y0 * width + x1], tx);
                        Color32 bottom = LerpColor32(pixels[y1 * width + x0], pixels[y1 * width + x1], tx);
                        result[y * targetW + x] = LerpColor32(top, bottom, ty);
                    }
                }

                return result;
            }
            finally
            {
                ProfilerMarkers.End("PortraitCompositor.ScalePixels", marker);
            }
        }

        private static Color32 LerpColor32(Color32 a, Color32 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Color32(
                (byte)Mathf.RoundToInt(a.r + (b.r - a.r) * t),
                (byte)Mathf.RoundToInt(a.g + (b.g - a.g) * t),
                (byte)Mathf.RoundToInt(a.b + (b.b - a.b) * t),
                (byte)Mathf.RoundToInt(a.a + (b.a - a.a) * t));
        }

        private static Texture2D GetReadableCopy(Texture2D source)
        {
            if (source == null || source.width == 0 || source.height == 0)
                return null;

            if (readableCache.TryGetValue(source, out var cached))
                return cached;

            var rt = RenderTexture.GetTemporary(
                source.width, source.height, 0,
                RenderTextureFormat.Default, RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            try
            {
                long marker = ProfilerMarkers.Begin("PortraitCompositor.GetReadableCopy.ReadPixels");
                try
                {
                    Graphics.Blit(source, rt);
                    RenderTexture.active = rt;

                    var readable = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
                    readable.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    readable.Apply();

                    readableCache[source] = readable;
                    return readable;
                }
                finally
                {
                    ProfilerMarkers.End("PortraitCompositor.GetReadableCopy.ReadPixels", marker);
                }
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static Color32 AlphaBlend(Color32 dst, Color32 src)
        {
            int srcA = src.a;
            if (srcA == 255)
                return src;

            int dstA = dst.a;
            int invSrcA = 255 - srcA;
            int outA = srcA + ((dstA * invSrcA + 127) / 255);
            if (outA <= 0)
                return new Color32(0, 0, 0, 0);

            return new Color32(
                BlendChannel(src.r, srcA, dst.r, dstA, invSrcA, outA),
                BlendChannel(src.g, srcA, dst.g, dstA, invSrcA, outA),
                BlendChannel(src.b, srcA, dst.b, dstA, invSrcA, outA),
                (byte)outA);
        }

        private static byte BlendChannel(int src, int srcA, int dst, int dstA, int invSrcA, int outA)
        {
            int numerator = src * srcA * 255 + dst * dstA * invSrcA;
            int denominator = outA * 255;
            return (byte)Mathf.Clamp((numerator + denominator / 2) / denominator, 0, 255);
        }

        /// <summary>
        /// Preserves the original public cache-eviction API for binary compatibility.
        /// </summary>
        public static void EvictStale(IEnumerable<int> liveInstanceIds)
        {
            if (baseCache.Count == 0 && portraitSpriteCache.Count == 0)
                return;

            liveBaseCacheIds.Clear();
            if (liveInstanceIds != null)
            {
                foreach (int instanceId in liveInstanceIds)
                {
                    if (instanceId != 0)
                        liveBaseCacheIds.Add(instanceId);
                }
            }
            EvictStaleCaches();
        }

        internal static void EvictStale(IReadOnlyList<DupeSnapshot> snapshots)
        {
            if (baseCache.Count == 0 && portraitSpriteCache.Count == 0)
                return;

            liveBaseCacheIds.Clear();
            if (snapshots != null)
            {
                for (int i = 0; i < snapshots.Count; i++)
                {
                    var identity = snapshots[i].Identity;
                    if (identity != null)
                        liveBaseCacheIds.Add(identity.GetInstanceID());
                }
            }
            EvictStaleCaches();
        }

        private static void EvictStaleCaches()
        {
            staleBaseCacheIds.Clear();
            foreach (var kv in baseCache)
            {
                if (!liveBaseCacheIds.Contains(kv.Key))
                    staleBaseCacheIds.Add(kv.Key);
            }
            for (int i = 0; i < staleBaseCacheIds.Count; i++)
            {
                int id = staleBaseCacheIds[i];
                baseCache.Remove(id);
            }

            stalePortraitKeys.Clear();
            foreach (var kv in portraitSpriteCache)
            {
                if (!liveBaseCacheIds.Contains(kv.Key.InstanceId))
                    stalePortraitKeys.Add(kv.Key);
            }
            for (int i = 0; i < stalePortraitKeys.Count; i++)
            {
                var key = stalePortraitKeys[i];
                if (portraitSpriteCache.TryGetValue(key, out var sprite))
                    DestroyPortraitSprite(sprite);
                portraitSpriteCache.Remove(key);
            }

            stalePortraitKeys.Clear();
            staleBaseCacheIds.Clear();
            liveBaseCacheIds.Clear();
        }

        private static void DestroyPortraitSprite(Sprite sprite)
        {
            if (sprite == null)
                return;

            var texture = sprite.texture;
            Object.Destroy(sprite);
            if (texture != null)
                Object.Destroy(texture);
        }

        /// <summary>
        /// Call on scene unload or when caches should be freed.
        /// </summary>
        public static void ClearCaches()
        {
            foreach (var kv in readableCache)
                if (kv.Value != null) Object.Destroy(kv.Value);
            readableCache.Clear();

            spriteCache.Clear();
            scaledSpriteCache.Clear();

            baseCache.Clear();

            foreach (var kv in portraitSpriteCache)
                DestroyPortraitSprite(kv.Value);
            portraitSpriteCache.Clear();
            stalePortraitKeys.Clear();
            visiblePortraitWarmQueue.Clear();
            backgroundPortraitWarmQueue.Clear();
            queuedPortraitKeys.Clear();

            ExpressionResolver.ClearCache();
        }
    }
}
